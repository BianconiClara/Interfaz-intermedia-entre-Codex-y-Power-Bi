using System.Text.Json;
using System.Runtime.InteropServices;
using PowerBI.IA.Models;
using PowerBI.IA.Services;

internal static class ReportDataDiagnostic
{
    public static async Task VerifyWindowRecoveryAsync(string project)
    {
        project = Path.GetFullPath(project);
        var allowed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA", "DataLoadChecks") + Path.DirectorySeparatorChar;
        if (!project.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new IOException("La prueba requiere una copia aislada.");
        var client = new Client(Guid.NewGuid(), "Prueba de ventana visible", project);
        var gateway = new DesktopDataGateway(new Settings());
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        if (await gateway.FindAsync(client, timeout.Token) != null) throw new IOException("La copia ya estaba abierta; no se altera esa ventana.");
        gateway.OpenForPreparation(client, new Settings());
        DesktopSession? session;
        do { await Task.Delay(500, timeout.Token); session = await gateway.FindAsync(client, timeout.Token); } while (session == null);
        VisibleGateway.SimulateLegacyPlacement(session.ProcessId);
        await gateway.ShowPreparationAsync(session, timeout.Token);
        await Task.Delay(200, timeout.Token);
        if (!VisibleGateway.IsDisplayed(session.ProcessId)) throw new Exception("No se recuperó la ventana minimizada y fuera de pantalla.");
        Console.WriteLine("LEGACY_WINDOW_RECOVERY_PASSED");
        await CloseAsync(gateway, client, timeout.Token);
    }
    public static async Task RunExistingAsync(string project, string excel)
    {
        project = Path.GetFullPath(project); excel = Path.GetFullPath(excel);
        var allowed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA", "DataLoadChecks") + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(project).StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new Exception("La prueba solo usa copias aisladas.");
        var client = new Client(Guid.NewGuid(), "Prueba de apertura automática", project);
        var job = new ExcelReportJob(client.Id, excel, "", "Prueba", SafeFiles.Hash(excel), "aprobado", "FilesReady");
        var settings = new Settings(); var gateway = new DesktopDataGateway(settings);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var result = await new ReportDataPreparationService(gateway).PrepareAsync(client, settings, job,
            Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(project)!)!, "Backups"), new Progress<string>(Console.WriteLine), timeout.Token, refreshOnOpen: true);
        await gateway.ShowAsync(client, settings, timeout.Token);
        Console.WriteLine("REFRESH_ON_OPEN_PASSED " + JsonSerializer.Serialize(result));
    }
    public static async Task RunAsync(string sourceProject, string sourceExcel, bool visibleOnly = false)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA", "DataLoadChecks", Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "Informe"); SafeFiles.Copy(Path.GetDirectoryName(sourceProject)!, target);
        var client = new Client(Guid.NewGuid(), "Prueba aislada de carga", Path.Combine(target, Path.GetFileName(sourceProject)));
        var job = new ExcelReportJob(client.Id, sourceExcel, "", "Comprobación de carga", SafeFiles.Hash(sourceExcel), "aprobado", "FilesReady");
        var settings = new Settings(); var gateway = new DesktopDataGateway(settings);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var visible = new VisibleGateway(gateway);
        var result = await new ReportDataPreparationService(visible).PrepareAsync(client, settings, job, Path.Combine(root, "Backups"), new Progress<string>(Console.WriteLine), timeout.Token);
        if (!result.IsCurrent(client, job)) throw new Exception("La carga no se conservó.");
        if (visible.CheckedWindows == 0) throw new Exception("No se pudo comprobar la preparación visible.");
        Console.WriteLine("VISIBLE_PREPARATION_PASSED " + visible.CheckedWindows + " comprobaciones con Power BI visible durante la carga.");
        Console.WriteLine(JsonSerializer.Serialize(new { result, clone = client.ProjectPath }));
        if (visibleOnly)
        {
            await gateway.ShowAsync(client, settings, timeout.Token);
            var shown = await gateway.FindAsync(client, timeout.Token) ?? throw new Exception("No se mostró el informe listo.");
            if (!VisibleGateway.IsDisplayed(shown.ProcessId)) throw new Exception("El informe quedó fuera de pantalla después de la preparación.");
            Console.WriteLine("VERIFIED_AND_SAVED_PASSED");
            await CloseAsync(gateway, client, timeout.Token);
            return;
        }
        await CloseAsync(gateway, client, timeout.Token);
        gateway.Open(client, settings);
        DesktopSession? reopened;
        do { await Task.Delay(500, timeout.Token); reopened = await gateway.FindAsync(client, timeout.Token); } while (reopened == null);
        var check = await gateway.InspectAsync(reopened, sourceExcel, timeout.Token);
        if (!check.Ready || check.Tables.Any(t => t.Rows <= 0)) throw new Exception("El informe volvió a abrirse sin datos.");
        Console.WriteLine("COLD_REOPEN_PASSED " + JsonSerializer.Serialize(check));
        var refreshed = await new ReportDataPreparationService(gateway).PrepareAsync(client, settings, job,
            Path.Combine(root, "Backups"), new Progress<string>(Console.WriteLine), timeout.Token, refreshOnOpen: true);
        if (!refreshed.IsCurrent(client, job)) throw new Exception("No quedó guardada la actualización al abrir.");
        Console.WriteLine("REFRESH_ON_OPEN_PASSED " + JsonSerializer.Serialize(refreshed.Tables));
        await CloseAsync(gateway, client, timeout.Token);
        Console.WriteLine("Excel sin cambios: " + (SafeFiles.Hash(sourceExcel) == job.SourceSha256));
    }
    private static async Task CloseAsync(DesktopDataGateway gateway, Client client, CancellationToken ct)
    {
        var session = await gateway.FindAsync(client, ct);
        if (session == null || session.Unsaved) throw new Exception("No se cierra una ventana con cambios pendientes.");
        using var process = System.Diagnostics.Process.GetProcessById(session.ProcessId);
        if (!process.CloseMainWindow()) throw new Exception("No se pudo cerrar la ventana de prueba.");
        await process.WaitForExitAsync(ct);
    }
    private sealed class VisibleGateway(DesktopDataGateway inner) : IDesktopDataGateway
    {
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out Bounds bounds);
        [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }
        public int CheckedWindows;
        private bool presentationStarted;
        public static void SimulateLegacyPlacement(int processId)
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            SetWindowPos(process.MainWindowHandle, IntPtr.Zero, -32000, -32000, 1100, 750, 0x14);
            ShowWindow(process.MainWindowHandle, 6);
        }
        public static bool IsDisplayed(int processId)
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            var handle = process.MainWindowHandle;
            return !IsIconic(handle) && GetWindowRect(handle, out var bounds) && Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)));
        }
        public async Task<DesktopSession?> FindAsync(Client client, CancellationToken ct)
        {
            var session = await inner.FindAsync(client, ct);
            if (session != null && presentationStarted)
            {
                if (!IsDisplayed(session.ProcessId)) throw new Exception("Power BI se ocultó durante la carga.");
                CheckedWindows++;
            }
            return session;
        }
        public void Open(Client client, Settings settings) => throw new Exception("Se debe usar la apertura controlada de preparación.");
        public void OpenForPreparation(Client client, Settings settings) => inner.OpenForPreparation(client, settings);
        public async Task ShowPreparationAsync(DesktopSession session, CancellationToken ct)
        {
            await inner.ShowPreparationAsync(session, ct); presentationStarted = true;
            await Task.Delay(200, ct);
            if (!IsDisplayed(session.ProcessId)) throw new Exception("La preparación no dejó visible Power BI.");
            CheckedWindows++;
        }
        public Task<DesktopDataCheck> InspectAsync(DesktopSession session, string source, CancellationToken ct) => inner.InspectAsync(session, source, ct);
        public Task RefreshAsync(DesktopSession session, CancellationToken ct) => inner.RefreshAsync(session, ct);
        public Task SaveAsync(DesktopSession session, CancellationToken ct) => inner.SaveAsync(session, ct);
        public Task RefreshViewAsync(DesktopSession session, CancellationToken ct) => inner.RefreshViewAsync(session, ct);
    }
}
