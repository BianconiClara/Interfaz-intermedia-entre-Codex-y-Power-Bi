using System.Diagnostics;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;

internal static class ExcelPlanDiagnostic
{
    public static async Task RunAsync(string[] args)
    {
        var store = new LocalStore(); var jobs = store.Read("excel-reports", () => new List<ExcelReportJob>());
        var clientId = Guid.Parse(args[1]); var job = jobs.Single(j => j.ClientId == clientId);
        var client = store.Read("clients", () => new List<Client>()).Single(c => c.Id == clientId);
        var settings = store.Read("settings", () => new Settings());
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var stage = Path.Combine(store.Root, "Work", "recheck-" + Guid.NewGuid().ToString("N"));
        Console.WriteLine("Preparando una copia de lectura; no se modificará el proyecto del cliente.");
        await Task.Run(() => SafeFiles.Copy(client.Folder, stage, timeout.Token), timeout.Token);
        var context = await new ExcelPromptPreparationService().PrepareAsync(client, stage, job, timeout.Token);
        Console.WriteLine("Extracción completa del Excel terminada dentro de la app.");
        var prompt = new PromptTemplates(Path.Combine(AppContext.BaseDirectory, "Prompts")).Render(ExcelReportActions.Plan, client, stage, job.Instructions, settings.SkillsFolder, context);
        string lastStatus = "";
        var progress = new Progress<string>(line => { if (!line.StartsWith("stdout:") && !line.StartsWith("stderr:") && line != lastStatus) { lastStatus = line; Console.WriteLine(line); } });
        var watch = Stopwatch.StartNew();
        var result = await new CodexExecService().ExecuteAsync(EnvironmentChecker.FindExecutable("codex", settings.CodexPath), stage, prompt, false, progress, timeout.Token);
        watch.Stop();
        var status = ExcelPlanStatus.Parse(result.Answer);
        var resultFile = Path.Combine(stage, ".powerbi-ia", "plan-result.md"); await File.WriteAllTextAsync(resultFile, result.Answer);
        Console.WriteLine($"RESULTADO: {status.State}; exit={result.ExitCode}; segundos={watch.Elapsed.TotalSeconds:F0}; propuesta={resultFile}");
        if (args.Contains("--save-plan") && !result.Failed)
        {
            var latest = store.Read("excel-reports", () => new List<ExcelReportJob>()); var index = latest.FindIndex(j => j.ClientId == job.ClientId);
            if (index < 0 || latest[index].Instructions != job.Instructions || latest[index].SourceSha256 != job.SourceSha256 || latest[index].Status == "Ready") throw new IOException("El pedido cambió mientras se verificaba. Se conservó el resultado sin reemplazar el estado actual.");
            store.Save("excel-reports-before-reread-" + Guid.NewGuid().ToString("N"), latest);
            latest[index] = latest[index] with { LastPlan = result.Answer, ApprovedPlan = null, Status = status.Ready ? "PlanReady" : "NeedsData", WorkbookSummary = context.WorkbookSummary };
            store.Save("excel-reports", latest);
            Console.WriteLine("Propuesta guardada para revisión del usuario. No se autorizó ni inició la construcción.");
        }
        Environment.ExitCode = !result.Failed && status.Ready ? 0 : 1;
    }
}
