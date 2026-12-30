using System.Diagnostics;
using System.Text.Json;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;

Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
Console.InputEncoding = new System.Text.UTF8Encoding(false);
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
if (args.Contains("--setup-tests"))
{
    Environment.ExitCode = FirstRunSetupTests.Run();
    return;
}
if (args.Contains("--check-setup-environment"))
{
    try
    {
        var setup = new FirstRunSetupService(new LocalStore(Path.Combine(Path.GetTempPath(), "PowerBI_setup_check_" + Guid.NewGuid().ToString("N"))));
        var detected = new Settings(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var checks = await setup.InspectAsync(detected, timeout.Token);
        foreach (var check in checks) Console.WriteLine((check.Ok ? "PASS " : "FAIL ") + check.Name);
        await setup.VerifyAccountAsync(detected, timeout.Token);
        Console.WriteLine("PASS Existing ChatGPT session verified without an AI task");
        setup.EnsureTemplate(detected); Console.WriteLine("PASS Included base configured in isolated state");
        Environment.ExitCode = checks.All(c => c.Ok) ? 0 : 1;
    }
    catch (Exception ex) { Console.Error.WriteLine(CodexEvents.Redact(ex.Message)); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--notification-tests"))
{
    Environment.ExitCode = CompletionNotificationTests.Run();
    return;
}
if (args.Length == 3 && args[0] == "--verify-linked-files-ui")
{
    try { await ClientFilesUiDiagnostic.RunAsync(args[1], args[2]); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--linked-files-tests"))
{
    int ok = 0, errors = 0;
    await ClientReportFilesTests.RunAsync(async (name, action) => { try { await action(); Console.WriteLine("PASS " + name); ok++; } catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex); errors++; } }, value => { if (!value) throw new Exception("Assertion failed"); });
    Console.WriteLine($"RESULT: {ok} passed, {errors} failed."); Environment.ExitCode = errors == 0 ? 0 : 1; return;
}
if (args.Length == 2 && args[0] == "--verify-window-recovery")
{
    try { await ReportDataDiagnostic.VerifyWindowRecoveryAsync(args[1]); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Length == 3 && args[0] == "--recover-completed-build" && args[2] == "--apply")
{
    try { ExcelBuildDiagnostic.RecoverCompleted(args[1]); }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--recovery-tests"))
{
    int ok = 0, errors = 0;
    await ExcelRecoveryTests.RunAsync(async (name, action) => { try { await action(); Console.WriteLine("PASS " + name); ok++; } catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex); errors++; } }, value => { if (!value) throw new Exception("Assertion failed"); });
    Console.WriteLine($"RESULT: {ok} passed, {errors} failed."); Environment.ExitCode = errors == 0 ? 0 : 1; return;
}
if (args.Length == 2 && args[0] == "--verify-codex-usage")
{
    try
    {
        var snapshot = await new CodexUsageService().ReadAsync(args[1], CancellationToken.None);
        Console.WriteLine(CodexUsageService.Describe(snapshot, [], DateTimeOffset.Now));
    }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("app-server"))
{
    while (await Console.In.ReadLineAsync() is { } line)
    {
        using var doc = JsonDocument.Parse(line); var request = doc.RootElement;
        var method = request.GetProperty("method").GetString();
        if (method == "initialized") continue;
        object result = method switch
        {
            "initialize" => new { },
            "account/read" => new { account = new { type = "chatgpt", email = "test@example.com", planType = "free" } },
            "account/rateLimits/read" => new { rateLimits = new { limitId = "codex", primary = new { usedPercent = 30, windowDurationMins = 300, resetsAt = DateTimeOffset.Now.AddHours(2).ToUnixTimeSeconds() } } },
            _ => throw new Exception("Unexpected account operation")
        };
        Console.WriteLine(JsonSerializer.Serialize(new { id = request.GetProperty("id").GetInt32(), result }));
    }
    return;
}
if (args.Length == 3 && args[0] == "--verify-auto-load")
{
    try { await ReportDataDiagnostic.RunAsync(args[1], args[2]); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Length == 3 && args[0] == "--verify-visible-preparation")
{
    try { await ReportDataDiagnostic.RunAsync(args[1], args[2], visibleOnly: true); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Length == 3 && args[0] == "--verify-open-refresh")
{
    try { await ReportDataDiagnostic.RunExistingAsync(args[1], args[2]); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--data-tests"))
{
    int ok = 0, errors = 0;
    await ReportDataPreparationTests.RunAsync(async (name, action) => { try { await action(); Console.WriteLine("PASS " + name); ok++; } catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex); errors++; } }, value => { if (!value) throw new Exception("Assertion failed"); });
    Console.WriteLine($"RESULT: {ok} passed, {errors} failed."); Environment.ExitCode = errors == 0 ? 0 : 1; return;
}
if (args.Contains("--wizard-only"))
{
    int wizardPassed = 0, wizardFailed = 0;
    await ReportWizardTests.RunAsync(async (name, action) =>
    {
        try { await action(); Console.WriteLine("PASS " + name); wizardPassed++; }
        catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex); wizardFailed++; }
    }, value => { if (!value) throw new Exception("Assertion failed"); });
    Console.WriteLine($"RESULT: {wizardPassed} passed, {wizardFailed} failed."); Environment.ExitCode = wizardFailed == 0 ? 0 : 1; return;
}
if (args.Length >= 2 && args[0] == "--recheck-excel-plan") { await ExcelPlanDiagnostic.RunAsync(args); return; }
if (args.Length >= 2 && args[0] == "--retry-excel-build") { await ExcelBuildDiagnostic.RunAsync(args); return; }
if (args.Length == 3 && args[0] == "--prune-report") { PruneReportDiagnostic.Run(args); return; }
if (args.Length == 3 && args[0] == "--prepare-template")
{
    var sourceProject = Path.GetFullPath(args[1]); var targetFolder = Path.GetFullPath(args[2]);
    var sourceFolder = Path.GetDirectoryName(sourceProject)!; var stem = Path.GetFileNameWithoutExtension(sourceProject);
    if (!File.Exists(sourceProject) || !Path.GetExtension(sourceProject).Equals(".pbip", StringComparison.OrdinalIgnoreCase)) throw new IOException("Elegí un PBIP existente.");
    if (Directory.Exists(targetFolder)) throw new IOException("La carpeta de destino ya existe. No se sobrescribirá.");
    var report = Path.Combine(sourceFolder, stem + ".Report"); var model = Path.Combine(sourceFolder, stem + ".SemanticModel");
    if (!Directory.Exists(report) || !Directory.Exists(model)) throw new IOException("No se encontraron las carpetas Report y SemanticModel correspondientes.");
    SafeFiles.NoLink(sourceProject); SafeFiles.NoLink(targetFolder);
    Directory.CreateDirectory(targetFolder); File.Copy(sourceProject, Path.Combine(targetFolder, Path.GetFileName(sourceProject)));
    SafeFiles.Copy(report, Path.Combine(targetFolder, Path.GetFileName(report))); SafeFiles.Copy(model, Path.Combine(targetFolder, Path.GetFileName(model)));
    ProjectService.Validate(new Client(Guid.NewGuid(), "Plantilla preparada", Path.Combine(targetFolder, Path.GetFileName(sourceProject))));
    Console.WriteLine("Plantilla preparada sin modificar el original: " + targetFolder); return;
}
if (args.Contains("exec") || args.Contains("--version") || args.Contains("login"))
{
    if (args.Contains("--help")) Console.WriteLine("--json --sandbox --cd --skip-git-repo-check --config");
    else if (args.Contains("--version")) Console.WriteLine("fake-codex 1.0");
    else if (args.Contains("login")) Console.WriteLine("Logged in using ChatGPT");
    else
    {
        var prompt = await Console.In.ReadToEndAsync();
        if (prompt.Contains("SLOW")) await Task.Delay(30000);
        Console.WriteLine(JsonSerializer.Serialize(new { type = "item.completed", item = new { type = "agent_message", text = "RECIBIDO: " + prompt } }));
        Console.Error.WriteLine("diagnóstico simulado");
        Console.WriteLine("{\"type\":\"turn.completed\"}");
    }
    return;
}

var root = Path.Combine(Path.GetTempPath(), "PowerBI_IA_tests_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
int passed = 0, failed = 0;
async Task Test(string name, Func<Task> body)
{
    try { await body(); Console.WriteLine("PASS " + name); passed++; }
    catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex.Message); failed++; }
}
void Assert(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
void Reject(Action body) { try { body(); } catch (ArgumentException) { return; } catch (IOException) { return; } throw new Exception("Expected rejection"); }
Task Sync(Action action) { action(); return Task.CompletedTask; }
var template = Path.Combine(root, "Template"); Directory.CreateDirectory(template);
File.WriteAllText(Path.Combine(template, "Test.pbip"), "{\"artifacts\":[{\"report\":{\"path\":\"Test.Report\"}}]}");
Directory.CreateDirectory(Path.Combine(template, "Test.Report")); File.WriteAllText(Path.Combine(template, "Test.Report", "definition.pbir"), "{}");
Directory.CreateDirectory(Path.Combine(template, "Test.SemanticModel")); File.WriteAllText(Path.Combine(template, "Test.SemanticModel", "model.tmdl"), "model Model");
Directory.CreateDirectory(Path.Combine(template, "node_modules")); File.WriteAllText(Path.Combine(template, "node_modules", "skip.txt"), "skip");
Directory.CreateDirectory(Path.Combine(template, "skills-for-fabric")); File.WriteAllText(Path.Combine(template, "skills-for-fabric", "skip.txt"), "skip");
var settings = new Settings { ClientsFolder = Path.Combine(root, "Clientes"), TemplateFolder = template };
await CodexUsageTests.RunAsync(Test, Assert);
await ClientReportFilesTests.RunAsync(Test, Assert);
await ExcelRecoveryTests.RunAsync(Test, Assert);
var service = new ProjectService(); Client? client = null;
await Test("PBIP único detectado", () => Sync(() => Assert(ProjectService.Detect(template).EndsWith("Test.pbip"))));
await Test("PBIP ausente rechazado", () => Sync(() => Reject(() => ProjectService.Detect(root))));
await Test("No usar todo el Escritorio como carpeta de proyecto", () => Sync(() =>
{
    var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    Reject(() => ProjectService.Detect(desktop)); Reject(() => ProjectService.Validate(new Client(Guid.NewGuid(), "Escritorio", Path.Combine(desktop, "example.pbip"))));
}));
await Test("PBIP ambiguo rechazado", () => Sync(() => { var file = Path.Combine(template, "Other.pbip"); File.WriteAllText(file, "{}"); Reject(() => ProjectService.Detect(template)); File.Delete(file); }));
await Test("Nombre válido", () => Sync(() => Assert(ProjectService.ValidateName(" ACME SRL ") == "ACME SRL")));
foreach (var bad in new[] { "", "..", "a/b", "CON", "LPT1.xlsx", "nombre.", new string('a', 81) })
    await Test("Nombre inválido: " + bad, () => Sync(() => Reject(() => ProjectService.ValidateName(bad))));
await Test("Escape de ruta rechazado", () => Sync(() => Reject(() => SafeFiles.Inside(root, "../escape"))));
await Test("OneDrive cloud tags permitidos; enlaces y tags desconocidos rechazados", () => Sync(() =>
{
    for (uint i = 0; i < 16; i++) Assert(WindowsReparsePoints.IsCloudTag(0x9000001A | (i << 12)));
    foreach (uint tag in new uint[] { 0, 0xA000000C, 0xA0000003, 0x9000001C, 0x8000001B, 0xFFFFFFFF }) Assert(!WindowsReparsePoints.IsCloudTag(tag));
}));
await Test("Junction de Windows rechazada antes de copiar", () => Sync(() =>
{
    var junction = Path.Combine(root, "Junction"); var info = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var arg in new[] { "/d", "/c", "mklink", "/J", junction, template }) info.ArgumentList.Add(arg);
    using var process = Process.Start(info)!; process.WaitForExit();
    if (process.ExitCode != 0) throw new IOException("No se pudo crear junction de prueba: " + process.StandardError.ReadToEnd());
    Assert(WindowsReparsePoints.GetTag(junction) == 0xA0000003); Reject(() => SafeFiles.NoLink(junction)); Reject(() => SafeFiles.NoLink(Path.Combine(junction, "Test.pbip"))); Reject(() => SafeFiles.Copy(junction, Path.Combine(root, "JunctionCopy")));
}));
await Test("Copia dentro del origen rechazada", () => Sync(() => Reject(() => SafeFiles.Copy(template, Path.Combine(template, "nested")))));
await Test("Crear cliente desde plantilla sin alterar original", () => Sync(() =>
{
    var before = SafeFiles.Snapshot(template); client = service.FromTemplate("ACME SRL", settings);
    Assert(File.Exists(client.ProjectPath)); Assert(Directory.Exists(Path.Combine(client.Folder, "Datos_entrada"))); Assert(File.Exists(Path.Combine(client.Folder, "AGENTS.md")));
    Assert(!Directory.Exists(Path.Combine(client.Folder, "node_modules"))); Assert(!Directory.Exists(Path.Combine(client.Folder, "skills-for-fabric")));
    Assert(before.OrderBy(p => p.Key).SequenceEqual(SafeFiles.Snapshot(template).OrderBy(p => p.Key)));
}));
await Test("Backup PBIP, reporte y modelo; exclusiones", () => Sync(() =>
{
    var backup = service.Backup(client!, Path.Combine(root, "Backups"));
    Assert(File.Exists(Path.Combine(backup, "Test.pbip"))); Assert(File.Exists(Path.Combine(backup, "Test.Report", "definition.pbir"))); Assert(File.Exists(Path.Combine(backup, "Test.SemanticModel", "model.tmdl"))); Assert(!Directory.Exists(Path.Combine(backup, "node_modules")));
}));
await Test("Persistencia JSON configuración e historial", () => Sync(() =>
{
    var store = new LocalStore(Path.Combine(root, "Store")); store.Save("settings", settings);
    Assert(store.Read("settings", () => new Settings()).ClientsFolder == settings.ClientsFolder);
    var entries = new List<HistoryEntry> { new(DateTimeOffset.Now, "ACME", "Analizar", 2, "Completado", "Respuesta", null) }; store.Save("history", entries); Assert(store.Read("history", () => new List<HistoryEntry>()).Single().Summary == "Respuesta");
}));
await Test("Prompts sustituyen variables sin reevaluar pregunta", () => Sync(() =>
{
    var folder = Path.Combine(root, "Prompts"); Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "Question.txt"), "{{CLIENT_NAME}} {{PROJECT_PATH}} {{USER_REQUEST}}");
    var prompt = new PromptTemplates(folder).Render(Actions.All.Last(), client!, client!.Folder, "{{CLIENT_NAME}} & $(echo test)", "");
    Assert(prompt.StartsWith("ACME SRL")); Assert(prompt.EndsWith("{{CLIENT_NAME}} & $(echo test)"));
}));
await Test("Parsing JSON de respuesta y error", () => Sync(() =>
{
    Assert(CodexEvents.Parse("{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"Hola\"}}").Answer == "Hola"); Assert(CodexEvents.Parse("{\"type\":\"turn.failed\"}").Failed); Assert(CodexEvents.Parse("broken").Answer == null);
    Assert(CodexEvents.Parse("{\"type\":\"error\",\"message\":\"Usage limit reached\"}").Answer == "Usage limit reached");
    Assert(CodexEvents.Parse("{\"type\":\"turn.failed\",\"error\":{\"message\":\"Request failed\"}}").Answer == "Request failed");
}));
await Test("Redacción de secretos", () => Sync(() => Assert(!CodexEvents.Redact("Bearer secret123 password=abc sk-test1234").Contains("secret123"))));
await Test("PBIP con referencia externa rechazado", () => Sync(() =>
{
    var invalid = Path.Combine(root, "Unsafe"); Directory.CreateDirectory(invalid); var path = Path.Combine(invalid, "bad.pbip"); File.WriteAllText(path, "{\"artifacts\":[{\"report\":{\"path\":\"../Template/Test.Report\"}}]}"); Reject(() => ProjectService.Validate(new Client(Guid.NewGuid(), "Unsafe", path)));
}));
await Test("Conflicto de ediciones concurrentes rechazado", () => Sync(() =>
{
    var stage = Path.Combine(root, "ConflictStage"); SafeFiles.Copy(client!.Folder, stage); var baseline = SafeFiles.Snapshot(client.Folder); File.WriteAllText(Path.Combine(client.Folder, "concurrent.txt"), "edición"); Reject(() => ProjectService.Apply(client.Folder, stage, baseline));
}));
await Test("Aplicar cambios conserva originales hasta confirmar", () => Sync(() =>
{
    var stage = Path.Combine(root, "ApplyStage"); SafeFiles.Copy(client!.Folder, stage); var baseline = SafeFiles.Snapshot(client.Folder); File.WriteAllText(Path.Combine(stage, "new.txt"), "nuevo"); Assert(!File.Exists(Path.Combine(client.Folder, "new.txt"))); ProjectService.Apply(client.Folder, stage, baseline); Assert(File.ReadAllText(Path.Combine(client.Folder, "new.txt")) == "nuevo");
}));
await Test("Eliminación de archivo rechazada", () => Sync(() =>
{
    var stage = Path.Combine(root, "DeleteStage"); SafeFiles.Copy(client!.Folder, stage); var baseline = SafeFiles.Snapshot(client.Folder); File.Delete(Path.Combine(stage, "Test.pbip")); Reject(() => ProjectService.Apply(client.Folder, stage, baseline));
}));
await Test("Rollback recupera originales ante fallo de aplicación", () => Sync(() =>
{
    var source = Path.Combine(root, "RollbackSource"); Directory.CreateDirectory(source); File.WriteAllText(Path.Combine(source, "a.txt"), "original"); Directory.CreateDirectory(Path.Combine(source, "z.txt"));
    var stage = Path.Combine(root, "RollbackStage"); SafeFiles.Copy(source, stage); File.WriteAllText(Path.Combine(stage, "a.txt"), "cambio"); File.WriteAllText(Path.Combine(stage, "z.txt"), "colisión con directorio");
    Reject(() => ProjectService.Apply(source, stage, SafeFiles.Snapshot(source))); Assert(File.ReadAllText(Path.Combine(source, "a.txt")) == "original");
}));
await Test("Proceso Codex: stdin, stdout, stderr sin shell", async () =>
{
    var result = await new CodexExecService().ExecuteAsync(Environment.ProcessPath!, root, "texto & $(whoami) \" ;\nsegunda línea", false, new Progress<string>(), CancellationToken.None);
    Assert(!result.Failed && result.Answer.Contains("$(whoami)") && result.Answer.Contains("segunda línea"));
});
await Test("Cancelar árbol del proceso Codex", async () =>
{
    using var cts = new CancellationTokenSource(1500); var watch = Stopwatch.StartNew();
    try { await new CodexExecService().ExecuteAsync(Environment.ProcessPath!, root, "SLOW", true, new Progress<string>(), cts.Token); throw new Exception("No cancellation"); }
    catch (OperationCanceledException) { Assert(watch.Elapsed.TotalSeconds < 8); }
});
await Test("Aplicación limpia directorios de visuales retirados y conserva carpetas vacías ajenas", () => Sync(() =>
{
    var source = Path.Combine(root, "EmptyVisualSource"); var visual = Path.Combine("Base.Report", "definition", "pages", "old", "visuals", "old", "visual.json");
    var page = Path.Combine("Base.Report", "definition", "pages", "old", "page.json");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, visual))!); File.WriteAllText(Path.Combine(source, visual), "{}"); File.WriteAllText(Path.Combine(source, page), "{}");
    var userFolder = Path.Combine(source, "Base.Report", "Notas vacías del usuario"); Directory.CreateDirectory(userFolder);
    var stage = Path.Combine(root, "EmptyVisualStage"); SafeFiles.Copy(source, stage); var baseline = SafeFiles.Snapshot(source);
    File.Delete(Path.Combine(stage, visual)); File.Delete(Path.Combine(stage, page));
    ProjectService.Apply(source, stage, baseline, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { visual, page });
    Assert(!Directory.Exists(Path.Combine(source, "Base.Report", "definition", "pages", "old"))); Assert(Directory.Exists(userFolder));
}));
await Test("Rollback retira directorios nuevos vacíos para no dejar gráficos inválidos", () => Sync(() =>
{
    var source = Path.Combine(root, "RollbackVisualSource"); Directory.CreateDirectory(Path.Combine(source, "Base.Report")); File.WriteAllText(Path.Combine(source, "Base.Report", "keep.json"), "{}");
    Directory.CreateDirectory(Path.Combine(source, "Base.Report", "z-collision.txt"));
    var stage = Path.Combine(root, "RollbackVisualStage"); SafeFiles.Copy(source, stage); var baseline = SafeFiles.Snapshot(source);
    var added = Path.Combine(stage, "Base.Report", "definition", "pages", "new", "visuals", "new", "visual.json"); Directory.CreateDirectory(Path.GetDirectoryName(added)!); File.WriteAllText(added, "{}");
    // A destination folder prevents the copy after earlier new files have been created.
    File.WriteAllText(Path.Combine(stage, "Base.Report", "z-collision.txt"), "collision");
    Reject(() => ProjectService.Apply(source, stage, baseline));
    Assert(!Directory.Exists(Path.Combine(source, "Base.Report", "definition", "pages", "new"))); Assert(File.Exists(Path.Combine(source, "Base.Report", "keep.json")));
}));
await ExcelImportTests.RunAsync(Test, Assert);
await ReportWizardTests.RunAsync(Test, Assert);
await ReportDataPreparationTests.RunAsync(Test, Assert);
await ExcelDataExportTests.RunAsync(Test, Assert);
await ExcelPromptTests.RunAsync(Test, Assert);
await ExcelPlanStatusTests.RunAsync(Test, Assert);
await ExcelPlanDialogTests.RunAsync(Test, Assert);
await BuildFailureDetailsTests.RunAsync(Test, Assert);
await ExcelReportBuildServiceTests.RunAsync(Test, Assert);
await ClientFilesTests.RunAsync(Test, Assert);
await Test("Plan Excel requiere estado final listo y oculta marcador técnico", () => Sync(() =>
{
    Assert(ExcelReportActions.IsPlanReady("Propuesta\nRESULTADO_PLAN: LISTO"));
    Assert(!ExcelReportActions.IsPlanReady("RESULTADO_PLAN: DATOS_INSUFICIENTES"));
    Assert(!ExcelReportActions.IsPlanReady("RESULTADO_PLAN: LISTO"));
    Assert(!ExcelReportActions.IsPlanReady("Ejemplo RESULTADO_PLAN: LISTO en medio del texto"));
    Assert(ExcelReportActions.VisiblePlan("Propuesta\nRESULTADO_PLAN: LISTO") == "Propuesta");
}));
await Test("Prompt Excel completo conserva texto del usuario y ruta final sin expansión recursiva", () => Sync(() =>
{
    var folder = Path.Combine(root, "ExcelPrompts"); Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "PlanExcelReport.txt"), "{{CLIENT_NAME}}|{{PROJECT_PATH}}|{{DATA_FILE_PATH}}|{{STAGED_DATA_FILE_PATH}}|{{WORKBOOK_SUMMARY}}|{{APPROVED_PLAN}}|{{USER_REQUEST}}");
    var context = new ExcelPromptContext("C:\\Cliente\\Datos_entrada\\Ventas.xlsx", "C:\\Work\\Datos_entrada\\Ventas.xlsx", "Campo {{USER_REQUEST}}", "", "ABC");
    var rendered = new PromptTemplates(folder).Render(ExcelReportActions.Plan, client!, client!.Folder, "Pedido {{CLIENT_NAME}} $(whoami)", "", context);
    Assert(rendered.Contains(context.FinalDataPath)); Assert(rendered.Contains("Campo {{USER_REQUEST}}")); Assert(rendered.EndsWith("Pedido {{CLIENT_NAME}} $(whoami)"));
}));
await Test("Eliminar artefacto copiado requiere autorización exacta; protege Excel y AGENTS", () => Sync(() =>
{
    var source = Path.Combine(root, "AuthorizedDelete"); Directory.CreateDirectory(Path.Combine(source, "Base.Report"));
    File.WriteAllText(Path.Combine(source, "Base.Report", "sample.json"), "{}"); File.WriteAllText(Path.Combine(source, "AGENTS.md"), "instrucciones");
    var stage = Path.Combine(root, "AuthorizedDeleteStage"); SafeFiles.Copy(source, stage); var baseline = SafeFiles.Snapshot(source);
    var relative = Path.Combine("Base.Report", "sample.json"); File.Delete(Path.Combine(stage, relative));
    Assert(ProjectService.Changed(source, stage, includeDeleted: true).Contains(relative)); Reject(() => ProjectService.Apply(source, stage, baseline));
    ProjectService.Apply(source, stage, baseline, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { relative }); Assert(!File.Exists(Path.Combine(source, relative)));
    var second = Path.Combine(root, "ProtectedDeleteStage"); SafeFiles.Copy(source, second); var snapshot = SafeFiles.Snapshot(source); File.Delete(Path.Combine(second, "AGENTS.md"));
    Reject(() => ProjectService.Apply(source, second, snapshot, new HashSet<string> { "AGENTS.md" })); Assert(File.Exists(Path.Combine(source, "AGENTS.md")));
}));
if (args.Contains("--real-codex"))
{
    await Test("Codex real: sesión ChatGPT y respuesta JSON", async () =>
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        var result = await new CodexExecService().ExecuteAsync(EnvironmentChecker.FindExecutable("codex"), root, "Respondé exactamente: INTEGRACION_OK. No uses herramientas ni leas o modifiques archivos.", false, new Progress<string>(), cts.Token);
        Assert(!result.Failed && result.Answer.Contains("INTEGRACION_OK"));
    });
    await Test("Codex real: cancelar una ejecución iniciada", async () =>
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)); bool started = false;
        var progress = new Progress<string>(line => { if (line.StartsWith("stdout:") && line.Contains("thread.started")) { started = true; cts.Cancel(); } });
        try { await new CodexExecService().ExecuteAsync(EnvironmentChecker.FindExecutable("codex"), root, "No uses herramientas. Escribí una explicación extensa de las estaciones del año.", false, progress, cts.Token); throw new Exception("No cancellation"); }
        catch (OperationCanceledException) { Assert(started); }
    });
}
Console.WriteLine($"RESULT: {passed} passed, {failed} failed. Fixtures retained: {root}");
Environment.ExitCode = failed == 0 ? 0 : 1;
