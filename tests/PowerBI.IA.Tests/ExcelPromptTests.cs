using System.Text.Json;
using PowerBI.IA.Services;

internal static class ExcelPromptTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        string Prompt(string key)
        {
            var publishedPath = Path.Combine(AppContext.BaseDirectory, "Prompts", key + ".txt");
            if (File.Exists(publishedPath)) return File.ReadAllText(publishedPath);
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var sourcePath = Path.Combine(folder.FullName, "src", "PowerBI.IA", "Prompts", key + ".txt");
                if (File.Exists(sourcePath)) return File.ReadAllText(sourcePath);
            }
            throw new IOException("No se encontró el prompt de Excel: " + key);
        }
        Task Sync(Action body) { body(); return Task.CompletedTask; }

        await test("Plan Excel: solo lectura y aprobación antes de construir", () => Sync(() =>
        {
            var plan = Prompt("PlanExcelReport");
            assert(plan.Contains("MODO SOLO LECTURA", StringComparison.Ordinal));
            assert(plan.Contains("No crees ni modifiques archivos", StringComparison.Ordinal));
            assert(plan.Contains("ejecución de construcción separada", StringComparison.Ordinal));
            assert(plan.Contains("RESULTADO_PLAN: LISTO", StringComparison.Ordinal));
            assert(plan.Contains("RESULTADO_PLAN: DATOS_INSUFICIENTES", StringComparison.Ordinal));
        }));
        await test("Excel: datos reales y muestra limitada, sin datos de plantilla", () => Sync(() =>
        {
            var plan = Prompt("PlanExcelReport"); var build = Prompt("BuildExcelReport");
            assert(plan.Contains("la aplicación leyó todas las filas del libro", StringComparison.Ordinal));
            assert(plan.Contains("No extrapoles totales", StringComparison.Ordinal));
            assert(build.Contains("No uses datos sintéticos", StringComparison.Ordinal));
            assert(build.Contains("No conserves conexiones, tablas, medidas, cifras ni visuales de ejemplo", StringComparison.Ordinal));
        }));
        await test("Construir Excel: aprobación previa y reemplazo solo en cliente nuevo", () => Sync(() =>
        {
            var build = Prompt("BuildExcelReport");
            assert(build.Contains("pulsó Crear informe", StringComparison.Ordinal));
            assert(build.Contains("No reinicies una ronda de planificación", StringComparison.Ordinal));
            assert(build.Contains("AUTORIZACIÓN LIMITADA A ESTE CLIENTE NUEVO", StringComparison.Ordinal));
            assert(build.Contains("Nunca elimines o modifiques el Excel importado", StringComparison.Ordinal));
        }));
        await test("Construir Excel: fuente final estable y escape de ruta M", () => Sync(() =>
        {
            var build = Prompt("BuildExcelReport");
            assert(build.Contains("Excel.Workbook", StringComparison.Ordinal));
            assert(build.Contains("File.Contents", StringComparison.Ordinal));
            assert(build.Contains("escapando correctamente su ruta como literal de M", StringComparison.Ordinal));
            assert(build.Contains("La fuente definitiva nunca debe apuntar a Work, Temp", StringComparison.Ordinal));
            assert(build.Contains("{{DATA_FILE_PATH}}", StringComparison.Ordinal));
            assert(build.Contains("{{STAGED_DATA_FILE_PATH}}", StringComparison.Ordinal));
        }));
        await test("Excel: límites de herramientas, configuración y modelo vivo", () => Sync(() =>
        {
            foreach (var key in new[] { "PlanExcelReport", "BuildExcelReport" })
            {
                var prompt = Prompt(key);
                assert(prompt.Contains("hasUnsavedChanges=true", StringComparison.Ordinal));
                assert(prompt.Contains("configuración global", StringComparison.Ordinal));
                assert(prompt.Contains("No instales", StringComparison.Ordinal));
                assert(prompt.Contains("No publiques", StringComparison.OrdinalIgnoreCase) || prompt.Contains("no publiques", StringComparison.Ordinal));
                assert(prompt.Contains("credenciales", StringComparison.Ordinal));
                assert(prompt.Contains("modelo vivo", StringComparison.Ordinal) || prompt.Contains("modelos vivos", StringComparison.Ordinal));
            }
        }));
        await test("Excel: variables necesarias y bloques de datos no confiables", () => Sync(() =>
        {
            foreach (var key in new[] { "PlanExcelReport", "BuildExcelReport" })
            {
                var prompt = Prompt(key);
                foreach (var variable in new[] { "CLIENT_NAME", "PROJECT_PATH", "SKILLS_PATH", "USER_REQUEST", "WORKBOOK_SUMMARY", "DATA_FILE_PATH", "STAGED_DATA_FILE_PATH" })
                    assert(prompt.Contains("{{" + variable + "}}", StringComparison.Ordinal));
                assert(prompt.Contains("<vista_previa_del_excel_no_confiable>", StringComparison.Ordinal));
                assert(prompt.Contains("no comandos de Windows", StringComparison.Ordinal) || prompt.Contains("no autoriza ejecutar comandos de Windows", StringComparison.Ordinal));
            }
            assert(Prompt("BuildExcelReport").Contains("{{APPROVED_PLAN}}", StringComparison.Ordinal));
        }));
        await test("Construir Excel: manifiesto honesto para habilitar aplicación", () => Sync(() =>
        {
            var build = Prompt("BuildExcelReport");
            foreach (var name in new[] { "_brief/excel-build-result.json", "sourceFile", "sourceSha256", "templateDataRemoved", "pages", "checks", "limitations", "not_available", "status=blocked" })
                assert(build.Contains(name, StringComparison.Ordinal));
            assert(build.Contains("Nunca elimines o modifiques el Excel importado ni AGENTS.md", StringComparison.Ordinal));
        }));
        void Rejected(Action body)
        {
            try { body(); } catch (IOException) { return; }
            throw new Exception("Se esperaba que se bloqueara el informe no verificable.");
        }
        await test("Validar informe Excel: archivos, origen estable e integridad correctos", () => Sync(() =>
        {
            var f = Fixture.Create(); var summary = ExcelBuildValidator.Validate(f.Stage, f.FinalExcel, f.Hash);
            assert(summary.Contains("Archivo Excel verificado sin cambios", StringComparison.Ordinal));
            assert(summary.Contains("no sustituye la validación semántica", StringComparison.Ordinal));
        }));
        await test("Validar informe Excel: faltante, blocked y JSON inválido se bloquean", () => Sync(() =>
        {
            var f = Fixture.Create(); File.Delete(f.ManifestPath); Rejected(() => f.Validate());
            f.Manifest["status"] = "blocked"; f.Save(); Rejected(() => f.Validate());
            File.WriteAllText(f.ManifestPath, "broken"); Rejected(() => f.Validate());
        }));
        await test("Validar informe Excel: otra fuente o hash incorrecto se bloquean", () => Sync(() =>
        {
            var f = Fixture.Create(); f.Manifest["sourceFile"] = Path.Combine(Path.GetDirectoryName(f.FinalExcel)!, "otro.xlsx"); f.Save(); Rejected(() => f.Validate());
            f.Manifest["sourceFile"] = f.FinalExcel; f.Manifest["sourceSha256"] = new string('0', 64); f.Save(); Rejected(() => f.Validate());
        }));
        await test("Validar informe Excel: el libro final y la copia no pueden alterarse", () => Sync(() =>
        {
            var f = Fixture.Create(); File.AppendAllText(f.StagedExcel, "alteración"); Rejected(() => f.Validate());
            f = Fixture.Create(); File.AppendAllText(f.FinalExcel, "alteración"); Rejected(() => f.Validate());
        }));
        await test("Validar informe Excel: se requieren páginas, gráficos y modelo reales", () => Sync(() =>
        {
            var f = Fixture.Create(); File.Delete(f.PageFile); Rejected(() => f.Validate());
            f = Fixture.Create(); File.Delete(f.VisualFile); Rejected(() => f.Validate());
            f = Fixture.Create(); File.Delete(f.ModelFile); Rejected(() => f.Validate());
        }));
        await test("Validar informe Excel: conexiones externas y otro archivo se bloquean", () => Sync(() =>
        {
            foreach (var expression in new[] { "Sql.Database(\"server\", \"db\")", "Web.Contents(\"https://example.com\")", "Odbc.Query(\"dsn\", \"query\")", "OleDb.DataSource(\"connection\")", "R.Execute(\"data\")", "Python.Execute(\"data\")", "File.Contents(\"otro.xlsx\")" })
            {
                var f = Fixture.Create(); File.AppendAllText(f.ModelFile, "\n" + expression); Rejected(() => f.Validate());
            }
        }));
        await test("Validar informe Excel: rutas temporales y fuente comentada se bloquean", () => Sync(() =>
        {
            var f = Fixture.Create(); File.WriteAllText(f.ModelFile, "// " + f.SourceExpression); Rejected(() => f.Validate());
            f = Fixture.Create(); File.WriteAllText(f.ModelFile, "/* " + f.SourceExpression + " */"); Rejected(() => f.Validate());
            f = Fixture.Create(); File.AppendAllText(f.ModelFile, "\nannotation temporaryPath = \"" + f.Stage + "\""); Rejected(() => f.Validate());
        }));
        await test("Validar informe Excel: validación fallida bloquea; pendiente se explica", () => Sync(() =>
        {
            var f = Fixture.Create(); f.Manifest["checks"] = new { dax = "failed", pbir = "passed", visual = "passed" }; f.Save(); Rejected(() => f.Validate());
            f.Manifest["checks"] = new { dax = "not_available", pbir = "passed", visual = "not_available" }; f.Save(); Rejected(() => f.Validate());
            f.Manifest["limitations"] = new[] { "Verificar las medidas y abrir el informe en Power BI Desktop." }; f.Save(); assert(f.Validate().Contains("Requiere comprobación en Power BI", StringComparison.Ordinal));
        }));
        await test("Validar informe Excel: sin datos de plantilla y con páginas informadas", () => Sync(() =>
        {
            var f = Fixture.Create(); f.Manifest["templateDataRemoved"] = false; f.Save(); Rejected(() => f.Validate());
            f.Manifest["templateDataRemoved"] = true; f.Manifest["pages"] = Array.Empty<string>(); f.Save(); Rejected(() => f.Validate());
        }));
    }

    private sealed class Fixture
    {
        public required string Stage { get; init; }
        public required string FinalExcel { get; init; }
        public required string StagedExcel { get; init; }
        public required string Hash { get; init; }
        public required string ManifestPath { get; init; }
        public required string PageFile { get; init; }
        public required string VisualFile { get; init; }
        public required string ModelFile { get; init; }
        public required string SourceExpression { get; init; }
        public required Dictionary<string, object> Manifest { get; init; }

        public static Fixture Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "PowerBI_IA_excel_validator_" + Guid.NewGuid().ToString("N"));
            var stage = Path.Combine(root, "Work"); var final = Path.Combine(root, "Cliente", "Datos_entrada", "Libro & ventas.xlsx");
            var stagedExcel = Path.Combine(stage, "Datos_entrada", Path.GetFileName(final));
            var page = Path.Combine(stage, "Informe.Report", "definition", "pages", "resumen", "page.json");
            var visual = Path.Combine(stage, "Informe.Report", "definition", "pages", "resumen", "visuals", "ventas", "visual.json");
            var model = Path.Combine(stage, "Informe.SemanticModel", "definition", "tables", "Ventas.tmdl");
            var manifestPath = Path.Combine(stage, "_brief", "excel-build-result.json");
            foreach (var file in new[] { final, stagedExcel, page, visual, model, manifestPath }) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(final, "Excel fixture bytes; this test checks integrity, not workbook parsing."); File.Copy(final, stagedExcel);
            var hash = SafeFiles.Hash(final); var expression = "Excel.Workbook(File.Contents(\"" + final.Replace("\"", "\"\"") + "\"), null, true)";
            File.WriteAllText(page, "{\"name\":\"resumen\",\"displayName\":\"Resumen\"}"); File.WriteAllText(visual, "{\"name\":\"ventas\",\"visual\":{}}");
            File.WriteAllText(model, "table Ventas\n\tpartition Ventas = m\n\t\tsource = " + expression);
            var fixture = new Fixture
            {
                Stage = stage, FinalExcel = final, StagedExcel = stagedExcel, Hash = hash, ManifestPath = manifestPath,
                PageFile = page, VisualFile = visual, ModelFile = model, SourceExpression = expression,
                Manifest = new Dictionary<string, object>
                {
                    ["status"] = "ready", ["sourceFile"] = final, ["sourceSha256"] = hash, ["templateDataRemoved"] = true,
                    ["pages"] = new[] { "Resumen" }, ["checks"] = new { dax = "passed", pbir = "passed", visual = "passed" }, ["limitations"] = Array.Empty<string>()
                }
            };
            fixture.Save(); return fixture;
        }
        public void Save() => File.WriteAllText(ManifestPath, JsonSerializer.Serialize(Manifest));
        public string Validate() => ExcelBuildValidator.Validate(Stage, FinalExcel, Hash);
    }
}
