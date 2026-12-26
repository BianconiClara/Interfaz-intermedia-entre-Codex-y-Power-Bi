using PowerBI.IA.Models;
using PowerBI.IA.Services;

internal static class ExcelReportBuildServiceTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        async Task Reject(Func<Task> action, string text)
        {
            try { await action(); }
            catch (IOException ex) { assert(ex.Message.Contains(text, StringComparison.OrdinalIgnoreCase)); return; }
            throw new Exception("Se esperaba que se detuviera la fase incompleta.");
        }
        await test("Construcción por fases: modelo, páginas y revisión ocurren en orden sobre la copia", async () =>
        {
            var f = Fixture.Create(); var before = SafeFiles.Snapshot(f.Client.Folder);
            var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WriteModel(); if (phase == 2) f.WritePages(); return Task.FromResult(new CodexResult(0, "Etapa " + phase + " terminada.", false)); });
            var result = await f.Execute(fake);
            assert(!result.Failed && fake.Prompts.Count == 3); assert(fake.Prompts[0].StartsWith("BuildExcelModel|")); assert(fake.Prompts[1].StartsWith("BuildExcelPages|")); assert(fake.Prompts[2].StartsWith("BuildExcelReport|"));
            assert(fake.Folders.All(p => p == f.Stage)); assert(fake.Modes.All(write => write));
            assert(result.Answer.Contains("Etapa 1") && result.Answer.Contains("Etapa 2") && result.Answer.Contains("Etapa 3"));
            assert(before.OrderBy(p => p.Key).SequenceEqual(SafeFiles.Snapshot(f.Client.Folder).OrderBy(p => p.Key)));
        });
        await test("Construcción por fases: respuesta sin cambios de modelo no avanza", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => Task.FromResult(new CodexResult(0, "Solo inspeccioné la plantilla.", false)));
            await Reject(async () => { await f.Execute(fake); }, "No se guardaron cambios reales"); assert(fake.Prompts.Count == 1);
        });
        await test("Construcción por fases: modelo cambiado con otra fuente no avanza", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => { f.WriteModel("C:\\FuenteAjena\\otros.xlsx"); return Task.FromResult(new CodexResult(0, "Guardé el modelo.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "conexión directa"); assert(fake.Prompts.Count == 1);
        });
        await test("Construcción por fases: conexión comentada no cuenta como conexión guardada", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => { f.WriteModel(commentOnly: true); return Task.FromResult(new CodexResult(0, "Modificado.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "conexión directa"); assert(fake.Prompts.Count == 1);
        });
        await test("Construcción por fases: bloqueo explícito conserva la explicación y detiene la secuencia", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => { f.WriteModel(); return Task.FromResult(new CodexResult(0, "La herramienta devolvió un error concreto. Bearer secret-value\nRESULTADO_ETAPA: BLOQUEADA", false)); });
            try { await f.Execute(fake); throw new Exception("No se detuvo."); }
            catch (IOException ex) { assert(ex.Message.Contains("error concreto")); assert(!ex.Message.Contains("secret-value")); assert(fake.Prompts.Count == 1); }
        });
        await test("Construcción por fases: páginas intactas no permiten revisar un informe supuestamente nuevo", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WriteModel(); return Task.FromResult(new CodexResult(0, "Etapa explicada.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "No se guardaron páginas"); assert(fake.Prompts.Count == 2);
        });
        await test("Construcción por fases: cambiar solo el formato global no sustituye crear páginas y gráficos", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WriteModel(); if (phase == 2) File.WriteAllText(Path.Combine(f.Stage, "Base.Report", "report.json"), "{\"format\":true}"); return Task.FromResult(new CodexResult(0, "Hecho.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "No se guardaron páginas"); assert(fake.Prompts.Count == 2);
        });
        await test("Construcción por fases: JSON roto en una página informa la fase y no avanza", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WriteModel(); if (phase == 2) { f.WritePages(); File.WriteAllText(f.PagePath, "broken"); } return Task.FromResult(new CodexResult(0, "Respuesta de la etapa.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "JSON válida"); assert(fake.Prompts.Count == 2);
        });
        await test("Construcción por fases: error CLI detiene la fase y conserva su respuesta", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((phase, _) => { if (phase == 1) { f.WriteModel(); return Task.FromResult(new CodexResult(0, "Modelo guardado.", false)); } return Task.FromResult(new CodexResult(7, "No se pudo ejecutar el validador.", true)); });
            await Reject(async () => { await f.Execute(fake); }, "No se pudo ejecutar el validador"); assert(fake.Prompts.Count == 2);
        });
        await test("Construcción por fases: cancelar no inicia la fase siguiente", async () =>
        {
            var f = Fixture.Create(); using var cts = new CancellationTokenSource(); var fake = new FakeCodex((_, _) => { f.WriteModel(); cts.Cancel(); return Task.FromResult(new CodexResult(0, "Modelo guardado.", false)); });
            try { await f.Execute(fake, cts.Token); throw new Exception("No se canceló."); } catch (OperationCanceledException) { assert(fake.Prompts.Count == 1); }
        });
        await test("Construcción por fases: la revisión final también debe completar correctamente", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WriteModel(); if (phase == 2) f.WritePages(); return Task.FromResult(phase == 3 ? new CodexResult(1, "PBIR tiene un vínculo inválido.", true) : new CodexResult(0, "Guardado.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "vínculo inválido"); assert(fake.Prompts.Count == 3);
        });
        await test("Construcción por fases: rechaza operar directamente sobre el original", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => Task.FromResult(new CodexResult(0, "No debería ejecutarse.", false)));
            await Reject(async () => { await new ExcelReportBuildService(f.Prompts).ExecuteAsync(fake, "fake.exe", f.Client, f.Client.Folder, "Pedido", "Skills", f.Context, new Progress<string>(), CancellationToken.None); }, "copia de trabajo"); assert(fake.Prompts.Count == 0);
        });
        await test("Construcción por fases: Excel protegido no puede cambiarse durante el modelo", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => { f.WriteModel(); File.WriteAllText(f.Context.StagedDataPath, "alterado"); return Task.FromResult(new CodexResult(0, "Modelo creado.", false)); });
            await Reject(async () => { await f.Execute(fake); }, "Excel o las instrucciones protegidas"); assert(fake.Prompts.Count == 1);
        });
        await test("Construcción por fases: continúa páginas parcialmente guardadas sin repetir el modelo", async () =>
        {
            var f = Fixture.Create();
            var fake = new FakeCodex((phase, _) =>
            {
                if (phase == 1) f.WriteModel();
                if (phase == 2) { f.WritePages(); return Task.FromResult(new CodexResult(0, "Guardé gráficos; falta completar filtros.\nRESULTADO_ETAPA: CONTINUAR", false)); }
                return Task.FromResult(new CodexResult(0, "Etapa completada.", false));
            });
            await f.Execute(fake); assert(fake.Prompts.Count == 4);
            assert(fake.Prompts[1].StartsWith("BuildExcelPages|") && fake.Prompts[2].StartsWith("BuildExcelPages|"));
            assert(fake.Prompts[2].Contains("falta completar filtros"));
        });
        await test("Construcción por fases: no reintenta una continuación sin progreso guardado", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WriteModel(); return Task.FromResult(new CodexResult(0, phase == 1 ? "Modelo guardado." : "No guardé nada.\nRESULTADO_ETAPA: CONTINUAR", false)); });
            await Reject(async () => await f.Execute(fake), "todavía no quedó terminada"); assert(fake.Prompts.Count == 2);
        });
        await test("Construcción por fases: retoma un modelo de la copia sin volver a generarlo", async () =>
        {
            var f = Fixture.Create(); f.WriteModel();
            var fake = new FakeCodex((phase, _) => { if (phase == 1) f.WritePages(); return Task.FromResult(new CodexResult(0, "Guardado.", false)); });
            await new ExcelReportBuildService(f.Prompts).ExecuteAsync(fake, "fake.exe", f.Client, f.Stage, "Pedido", "Skills", f.Context, new Progress<string>(), CancellationToken.None, reusePreparedModel: true);
            assert(fake.Prompts.Count == 2 && fake.Prompts[0].StartsWith("BuildExcelPages|"));
        });
        await test("Construcción por fases: no inicia si falta la propuesta lista aprobada", async () =>
        {
            var f = Fixture.Create(); var fake = new FakeCodex((_, _) => Task.FromResult(new CodexResult(0, "No debería ejecutarse.", false)));
            await Reject(async () => { await new ExcelReportBuildService(f.Prompts).ExecuteAsync(fake, "fake.exe", f.Client, f.Stage, "Pedido", "Skills", f.Context with { ApprovedPlan = "" }, new Progress<string>(), CancellationToken.None); }, "plan listo"); assert(fake.Prompts.Count == 0);
        });
    }

    private sealed class FakeCodex(Func<int, CancellationToken, Task<CodexResult>> execute) : ICodexService
    {
        public List<string> Prompts { get; } = [];
        public List<string> Folders { get; } = [];
        public List<bool> Modes { get; } = [];
        public Task<string> VerifyAsync(string executable, CancellationToken ct) => Task.FromResult("fake");
        public Task<CodexResult> ExecuteAsync(string executable, string folder, string prompt, bool write, IProgress<string> progress, CancellationToken ct)
        { Prompts.Add(prompt); Folders.Add(folder); Modes.Add(write); return execute(Prompts.Count, ct); }
    }
    private sealed record Fixture(Client Client, string Stage, string Prompts, ExcelPromptContext Context)
    {
        public string PagePath => Path.Combine(Stage, "Base.Report", "definition", "pages", "new", "page.json");
        public static Fixture Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "PowerBI_IA_phases_" + Guid.NewGuid().ToString("N")); var original = Path.Combine(root, "Original"); var stage = Path.Combine(root, "Stage"); var prompts = Path.Combine(root, "Prompts");
            Directory.CreateDirectory(original); Directory.CreateDirectory(prompts); Directory.CreateDirectory(Path.Combine(original, "Datos_entrada")); Directory.CreateDirectory(Path.Combine(original, "Base.Report", "definition", "pages", "old", "visuals", "old")); Directory.CreateDirectory(Path.Combine(original, "Base.SemanticModel", "definition", "tables"));
            var pbip = Path.Combine(original, "Base.pbip"); File.WriteAllText(pbip, "{\"artifacts\":[{\"report\":{\"path\":\"Base.Report\"}}]}");
            File.WriteAllText(Path.Combine(original, "Base.Report", "definition.pbir"), "{}"); File.WriteAllText(Path.Combine(original, "Base.Report", "definition", "pages", "old", "page.json"), "{\"name\":\"old\"}"); File.WriteAllText(Path.Combine(original, "Base.Report", "definition", "pages", "old", "visuals", "old", "visual.json"), "{\"name\":\"old\"}");
            File.WriteAllText(Path.Combine(original, "Base.SemanticModel", "definition", "tables", "Template.tmdl"), "table Template"); File.WriteAllText(Path.Combine(original, "AGENTS.md"), "Instrucciones del proyecto.");
            var final = Path.Combine(original, "Datos_entrada", "Libro.xlsx"); File.WriteAllText(final, "bytes de fixture; no es un informe de Power BI real"); SafeFiles.Copy(original, stage);
            foreach (var key in new[] { "BuildExcelModel", "BuildExcelPages", "BuildExcelReport" }) File.WriteAllText(Path.Combine(prompts, key + ".txt"), key + "|{{PROJECT_PATH}}|{{DATA_FILE_PATH}}|{{APPROVED_PLAN}}|{{USER_REQUEST}}");
            return new Fixture(new Client(Guid.NewGuid(), "Prueba", pbip), stage, prompts, new ExcelPromptContext(final, Path.Combine(stage, "Datos_entrada", "Libro.xlsx"), "Datos de la prueba", "Dos páginas de ventas.\nRESULTADO_PLAN: LISTO", SafeFiles.Hash(final)));
        }
        public Task<CodexResult> Execute(ICodexService codex, CancellationToken ct = default) => new ExcelReportBuildService(Prompts).ExecuteAsync(codex, "fake.exe", Client, Stage, "Pedido", "Skills", Context, new Progress<string>(), ct);
        public void WriteModel(string? source = null, bool commentOnly = false)
        {
            var path = Path.Combine(Stage, "Base.SemanticModel", "definition", "tables", "Datos.tmdl"); var expression = "File.Contents(\"" + (source ?? Context.FinalDataPath).Replace("\"", "\"\"", StringComparison.Ordinal) + "\")";
            File.WriteAllText(path, "table Datos\n\tpartition Datos = m\n\t\tsource =\n" + (commentOnly ? "\t\t\t// " : "\t\t\t") + "Excel.Workbook(" + expression + ", null, true)");
        }
        public void WritePages()
        {
            var visual = Path.Combine(Path.GetDirectoryName(PagePath)!, "visuals", "new", "visual.json"); Directory.CreateDirectory(Path.GetDirectoryName(visual)!);
            File.WriteAllText(PagePath, "{\"name\":\"new\",\"displayName\":\"Resumen\"}"); File.WriteAllText(visual, "{\"name\":\"new\",\"visual\":{\"visualType\":\"card\"}}");
        }
    }
}
