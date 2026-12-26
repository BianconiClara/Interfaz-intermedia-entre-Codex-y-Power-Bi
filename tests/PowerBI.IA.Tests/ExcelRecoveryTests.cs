using System.Text.Json;
using PowerBI.IA.Models;
using PowerBI.IA.Services;

internal static class ExcelRecoveryTests
{
    private sealed record Fixture(string Root, Client Client, ExcelReportJob Job, string Backup);
    private static Fixture Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_recovery_" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "Client");
        Directory.CreateDirectory(Path.Combine(source, "Base.Report"));
        Directory.CreateDirectory(Path.Combine(source, "Base.SemanticModel"));
        Directory.CreateDirectory(Path.Combine(source, "Datos_entrada"));
        var client = new Client(Guid.NewGuid(), "Prueba", Path.Combine(source, "Base.pbip"));
        File.WriteAllText(client.ProjectPath, "{\"artifacts\":[{\"report\":{\"path\":\"Base.Report\"}}]}");
        File.WriteAllText(Path.Combine(source, "Base.Report", "definition.pbir"), "{}");
        File.WriteAllText(Path.Combine(source, "Base.SemanticModel", "model.tmdl"), "model Model");
        File.WriteAllText(Path.Combine(source, "AGENTS.md"), "Instrucciones conservadas");
        var excel = Path.Combine(source, "Datos_entrada", "Data.xlsx"); ExcelImportTests.CreateWorkbook(excel);
        var backup = new ProjectService().Backup(client, Path.Combine(root, "Backups", client.Id.ToString()));
        var stage = Path.Combine(root, "Work", "completed"); SafeFiles.Copy(source, stage);
        var plan = "Informe de ventas con resumen y detalle basado en las columnas del Excel.\nRESULTADO_PLAN: LISTO";
        var job = new ExcelReportJob(client.Id, excel, "", "Ventas", SafeFiles.Hash(excel), plan, "Error") { LastBuildWorkFolder = stage };
        var brief = Path.Combine(stage, "_brief"); Directory.CreateDirectory(brief);
        File.WriteAllText(Path.Combine(brief, "report-spec.md"), plan.Replace("\n", "\r\n") + "\r\n");
        File.WriteAllText(Path.Combine(brief, "phase1-engine-checks.dax"), "// Evidencia conservada, no ejecutada.");
        File.WriteAllText(Path.Combine(brief, "reference.csv"), "Mes,Total\nEnero,1");
        File.WriteAllText(Path.Combine(stage, "Base.SemanticModel", "model.tmdl"), "model Model\nexpression Source = Excel.Workbook(File.Contents(\"" + excel + "\"), null, true)");
        var page = Path.Combine(stage, "Base.Report", "definition", "pages", "page1");
        Directory.CreateDirectory(Path.Combine(page, "visuals", "visual1"));
        File.WriteAllText(Path.Combine(page, "page.json"), "{}");
        File.WriteAllText(Path.Combine(page, "visuals", "visual1", "visual.json"), "{}");
        File.WriteAllText(Path.Combine(brief, "excel-build-result.json"), JsonSerializer.Serialize(new
        {
            status = "ready", sourceFile = excel, sourceSha256 = job.SourceSha256, templateDataRemoved = true,
            pages = new[] { "Ventas" }, checks = new { dax = "not_available", pbir = "passed", visual = "not_available" },
            limitations = new[] { "Pendiente comprobar en el motor de Power BI." }
        }));
        return new(root, client, job, backup);
    }
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        await test("Fuentes: admite etiquetas literales de cascada y rechaza expresiones o fuentes dinámicas", () =>
        {
            assert(DesktopSourcePolicy.IsInlineTable("#table(type table [Paso = text, Orden = Int64.Type], {{\"Ventas netas\", 1}, {\"Costo de ventas\", 2}})"));
            assert(DesktopSourcePolicy.IsInlineTable("#table(type table [Etiqueta = nullable text], {})"));
            foreach (var expression in new[] { "let Source = Web.Contents(\"https://example.com\") in Source", "#table(type table [Paso = text], {{File.Contents(\"other.xlsx\")}})", "#table(type table [Paso = text], {{OtherQuery}})", "#table(type table [Paso = text], {{\"ok\"}}) & OtherQuery" })
                assert(!DesktopSourcePolicy.IsInlineTable(expression));
            return Task.CompletedTask;
        });
        await test("Alcance: permite DAX y CSV de evidencia; bloquea ejecutables, rutas externas y Excel", () =>
        {
            var client = new Client(Guid.NewGuid(), "Prueba", @"C:\Client\Base.pbip");
            ExcelBuildScope.Validate(client, [@"_brief\phase1-engine-checks.dax", "_brief/reference.csv", "_BRIEF/check.DAX", "Base.Report/definition/pages/p/page.json"]);
            foreach (var path in new[] { "check.dax", "Datos_entrada/check.dax", "AGENTS.md", "_brief/run.ps1", "_brief/check.dax.exe", "_brief/../AGENTS.md", @"C:\outside.csv" })
            {
                try { ExcelBuildScope.Validate(client, [path]); throw new Exception("Se permitió: " + path); }
                catch (IOException) { }
            }
            return Task.CompletedTask;
        });
        await test("Recuperación: aplica copia terminada sin Codex; conserva Excel, evidencia y backup", () =>
        {
            var f = Create(); var result = new ExcelReportRecoveryService(() => false).Recover(f.Root, f.Client, f.Job, f.Backup, CancellationToken.None);
            assert(result.Job.Status == "FilesReady" && result.Job.DataVerification == null);
            assert(File.Exists(Path.Combine(f.Client.Folder, "_brief", "phase1-engine-checks.dax")) && Directory.Exists(result.Backup));
            assert(SafeFiles.Hash(f.Job.ImportedFilePath) == f.Job.SourceSha256);
            assert(File.ReadAllText(Path.Combine(f.Client.Folder, "AGENTS.md")) == "Instrucciones conservadas");
            return Task.CompletedTask;
        });
        foreach (var kind in new[] { "cambio del cliente", "otro plan", "Excel modificado", "script externo", "backup ajeno" })
        {
            await test("Recuperación: bloquea " + kind + " sin modificar el proyecto", () =>
            {
                var f = Create(); var backup = f.Backup;
                switch (kind)
                {
                    case "cambio del cliente": File.AppendAllText(Path.Combine(f.Client.Folder, "AGENTS.md"), " editado"); break;
                    case "otro plan": File.WriteAllText(Path.Combine(f.Job.LastBuildWorkFolder!, "_brief", "report-spec.md"), "otro plan"); break;
                    case "Excel modificado": File.AppendAllText(f.Job.ImportedFilePath, " cambiado"); break;
                    case "script externo": File.WriteAllText(Path.Combine(f.Job.LastBuildWorkFolder!, "_brief", "run.ps1"), "no ejecutar"); break;
                    case "backup ajeno": backup = Path.Combine(f.Root, "Backups", Guid.NewGuid().ToString(), "backup"); break;
                }
                var before = SafeFiles.Snapshot(f.Client.Folder);
                try { new ExcelReportRecoveryService(() => false).Recover(f.Root, f.Client, f.Job, backup, CancellationToken.None); throw new Exception("Se aceptó una recuperación insegura"); }
                catch (IOException) { assert(before.OrderBy(x => x.Key).SequenceEqual(SafeFiles.Snapshot(f.Client.Folder).OrderBy(x => x.Key))); }
                return Task.CompletedTask;
            });
        }
    }
}
