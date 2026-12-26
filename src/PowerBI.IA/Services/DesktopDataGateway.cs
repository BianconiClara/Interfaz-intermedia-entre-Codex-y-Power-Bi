using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public sealed record DesktopSession(int ProcessId, string Report, string Server, string Database, bool Unsaved);
public sealed record DesktopTableRows(string Table, long Rows);
public sealed record DesktopDataCheck(bool Ready, bool SourcesMatch, DesktopTableRows[] Tables, int MeasureCount, DateTimeOffset RefreshedUtc);
public sealed class DesktopBusyException() : IOException("Power BI está procesando los datos.");

public interface IDesktopDataGateway
{
    Task<DesktopSession?> FindAsync(Client client, CancellationToken ct);
    void Open(Client client, Settings settings);
    void OpenForPreparation(Client client, Settings settings);
    Task ShowPreparationAsync(DesktopSession session, CancellationToken ct);
    Task<DesktopDataCheck> InspectAsync(DesktopSession session, string source, CancellationToken ct);
    Task RefreshAsync(DesktopSession session, CancellationToken ct);
    Task SaveAsync(DesktopSession session, CancellationToken ct);
    Task RefreshViewAsync(DesktopSession session, CancellationToken ct);
}

/// <summary>Local data processing plus read-only DAX verification; Desktop saves its own cache. No model-definition edits.</summary>
public sealed class DesktopDataGateway : IDesktopDataGateway
{
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out WindowBounds bounds);
    [StructLayout(LayoutKind.Sequential)] private struct WindowBounds { public int Left, Top, Right, Bottom; }
    private static bool OnScreen(WindowBounds bounds) => Screen.AllScreens.Any(screen => screen.Bounds.IntersectsWith(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)));
    private readonly string node, bridge, adomd;
    public DesktopDataGateway(Settings settings)
    {
        node = EnvironmentChecker.FindExecutable("node");
        bridge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@microsoft", "powerbi-desktop-bridge-cli", "dist", "cli.js");
        var installation = PowerBiDesktopLocator.Find(settings.PowerBiPath);
        adomd = installation == null ? "" : Path.Combine(Path.GetDirectoryName(installation.ExecutablePath)!, "Microsoft.PowerBI.AdomdClient.dll");
        if (!File.Exists(node) || !File.Exists(bridge) || !File.Exists(adomd))
            throw new IOException("Falta preparar la carga automática de Power BI en esta PC. Revisá Configuración → Verificar sistema con quien instaló la app. El informe creado se conserva.");
    }

    public void Open(Client client, Settings settings) => EnvironmentChecker.OpenPowerBi(client, settings);
    public void OpenForPreparation(Client client, Settings settings)
    {
        ProjectService.Validate(client);
        var info = PowerBiDesktopLocator.CreateOpenStartInfo(client.ProjectPath, settings.PowerBiPath);
        info.WindowStyle = ProcessWindowStyle.Normal;
        using var process = Process.Start(info) ?? throw new IOException("No se pudo preparar el informe con Power BI.");
    }
    public async Task ShowPreparationAsync(DesktopSession session, CancellationToken ct)
    {
        await ConfirmAsync(session, ct);
        RestoreWindow(session);
    }
    public async Task ShowAsync(Client client, Settings settings, CancellationToken ct)
    {
        var session = await FindAsync(client, ct);
        if (session == null) { Open(client, settings); return; }
        RestoreWindow(session);
    }
    private static void RestoreWindow(DesktopSession session)
    {
        using var process = Process.GetProcessById(session.ProcessId);
        if (process.MainWindowHandle != IntPtr.Zero)
        {
            var handle = process.MainWindowHandle;
            ShowWindow(handle, 9);
            if (GetWindowRect(handle, out var bounds) && !OnScreen(bounds))
            {
                var screen = Screen.PrimaryScreen!.WorkingArea;
                int width = Math.Min(1200, screen.Width), height = Math.Min(800, screen.Height);
                SetWindowPos(handle, IntPtr.Zero, screen.Left + (screen.Width - width) / 2, screen.Top + (screen.Height - height) / 2, width, height, 0x14);
            }
            SetForegroundWindow(handle);
        }
    }

    public async Task<DesktopSession?> FindAsync(Client client, CancellationToken ct)
    {
        var text = await RunAsync(node, [bridge, "status"], null, ct);
        using var json = JsonDocument.Parse(text);
        if (!json.RootElement.TryGetProperty("instances", out var instances) || instances.ValueKind != JsonValueKind.Array) return null;
        var matches = instances.EnumerateArray().Where(i => i.TryGetProperty("currentFilePath", out var path) &&
            string.Equals(path.GetString(), client.ProjectPath, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1) throw new IOException("Este informe está abierto en más de una ventana de Power BI. Cerrá las copias y reintentá.");
        if (matches.Length == 0)
        {
            if (instances.EnumerateArray().Any(i => i.TryGetProperty("error", out var error) && error.TryGetProperty("retryable", out var retry) && retry.ValueKind == JsonValueKind.True))
                throw new DesktopBusyException();
            return null;
        }
        var item = matches[0];
        if (!item.TryGetProperty("hasUnsavedChanges", out var unsaved) || unsaved.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !item.TryGetProperty("serverName", out var server) || !item.TryGetProperty("databaseName", out var database)) return null;
        var endpoint = server.GetString() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(endpoint, @"\Alocalhost:\d+\z")) throw new IOException("No se pudo confirmar el modelo local de este informe.");
        return new(item.GetProperty("pid").GetInt32(), item.GetProperty("currentFilePath").GetString()!, endpoint, database.GetString()!, unsaved.GetBoolean());
    }

    private async Task<DesktopSession> ConfirmAsync(DesktopSession session, CancellationToken ct)
    {
        DesktopSession? current;
        while (true)
        {
            try { current = await FindAsync(new Client(Guid.Empty, "", session.Report), ct); break; }
            catch (DesktopBusyException) { await Task.Delay(1000, ct); }
        }
        if (current == null || current.ProcessId != session.ProcessId || current.Database != session.Database || current.Server != session.Server)
            throw new IOException("La ventana de Power BI cambió. Volvé a abrir el informe desde la app.");
        return current;
    }

    public async Task<DesktopDataCheck> InspectAsync(DesktopSession session, string source, CancellationToken ct)
    {
        await ConfirmAsync(session, ct);
        var output = await ScriptAsync("InspectDesktop", new { adomdPath = adomd, server = session.Server, database = session.Database, source, inlineTablePattern = DesktopSourcePolicy.InlineTablePattern }, ct);
        var result = JsonSerializer.Deserialize<DesktopDataCheck>(output, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        return result ?? throw new IOException("Power BI no devolvió una comprobación de los datos.");
    }

    private async Task ActionAsync(DesktopSession session, string action, CancellationToken ct)
    {
        var current = await ConfirmAsync(session, ct);
        if (action == "Refresh" && current.Unsaved) throw new IOException("Guardá los cambios pendientes en Power BI y reintentá la carga desde la app.");
        await ScriptAsync("DesktopAction", new { node, bridge, processId = session.ProcessId, report = session.Report, action }, ct);
    }
    public async Task RefreshAsync(DesktopSession session, CancellationToken ct)
    {
        var current = await ConfirmAsync(session, ct);
        // The preparation service rejects pre-existing edits before taking ownership.
        // Desktop can mark its newly opened model dirty while initializing visuals.
        // Native refresh preserves that state and updates Desktop's data/cache tracking.
        await ScriptAsync("ProcessDesktop", new { node, bridge, processId = session.ProcessId, report = session.Report,
            server = session.Server, database = session.Database, adomdPath = adomd }, ct);
    }
    public Task SaveAsync(DesktopSession session, CancellationToken ct) => ActionAsync(session, "Save", ct);
    public async Task RefreshViewAsync(DesktopSession session, CancellationToken ct)
    {
        var current = await ConfirmAsync(session, ct);
        if (current.Unsaved) throw new IOException("Guardá los cambios de Power BI antes de actualizar la vista del informe.");
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PowerBI.IA.Desktop.RefreshView.mjs")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var script = await reader.ReadToEndAsync(ct);
        await RunAsync(node, ["--input-type=module", "-e", script], JsonSerializer.Serialize(new { modulePath = Path.Combine(Path.GetDirectoryName(bridge)!, "index.js"),
            processId = session.ProcessId, report = session.Report, server = session.Server, database = session.Database }), ct);
    }

    private static async Task<string> ScriptAsync(string name, object payload, CancellationToken ct)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PowerBI.IA.Desktop." + name + ".ps1")
            ?? throw new IOException("Falta un componente de carga automática. Volvé a abrir la versión completa de la aplicación.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var script = await reader.ReadToEndAsync(ct);
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        return await RunAsync(powershell, ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded], JsonSerializer.Serialize(payload), ct, name == "ProcessDesktop" ? 180 : 60);
    }

    private static async Task<string> RunAsync(string executable, string[] arguments, string? input, CancellationToken ct, int seconds = 60)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = input != null, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        if (input != null) info.StandardInputEncoding = new UTF8Encoding(false);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("No se pudo iniciar la carga de Power BI.");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token); var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            if (input != null) { await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token); process.StandardInput.Close(); }
            await process.WaitForExitAsync(timeout.Token);
            var result = await stdout; await stderr; // Drain both streams; never display internal paths, expressions or credentials.
            if (process.ExitCode != 0)
            {
                // A structured status reply may explicitly ask us to wait while Desktop is processing.
                try { using var status = JsonDocument.Parse(result); if (status.RootElement.TryGetProperty("instances", out var items) && items.ValueKind == JsonValueKind.Array) return result; }
                catch (JsonException) { }
                throw new IOException("No se pudo completar la carga automática. Revisá si Power BI pide permisos, muestra un error o tiene cambios sin guardar; después reintentá desde la app.");
            }
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Power BI tardó más de lo esperado. El informe se conserva; podés reintentar la carga."); }
        finally { if (!process.HasExited) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } } }
    }
}
