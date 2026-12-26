using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public interface ICodexService
{
    Task<string> VerifyAsync(string executable, CancellationToken ct);
    Task<CodexResult> ExecuteAsync(string executable, string folder, string prompt, bool write, IProgress<string> progress, CancellationToken ct);
}
public static class CodexEvents
{
    public static (string? Answer, bool Failed, string Status) Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line); var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type == "item.completed" && root.TryGetProperty("item", out var item) && item.TryGetProperty("type", out var kind) && kind.GetString() == "agent_message")
                return (item.GetProperty("text").GetString(), false, "Respuesta recibida");
            if (type is "error" or "turn.failed")
            {
                string? message = root.TryGetProperty("message", out var direct) && direct.ValueKind == JsonValueKind.String ? direct.GetString() : null;
                if (message == null && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var nested) && nested.ValueKind == JsonValueKind.String) message = nested.GetString();
                return (message, true, "Codex no completó la ejecución.");
            }
            return (null, type is "error" or "turn.failed", type switch { "thread.started" => "Conectando con Codex…", "turn.started" => "Analizando Power BI…", "turn.completed" => "Finalizando…", "turn.failed" or "error" => "Codex informó un error.", _ => "Trabajando…" });
        }
        catch (JsonException) { return (null, false, "Trabajando…"); }
    }
    public static string Redact(string value) => Regex.Replace(value, @"(?i)(bearer\s+\S+|sk-[a-zA-Z0-9_-]+|(?:access_token|refresh_token|api_key|password|authorization)\s*[""']?\s*[:=]\s*[""']?[^\s,""'}]+)", "[SECRETO OMITIDO]");
}
public sealed class CodexExecService : ICodexService
{
    private readonly string powerBiPath;
    public CodexExecService(string powerBiPath = "") => this.powerBiPath = powerBiPath;
    public static ProcessStartInfo StartInfo(string executable, string? folder = null, string powerBiPath = "")
    {
        if (!File.Exists(executable) || !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Codex no está instalado o no pudo encontrarse. Elegí el ejecutable codex.exe en Configuración.");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false) };
        if (folder != null) info.WorkingDirectory = folder;
        // Account authentication only; do not inherit API credentials from the caller.
        info.Environment.Remove("OPENAI_API_KEY"); info.Environment.Remove("CODEX_API_KEY");
        // The Store executable has a versioned package path. Resolve it for each child;
        // MCP/Bridge inherit this value without changing global environment or ACLs.
        PowerBiDesktopLocator.ApplyEnvironment(info, powerBiPath);
        return info;
    }
    public static async Task<(int Code, string Output)> ProbeAsync(string executable, IEnumerable<string> arguments, CancellationToken ct)
    {
        var info = StartInfo(executable); foreach (var arg in arguments) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = info }; process.Start(); process.StandardInput.Close();
        using var registration = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
        var stdout = process.StandardOutput.ReadToEndAsync(ct); var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct); return (process.ExitCode, (await stdout) + (await stderr));
    }
    public async Task<string> VerifyAsync(string executable, CancellationToken ct)
    {
        var (code, help) = await ProbeAsync(executable, ["exec", "--help"], ct);
        if (code != 0 || new[] { "--json", "--sandbox", "--cd", "--skip-git-repo-check", "--config" }.Any(flag => !help.Contains(flag))) throw new InvalidOperationException("Esta versión de Codex no ofrece las opciones necesarias. Revisá la instalación.");
        var version = await ProbeAsync(executable, ["--version"], ct);
        var login = await ProbeAsync(executable, ["login", "status"], ct);
        if (login.Code != 0) throw new InvalidOperationException("Necesitás iniciar sesión en Codex para continuar. Usá Abrir Codex en Configuración.");
        return version.Output.Trim();
    }
    public async Task<CodexResult> ExecuteAsync(string executable, string folder, string prompt, bool write, IProgress<string> progress, CancellationToken ct)
    {
        await VerifyAsync(executable, ct);
        var info = StartInfo(executable, folder, powerBiPath);
        foreach (var arg in new[] { "exec", "--json", "--color", "never", "--skip-git-repo-check", "--sandbox", write ? "workspace-write" : "read-only", "--cd", folder }) info.ArgumentList.Add(arg);
        // Complex file generation needs sustained reasoning. This process-local override keeps the user's model and global configuration.
        if (write) { info.ArgumentList.Add("--config"); info.ArgumentList.Add("model_reasoning_effort=\"high\""); }
        info.ArgumentList.Add("-");
        using var process = new Process { StartInfo = info };
        process.Start();
        using var registration = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
        string answer = ""; bool failed = false;
        async Task ReadAsync(StreamReader reader, bool stderr)
        {
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                var safe = CodexEvents.Redact(line);
                if (!stderr)
                {
                    var parsed = CodexEvents.Parse(line); if (parsed.Answer != null) answer = CodexEvents.Redact(parsed.Answer);
                    failed |= parsed.Failed;
                    progress.Report(parsed.Status);
                }
                progress.Report((stderr ? "stderr: " : "stdout: ") + safe);
            }
        }
        var readOut = ReadAsync(process.StandardOutput, false); var readErr = ReadAsync(process.StandardError, true);
        await process.StandardInput.WriteAsync(prompt.AsMemory(), ct); process.StandardInput.Close();
        await Task.WhenAll(process.WaitForExitAsync(ct), readOut, readErr);
        ct.ThrowIfCancellationRequested();
        return new(process.ExitCode, answer, failed || process.ExitCode != 0 || string.IsNullOrWhiteSpace(answer));
    }
}
