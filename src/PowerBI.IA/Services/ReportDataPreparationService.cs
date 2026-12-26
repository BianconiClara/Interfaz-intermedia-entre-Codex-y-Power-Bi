using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

/// <summary>Files built is not data loaded. Only a completed save plus verified engine results can produce readiness.</summary>
public sealed class ReportDataPreparationService(IDesktopDataGateway gateway, TimeSpan? maximumWait = null)
{
    private readonly TimeSpan wait = maximumWait ?? TimeSpan.FromMinutes(4);

    public async Task<ReportDataVerification> PrepareAsync(Client client, Settings settings, ExcelReportJob job,
        string backupRoot, IProgress<string> progress, CancellationToken ct, bool refreshOnOpen = false)
    {
        if (!ExcelReportState.FilesBuilt(job)) throw new IOException("Primero hay que terminar de crear los archivos del informe.");
        ProjectService.Validate(client); CheckSource(job);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(wait);
        try
        {
            var token = deadline.Token;
            var existingPids = PowerBiDesktopLocator.GetRunningInstances().Select(p => p.ProcessId).ToHashSet();
            var session = await FindAvailableAsync(client, token);
            bool opened = session == null;
            if (opened)
            {
                progress.Report("Abriendo Power BI para cargar tu informe…"); gateway.OpenForPreparation(client, settings);
                while (session == null) { await Task.Delay(500, token); session = await FindAvailableAsync(client, token); }
            }
            ConfirmTarget(client, session!);
            await gateway.ShowPreparationAsync(session!, token);
            bool ownWindow = opened && !existingPids.Contains(session!.ProcessId);
            if (session!.Unsaved && !ownWindow) throw new IOException("Guardá los cambios pendientes en Power BI y reintentá desde la app. El informe creado se conserva.");
            progress.Report("Conservando una copia de seguridad…");
            await Task.Run(() => new ProjectService().Backup(client, backupRoot, token), token);
            var check = await gateway.InspectAsync(session, job.ImportedFilePath, token);
            if (!check.SourcesMatch) throw new IOException("El modelo no confirma la conexión al Excel de este informe. Se conserva pendiente para revisión.");
            if (!Usable(check) || refreshOnOpen)
            {
                progress.Report("Cargando los datos del Excel…");
                var refreshStarted = DateTimeOffset.UtcNow;
                bool activationRetried = false;
                await gateway.RefreshAsync(session, token);
                do
                {
                    await Task.Delay(1000, token);
                    check = await gateway.InspectAsync(session, job.ImportedFilePath, token);
                    if (!check.SourcesMatch) throw new IOException("Power BI no pudo confirmar la fuente de datos. Revisá el aviso en Desktop y reintentá desde la app.");
                    // A new WebView may accept its first Invoke before its handlers attach.
                    // Retry activation once only while the engine still reports no loaded data.
                    // The native gateway also refuses to invoke again while a load dialog exists.
                    if (!activationRetried && !check.Ready && check.Tables.Length == 0 &&
                        check.RefreshedUtc < refreshStarted.AddSeconds(-2) && DateTimeOffset.UtcNow - refreshStarted > TimeSpan.FromSeconds(10))
                    {
                        activationRetried = true;
                        await gateway.RefreshAsync(session, token);
                    }
                }
                while (!Usable(check) || check.RefreshedUtc < refreshStarted.AddSeconds(-2));
            }
            CheckSource(job); token.ThrowIfCancellationRequested();
            progress.Report("Verificando y guardando los datos cargados…");
            await gateway.SaveAsync(session, token);
            await WaitSavedAsync(client, session, token);
            var caches = ReportDataVerification.CachePaths(client);
            while (caches.Length == 0 || caches.Any(p => !File.Exists(p) || new FileInfo(p).Length == 0))
            { await Task.Delay(500, token); caches = ReportDataVerification.CachePaths(client); }
            progress.Report("Terminando de preparar tu informe…");
            await gateway.RefreshViewAsync(session, token);
            var final = await gateway.InspectAsync(session, job.ImportedFilePath, token);
            if (!Usable(final)) throw new IOException("La comprobación final no confirmó datos cargados. El informe se conserva para reintentar.");
            CheckSource(job);
            return new(DateTimeOffset.Now, SafeFiles.Hash(job.ImportedFilePath), ReportDataVerification.Fingerprint(client),
                caches.Select(p => new ReportCache(p, SafeFiles.Hash(p))).ToArray(), final.Tables, final.MeasureCount);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new IOException("La carga no terminó a tiempo. Revisá si Power BI pide permisos o muestra un error y pulsá Reintentar carga. El informe creado se conserva."); }
    }

    private async Task<DesktopSession> WaitSavedAsync(Client client, DesktopSession session, CancellationToken ct)
    {
        DateTimeOffset? cleanSince = null;
        while (true)
        {
            var current = await FindAvailableAsync(client, ct);
            if (current == null || current.ProcessId != session.ProcessId || current.Database != session.Database)
                throw new IOException("La ventana de Power BI cambió durante la carga. Reintentá desde la app.");
            ConfirmTarget(client, current);
            if (current.Unsaved) cleanSince = null;
            else
            {
                cleanSince ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - cleanSince >= TimeSpan.FromSeconds(2)) return current;
            }
            await Task.Delay(500, ct);
        }
    }
    private async Task<DesktopSession?> FindAvailableAsync(Client client, CancellationToken ct)
    {
        while (true)
        {
            try { return await gateway.FindAsync(client, ct); }
            catch (DesktopBusyException) { await Task.Delay(500, ct); }
        }
    }
    private static bool Usable(DesktopDataCheck check) => check.Ready && check.SourcesMatch && check.Tables.Length > 0 && check.Tables.All(t => t.Rows > 0);
    private static void ConfirmTarget(Client client, DesktopSession session)
    {
        if (!session.Report.Equals(client.ProjectPath, StringComparison.OrdinalIgnoreCase)) throw new IOException("La ventana abierta no corresponde a este informe.");
    }
    private static void CheckSource(ExcelReportJob job)
    {
        SafeFiles.NoLink(job.ImportedFilePath);
        if (!File.Exists(job.ImportedFilePath) || !SafeFiles.Hash(job.ImportedFilePath).Equals(job.SourceSha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("El Excel cambió desde la creación. Revisá el archivo antes de cargar el informe.");
    }
}
