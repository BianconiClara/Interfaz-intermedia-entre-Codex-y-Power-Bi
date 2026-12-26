using System.Diagnostics;
using System.Text.Json;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;

internal static class ExcelBuildDiagnostic
{
    public static void RecoverCompleted(string idText)
    {
        var store = new LocalStore(); var id = Guid.Parse(idText);
        var jobs = store.Read("excel-reports", () => new List<ExcelReportJob>());
        var job = jobs.Single(j => j.ClientId == id);
        var client = store.Read("clients", () => new List<Client>()).Single(c => c.Id == id);
        var history = store.Read("history", () => new List<HistoryEntry>());
        var prior = history.LastOrDefault(h => h.ReportId == id && h.Action == ExcelReportActions.Build.Title && h.Backup != null)
            ?? throw new IOException("Falta el backup de la construcción pendiente.");
        var result = new ExcelReportRecoveryService().Recover(store.Root, client, job, prior.Backup!, CancellationToken.None);
        jobs[jobs.FindIndex(j => j.ClientId == id)] = result.Job; store.Save("excel-reports", jobs);
        history.Add(new HistoryEntry(DateTimeOffset.Now, client.Name, "Recuperar informe generado", 0, "Completado", result.Evidence + "\nCopia terminada recuperada sin ejecutar Codex.", result.Backup) { ReportId = id }); store.Save("history", history);
        var settings = store.Read("settings", () => new Settings()); settings.SelectedClientId = id; store.Save("settings", settings);
        Console.WriteLine("RECOVERED_WITHOUT_CODEX " + client.ProjectPath);
    }
    public static async Task RunAsync(string[] args)
    {
        var store = new LocalStore(); var id = Guid.Parse(args[1]);
        var job = store.Read("excel-reports", () => new List<ExcelReportJob>()).Single(j => j.ClientId == id);
        var client = store.Read("clients", () => new List<Client>()).Single(c => c.Id == id);
        var settings = store.Read("settings", () => new Settings());
        if (job.ApprovedPlan == null || !ExcelReportActions.IsPlanReady(job.ApprovedPlan)) throw new InvalidOperationException("No hay un plan aprobado por el usuario para construir.");
        if (job.Status == "Ready") throw new InvalidOperationException("El informe ya está marcado como preparado. Este diagnóstico solo retoma construcciones pendientes.");
        if (Process.GetProcessesByName("PBIDesktop").Length > 0) throw new IOException("Guardá y cerrá Power BI Desktop antes de construir y aplicar el informe.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        ProjectService.Validate(client);
        var baseline = SafeFiles.Snapshot(client.Folder); var backup = new ProjectService().Backup(client, ct: timeout.Token);
        var stage = Path.Combine(store.Root, "Work", "build-retry-" + Guid.NewGuid().ToString("N"));
        await Task.Run(() => SafeFiles.Copy(client.Folder, stage, timeout.Token), timeout.Token);
        var resumeIndex = Array.IndexOf(args, "--resume-model-from");
        var reuseModel = resumeIndex >= 0;
        if (reuseModel)
        {
            var previousStage = Path.GetFullPath(args[resumeIndex + 1]);
            SafeFiles.Inside(Path.Combine(store.Root, "Work"), Path.GetRelativePath(Path.Combine(store.Root, "Work"), previousStage)); SafeFiles.NoLink(previousStage);
            var previousSpec = SafeFiles.Inside(previousStage, Path.Combine("_brief", "report-spec.md"));
            if (!File.ReadAllText(previousSpec).Equals(job.ApprovedPlan, StringComparison.Ordinal)) throw new IOException("La copia anterior no corresponde al plan aprobado actual.");
            var foldersToResume = Directory.EnumerateDirectories(previousStage, "*.SemanticModel", SearchOption.TopDirectoryOnly);
            if (args.Contains("--include-pages")) foldersToResume = foldersToResume.Concat(Directory.EnumerateDirectories(previousStage, "*.Report", SearchOption.TopDirectoryOnly));
            foreach (var modelFolder in foldersToResume)
            {
                var destination = SafeFiles.Inside(stage, Path.GetFileName(modelFolder)); SafeFiles.NoLink(destination);
                // Only replace a template folder inside the fresh, app-owned work copy, never the client's project.
                if (Directory.Exists(destination)) { foreach (var _ in SafeFiles.Files(destination)) { } Directory.Delete(destination, true); }
                SafeFiles.Copy(modelFolder, destination);
            }
            Console.WriteLine("Retomando solamente el modelo ya construido de la copia anterior.");
        }
        Directory.CreateDirectory(Path.Combine(stage, "_brief")); await File.WriteAllTextAsync(Path.Combine(stage, "_brief", "report-spec.md"), job.ApprovedPlan, timeout.Token);
        var context = await new ExcelPromptPreparationService().PrepareAsync(client, stage, job, timeout.Token);
        string lastStatus = "", answer = ""; bool applying = false; var watch = Stopwatch.StartNew();
        var progress = new Progress<string>(line => { if (!line.StartsWith("stdout:") && !line.StartsWith("stderr:") && line != lastStatus) { lastStatus = line; Console.WriteLine(line); } });
        Console.WriteLine("COPIA: " + stage); Console.WriteLine("BACKUP: " + backup);
        try
        {
            var result = await new ExcelReportBuildService().ExecuteAsync(new CodexExecService(), EnvironmentChecker.FindExecutable("codex", settings.CodexPath), client, stage, job.Instructions, settings.SkillsFolder, context, progress, timeout.Token, reusePreparedModel: reuseModel);
            answer = result.Answer;
            if (result.Failed) throw new IOException("Codex no completó la construcción. " + result.Answer);
            ProjectService.Validate(client with { ProjectPath = Path.Combine(stage, Path.GetFileName(client.ProjectPath)) });
            foreach (var file in SafeFiles.Files(stage).Where(f => Path.GetExtension(f).Equals(".json", StringComparison.OrdinalIgnoreCase))) { using var parsed = JsonDocument.Parse(await File.ReadAllTextAsync(file, timeout.Token)); }
            var evidence = ExcelBuildValidator.Validate(stage, job.ImportedFilePath, job.SourceSha256);
            var changes = ProjectService.Changed(client.Folder, stage, includeDeleted: true);
            ExcelBuildScope.Validate(client, changes);
            await File.WriteAllTextAsync(Path.Combine(stage, ".powerbi-ia", "build-answer.md"), answer);
            Console.WriteLine("VERIFICADO: " + changes.Length + " archivos cambiados.\n" + evidence);
            if (args.Contains("--apply"))
            {
                if (Process.GetProcessesByName("PBIDesktop").Length > 0) throw new IOException("Desktop se abrió durante la construcción. No se aplicaron los cambios.");
                var latest = store.Read("excel-reports", () => new List<ExcelReportJob>()); var index = latest.FindIndex(j => j.ClientId == id);
                if (index < 0 || latest[index].ApprovedPlan != job.ApprovedPlan || latest[index].Instructions != job.Instructions || latest[index].SourceSha256 != job.SourceSha256) throw new IOException("El pedido cambió durante la construcción. Se conserva la copia para revisar.");
                var removed = baseline.Keys.Where(r => !File.Exists(SafeFiles.Inside(stage, r))).ToHashSet(StringComparer.OrdinalIgnoreCase);
                applying = true; ProjectService.Apply(client.Folder, stage, baseline, removed);
                latest[index] = latest[index] with { Status = "Ready", LastBuildWorkFolder = stage }; store.Save("excel-reports", latest);
                settings.SelectedClientId = client.Id; store.Save("settings", settings);
                var history = store.Read("history", () => new List<HistoryEntry>());
                history.Add(new(DateTimeOffset.Now, client.Name, ExcelReportActions.Build.Title, watch.Elapsed.TotalSeconds, "Completado", CodexEvents.Redact(answer + "\n\n" + evidence), backup)); store.Save("history", history);
                Console.WriteLine("APLICADO: " + client.ProjectPath);
            }
        }
        catch (Exception ex)
        {
            var detail = applying ? ex.Message : BuildFailureDetails.Describe(stage, ex.Message, answer);
            await File.WriteAllTextAsync(Path.Combine(stage, ".powerbi-ia", "build-failure.md"), detail);
            Console.WriteLine(detail); Environment.ExitCode = 1;
        }
    }
}
