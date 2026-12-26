using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PowerBI.IA.Services;

public sealed record CodexQuotaWindow(string Key, double UsedPercent, long ResetsAt);
public sealed record CodexUsageSnapshot(string AccountKey, string Plan, DateTimeOffset ReadAt, CodexQuotaWindow[] Windows, string? Credits, bool Blocked);
public sealed record CodexReportCost(string AccountKey, string WindowKey, double Percent);

/// <summary>Reads account metadata only. No thread, turn, model request, API key or stored auth token.</summary>
public sealed class CodexUsageService
{
    public async Task<CodexUsageSnapshot> ReadAsync(string executable, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        var info = CodexExecService.StartInfo(executable);
        info.ArgumentList.Add("app-server");
        using var process = Process.Start(info) ?? throw new IOException("No se pudo consultar la cuota.");
        // Drain diagnostics without persisting account details or server output.
        var errors = process.StandardError.ReadToEndAsync(token);
        try
        {
            async Task<JsonElement> Request(int id, string method, object parameters)
            {
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, method, @params = parameters }).AsMemory(), token);
                await process.StandardInput.FlushAsync(token);
                while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                {
                    using var doc = JsonDocument.Parse(line);
                    var message = doc.RootElement;
                    if (!message.TryGetProperty("id", out var received) || !received.TryGetInt32(out var number) || number != id) continue;
                    if (message.TryGetProperty("error", out _)) throw new IOException("Codex no informó la cuota de esta cuenta.");
                    return message.GetProperty("result").Clone();
                }
                throw new IOException("Codex cerró la consulta de cuota.");
            }
            await Request(1, "initialize", new { clientInfo = new { name = "powerbi_ia_usage", version = "1.1.5" } });
            await process.StandardInput.WriteLineAsync("{\"method\":\"initialized\",\"params\":{}}".AsMemory(), token);
            var account = await Request(2, "account/read", new { refreshToken = false });
            var limits = await Request(3, "account/rateLimits/read", new { });
            return Parse(account, limits, DateTimeOffset.Now);
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            try { await errors; } catch (OperationCanceledException) { }
        }
    }

    public static CodexUsageSnapshot Parse(JsonElement accountResult, JsonElement limits, DateTimeOffset now)
    {
        var account = accountResult.GetProperty("account");
        if (account.ValueKind != JsonValueKind.Object || Text(account, "type") != "chatgpt") throw new IOException("Iniciá sesión en Codex con tu cuenta ChatGPT para consultar la cuota.");
        var plan = Text(account, "planType") ?? "unknown";
        var identity = Text(account, "email");
        // Without a stable account identity, display usage but never reuse calibration.
        var key = identity == null ? Guid.NewGuid().ToString("N") : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToLowerInvariant() + "|" + plan + "|" + Text(account, "workspaceName"))));
        JsonElement bucket;
        if (limits.TryGetProperty("rateLimitsByLimitId", out var buckets) && buckets.ValueKind == JsonValueKind.Object && buckets.TryGetProperty("codex", out var codex)) bucket = codex;
        else if (limits.TryGetProperty("rateLimits", out var legacy) && legacy.ValueKind == JsonValueKind.Object && Text(legacy, "limitId") is null or "codex") bucket = legacy;
        else throw new IOException("Codex no informó la cuota general; consultá el panel de uso.");
        var windows = new List<CodexQuotaWindow>();
        foreach (var name in new[] { "primary", "secondary" })
        {
            if (!bucket.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object) continue;
            if (!window.TryGetProperty("usedPercent", out var used) || !used.TryGetDouble(out var percent) || percent < 0 || percent > 100) continue;
            if (!window.TryGetProperty("resetsAt", out var resets) || !resets.TryGetInt64(out var reset) || reset <= now.ToUnixTimeSeconds()) continue;
            var duration = window.TryGetProperty("windowDurationMins", out var mins) && mins.TryGetInt64(out var value) ? value.ToString() : "unknown";
            windows.Add(new(name + ":" + duration, percent, reset));
        }
        string? credits = null;
        if (bucket.TryGetProperty("credits", out var balance) && balance.ValueKind == JsonValueKind.Object) credits = Text(balance, "balance");
        return new(key, plan, now, windows.ToArray(), credits, Text(bucket, "rateLimitReachedType") != null ||
            (bucket.TryGetProperty("spendControlReached", out var reached) && reached.ValueKind == JsonValueKind.True));
    }

    public static CodexReportCost[] Measure(CodexUsageSnapshot before, CodexUsageSnapshot after)
    {
        if (before.AccountKey != after.AccountKey || after.ReadAt <= before.ReadAt || after.ReadAt - before.ReadAt > TimeSpan.FromHours(24)) return [];
        return after.Windows.Select(w => (After: w, Before: before.Windows.FirstOrDefault(b => b.Key == w.Key && b.ResetsAt == w.ResetsAt)))
            .Where(p => p.Before != null && p.After.UsedPercent > p.Before.UsedPercent)
            .Select(p => new CodexReportCost(after.AccountKey, p.After.Key, p.After.UsedPercent - p.Before!.UsedPercent)).ToArray();
    }

    public static string Describe(CodexUsageSnapshot snapshot, IEnumerable<CodexReportCost> samples, DateTimeOffset now)
    {
        var plan = snapshot.Plan == "free" ? "ChatGPT Free" : "ChatGPT " + snapshot.Plan;
        if (now - snapshot.ReadAt > TimeSpan.FromMinutes(5) || snapshot.Windows.Any(w => w.ResetsAt <= now.ToUnixTimeSeconds()))
            return plan + " · Cuota desactualizada. Pulsá Actualizar cuota.\nInformes disponibles: sin estimación actual.";
        if (snapshot.Blocked || snapshot.Windows.Any(w => w.UsedPercent >= 100))
            return plan + " · Límite de uso alcanzado.\nInformes estimados con la cuota incluida: 0. Consultá cuándo se renueva en Ver uso.";
        var remaining = snapshot.Windows.Length == 0 ? "Cuota no informada" : $"Cuota restante: {snapshot.Windows.Min(w => 100 - w.UsedPercent):0}% (ventana más limitada)";
        var estimates = new List<int>();
        foreach (var window in snapshot.Windows)
        {
            var costs = samples.Where(s => s.AccountKey == snapshot.AccountKey && s.WindowKey == window.Key && double.IsFinite(s.Percent) && s.Percent > 0).TakeLast(5).ToArray();
            if (costs.Length == 0) { estimates.Clear(); break; }
            estimates.Add((int)Math.Floor((100 - window.UsedPercent) / costs.Max(s => s.Percent)));
        }
        var estimate = estimates.Count == 0 ? "Informes estimados: aún sin datos. Se calcula después de crear un informe completo con esta cuenta."
            : $"Informes estimados con la cuota incluida: ≈ {estimates.Min()}. Puede variar según el Excel y el diseño.";
        var balance = snapshot.Plan == "free" ? "Free usa límites de uso; no un saldo fijo por informe." : snapshot.Credits == null ? "" : "Créditos informados: " + snapshot.Credits + ".";
        return plan + " · " + remaining + "\n" + estimate + "\n" + balance;
    }
    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
