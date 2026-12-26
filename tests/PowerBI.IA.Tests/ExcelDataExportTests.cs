using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PowerBI.IA.Services;

internal static class ExcelDataExportTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_IA_full_excel_tests_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var exporter = new ExcelDataExporter();
        async Task Reject(Func<Task> action)
        {
            try { await action(); } catch (IOException) { return; }
            throw new Exception("Se esperaba un rechazo de lectura completa.");
        }
        await test("Excel completo: todas las filas después de 100 se exportan y perfil confirma cobertura", async () =>
        {
            var source = Path.Combine(root, "Completo.xlsx");
            var rows = new StringBuilder("<row r='1'><c r='A1' t='s'><v>0</v></c><c r='C1' t='s'><v>1</v></c></row>");
            for (var row = 2; row <= 151; row++) rows.Append($"<row r='{row}'><c r='A{row}' t='inlineStr'><is><t>Producto {row - 1}</t></is></c><c r='C{row}'><v>{row - 1}</v></c></row>");
            CreateWorkbook(source, [rows.ToString(), ""]);
            var before = SafeFiles.Hash(source); var result = await exporter.ExportAsync(source, Path.Combine(root, "CompleteOutput"));
            assert(result.DataFiles.Count == 2); assert(before == SafeFiles.Hash(source)); assert(result.SourceSha256 == before);
            using var json = JsonDocument.Parse(File.ReadAllText(result.ProfilePath));
            var profile = json.RootElement; assert(profile.GetProperty("complete").GetBoolean()); assert(profile.GetProperty("sourceSha256").GetString() == before);
            var sheet = profile.GetProperty("sheets")[0]; assert(sheet.GetProperty("physicalRowsRead").GetInt32() == 151); assert(sheet.GetProperty("dataRows").GetInt32() == 150);
            assert(sheet.GetProperty("columns")[2].GetProperty("numericSum").GetDecimal() == 11325m);
            var lines = File.ReadAllLines(result.DataFiles[0]); assert(lines.Length == 151); assert(lines[^1].Contains("Producto 150")); assert(lines[0] == "\"Producto\",\"Columna 2\",\"Importe\"");
            assert(result.PromptSummary.Contains("LECTURA COMPLETA")); assert(result.PromptSummary.Contains("no es la vista previa")); assert(result.PromptSummary.Contains(result.ProfilePath));
        });
        await test("Excel completo: fórmulas guardadas, caché vacío, rich text y CSV se conservan sin ejecutar", async () =>
        {
            var source = Path.Combine(root, "Formulas.xlsx");
            var rows = "<row r='1'><c r='A1' t='inlineStr'><is><t>Campo</t></is></c><c r='B1' t='inlineStr'><is><t>Valor</t></is></c></row>"
                + "<row r='2'><c r='A2' t='inlineStr'><is><r><t>Texto, </t></r><r><t>&quot;con comillas&quot;</t></r></is></c><c r='B2'><f>SUM(7,7)</f><v>14</v></c></row>"
                + "<row r='3'><c r='A3' t='b'><v>1</v></c><c r='B3'><f>1+1</f><v/></c></row>";
            CreateWorkbook(source, [rows]); var result = await exporter.ExportAsync(source, Path.Combine(root, "FormulaOutput"));
            var csv = File.ReadAllText(result.DataFiles.Single()); assert(csv.Contains("\"Texto, \"\"con comillas\"\"\"")); assert(csv.Contains("\"14\"")); assert(csv.Contains("Verdadero")); assert(csv.Contains("[Fórmula sin resultado guardado]")); assert(!csv.Contains("SUM("));
            using var json = JsonDocument.Parse(File.ReadAllText(result.ProfilePath)); var sheet = json.RootElement.GetProperty("sheets")[0];
            assert(sheet.GetProperty("formulaCells").GetInt32() == 2); assert(sheet.GetProperty("formulasWithoutCachedValue").GetInt32() == 1); assert(!json.RootElement.GetProperty("formulasExecuted").GetBoolean());
        });
        await test("Excel completo: sistema de fecha 1904 y estilos se informan sin alterar series originales", async () =>
        {
            var source = Path.Combine(root, "Fecha1904.xlsx");
            CreateWorkbook(source, ["<row r='1'><c r='A1' t='inlineStr'><is><t>Fecha</t></is></c></row><row r='2'><c r='A2' s='1'><v>0</v></c></row>"], date1904: true);
            var result = await exporter.ExportAsync(source, Path.Combine(root, "DateOutput"));
            using var json = JsonDocument.Parse(File.ReadAllText(result.ProfilePath));
            assert(json.RootElement.GetProperty("dateSystem").GetString() == "1904");
            var column = json.RootElement.GetProperty("sheets")[0].GetProperty("columns")[0];
            assert(column.GetProperty("dateStyledValues").GetInt32() == 1); assert(column.GetProperty("minDate").GetString() == "1904-01-01T00:00:00");
            assert(File.ReadAllLines(result.DataFiles[0])[1] == "\"0\"");
        });
        await test("Excel completo: más de 25 hojas se leen sin el recorte de la vista previa", async () =>
        {
            var source = Path.Combine(root, "TreintaHojas.xlsx"); CreateWorkbook(source, Enumerable.Repeat("<row r='1'><c t='inlineStr'><is><t>Encabezado</t></is></c></row><row r='2'><c><v>1</v></c></row>", 30).ToArray());
            var result = await exporter.ExportAsync(source, Path.Combine(root, "ThirtySheets")); assert(result.DataFiles.Count == 30);
            using var json = JsonDocument.Parse(File.ReadAllText(result.ProfilePath)); assert(json.RootElement.GetProperty("sheets").GetArrayLength() == 30); assert(json.RootElement.GetProperty("complete").GetBoolean());
        });
        await test("Excel completo: nombres de hoja no se usan como rutas y encabezados repetidos se normalizan", async () =>
        {
            var source = Path.Combine(root, "Headers.xlsx");
            CreateWorkbook(source, ["<row r='1'><c r='A1' t='inlineStr'><is><t>Dato</t></is></c><c r='B1' t='inlineStr'><is><t>Dato</t></is></c></row><row r='2'><c><v>1</v></c></row>"], firstSheetName: "../No es ruta");
            var result = await exporter.ExportAsync(source, Path.Combine(root, "SafeNames"));
            assert(Path.GetFileName(result.DataFiles[0]) == "sheet-001.csv"); assert(File.ReadAllLines(result.DataFiles[0])[0] == "\"Dato\",\"Dato (2)\"");
            using var json = JsonDocument.Parse(File.ReadAllText(result.ProfilePath)); assert(json.RootElement.GetProperty("sheets")[0].GetProperty("name").GetString() == "../No es ruta");
        });
        await test("Excel completo: no sobrescribe una carpeta de salida existente", async () =>
        {
            var source = Path.Combine(root, "Existing.xlsx"); CreateWorkbook(source, [""]);
            var output = Path.Combine(root, "ExistingOutput"); Directory.CreateDirectory(output); var sentinel = Path.Combine(output, "profile.json"); File.WriteAllText(sentinel, "conservar");
            await Reject(async () => await exporter.ExportAsync(source, output)); assert(File.ReadAllText(sentinel) == "conservar");
        });
        await test("Excel completo: DTD y relaciones externas se rechazan sin perfil completo", async () =>
        {
            var source = Path.Combine(root, "DTD.xlsx"); CreateWorkbook(source, [""], workbookOverride: "<!DOCTYPE workbook [<!ENTITY x SYSTEM 'file:///C:/Windows/win.ini'>]><workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'>&x;</workbook>");
            var output = Path.Combine(root, "DtdOutput"); await Reject(async () => await exporter.ExportAsync(source, output)); assert(!File.Exists(Path.Combine(output, "profile.json")));
            var external = Path.Combine(root, "External.xlsx"); CreateWorkbook(external, [""], relationshipTarget: "https://example.invalid/no-fetch", externalRelationship: true);
            output = Path.Combine(root, "ExternalOutput"); await Reject(async () => await exporter.ExportAsync(external, output)); assert(!File.Exists(Path.Combine(output, "profile.json")));
        });
        await test("Excel completo: escapes de paquete y columnas fuera del límite no declaran cobertura", async () =>
        {
            var escape = Path.Combine(root, "Escape.xlsx"); CreateWorkbook(escape, [""], relationshipTarget: "../../outside.xml");
            var output = Path.Combine(root, "EscapeOutput"); await Reject(async () => await exporter.ExportAsync(escape, output)); assert(!File.Exists(Path.Combine(output, "profile.json")));
            var wide = Path.Combine(root, "Wide.xlsx"); CreateWorkbook(wide, ["<row r='1'><c r='IW1'><v>1</v></c></row>"]);
            output = Path.Combine(root, "WideOutput"); await Reject(async () => await exporter.ExportAsync(wide, output)); assert(!File.Exists(Path.Combine(output, "profile.json")));
        });
        await test("Excel completo: límite de tamaño y cancelación se comprueban antes de crear salidas", async () =>
        {
            var huge = Path.Combine(root, "Huge.xlsx"); using (var file = new FileStream(huge, FileMode.CreateNew, FileAccess.Write)) file.SetLength(ExcelDataExporter.MaxWorkbookBytes + 1);
            var output = Path.Combine(root, "HugeOutput"); await Reject(async () => await exporter.ExportAsync(huge, output)); assert(!Directory.Exists(output));
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { await exporter.ExportAsync(huge, Path.Combine(root, "Canceled"), cancel.Token); throw new Exception("Faltó cancelar"); } catch (OperationCanceledException) { assert(!Directory.Exists(Path.Combine(root, "Canceled"))); }
        });
    }

    private static void CreateWorkbook(string path, string[] rows, bool date1904 = false, string firstSheetName = "Ventas", string? workbookOverride = null, string? relationshipTarget = null, bool externalRelationship = false)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Part(string name, string text) { using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); writer.Write(text); }
        Part("_rels/.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='book' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument' Target='xl/workbook.xml'/></Relationships>");
        var sheets = string.Concat(Enumerable.Range(0, rows.Length).Select(i => $"<sheet name='{System.Security.SecurityElement.Escape(i == 0 ? firstSheetName : "Hoja " + (i + 1))}' sheetId='{i + 1}' r:id='sheet{i + 1}'/>"));
        Part("xl/workbook.xml", workbookOverride ?? $"<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><workbookPr date1904='{(date1904 ? "1" : "0")}'/><sheets>{sheets}</sheets></workbook>");
        var relations = string.Concat(Enumerable.Range(0, rows.Length).Select(i => $"<Relationship Id='sheet{i + 1}' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='{System.Security.SecurityElement.Escape(i == 0 ? relationshipTarget ?? "worksheets/sheet1.xml" : "worksheets/sheet" + (i + 1) + ".xml")}'{(i == 0 && externalRelationship ? " TargetMode='External'" : "")}/>"));
        Part("xl/_rels/workbook.xml.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'>" + relations + "<Relationship Id='shared' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings' Target='sharedStrings.xml'/><Relationship Id='styles' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles' Target='styles.xml'/></Relationships>");
        Part("xl/sharedStrings.xml", "<sst xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><si><t>Producto</t></si><si><t>Importe</t></si></sst>");
        Part("xl/styles.xml", "<styleSheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><cellXfs count='2'><xf numFmtId='0'/><xf numFmtId='14'/></cellXfs></styleSheet>");
        for (var i = 0; i < rows.Length; i++) Part("xl/worksheets/sheet" + (i + 1) + ".xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData>" + rows[i] + "</sheetData></worksheet>");
    }
}
