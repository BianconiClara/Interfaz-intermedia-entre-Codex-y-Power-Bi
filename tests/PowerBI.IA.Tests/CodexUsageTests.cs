using System.Text.Json;
using PowerBI.IA.Services;

internal static class CodexUsageTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        var now = DateTimeOffset.Now;
        var start = new CodexUsageSnapshot("free-account", "free", now.AddMinutes(-3), [new("primary:300", 10, now.AddHours(2).ToUnixTimeSeconds()), new("secondary:10080", 20, now.AddDays(2).ToUnixTimeSeconds())], null, false);
        var end = start with { ReadAt = now, Windows = [start.Windows[0] with { UsedPercent = 20 }, start.Windows[1] with { UsedPercent = 40 }] };
        await test("Cuota: estima por informe completo y toma la ventana más limitada", () =>
        {
            var costs = CodexUsageService.Measure(start, end);
            var text = CodexUsageService.Describe(end, costs, now);
            assert(costs.Length == 2 && text.Contains("≈ 3") && text.Contains("ChatGPT Free") && text.Contains("no un saldo fijo"));
            return Task.CompletedTask;
        });
        await test("Cuota: sin historial, otro usuario o ventana renovada no inventa informes", () =>
        {
            assert(CodexUsageService.Describe(end, [], now).Contains("aún sin datos"));
            assert(CodexUsageService.Measure(start, end with { AccountKey = "other" }).Length == 0);
            assert(CodexUsageService.Measure(start, end with { Windows = end.Windows.Select(w => w with { ResetsAt = w.ResetsAt + 1 }).ToArray() }).Length == 0);
            assert(CodexUsageService.Describe(end, CodexUsageService.Measure(start, end), now.AddMinutes(6)).Contains("desactualizada"));
            return Task.CompletedTask;
        });
        await test("Cuota: usa bucket Codex, omite límites ajenos y protege datos de cuenta", () =>
        {
            using var account = JsonDocument.Parse("{\"account\":{\"type\":\"chatgpt\",\"email\":\"test@example.com\",\"planType\":\"free\"}}");
            var bucket = new { primary = new { usedPercent = 25, resetsAt = now.AddHours(2).ToUnixTimeSeconds(), windowDurationMins = 300 } };
            using var limits = JsonDocument.Parse(JsonSerializer.Serialize(new { rateLimitsByLimitId = new { codex = bucket, unrelated = new { primary = new { usedPercent = 100 } } } }));
            var parsed = CodexUsageService.Parse(account.RootElement, limits.RootElement, now);
            assert(parsed.Windows.Single().UsedPercent == 25 && parsed.Plan == "free" && !parsed.AccountKey.Contains("example"));
            assert(CodexUsageService.Describe(parsed with { Blocked = true }, [], now).Contains(": 0"));
            return Task.CompletedTask;
        });
        await test("Cuota: consulta JSON RPC sin iniciar tareas ni pedir API key", async () =>
        {
            var snapshot = await new CodexUsageService().ReadAsync(Environment.ProcessPath!, CancellationToken.None);
            assert(snapshot.Plan == "free" && snapshot.Windows.Length == 1 && snapshot.Windows[0].UsedPercent == 30);
        });
    }
}
