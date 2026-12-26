using System.IO.Compression;
using System.Text;
using PowerBI.IA.Models;
using PowerBI.IA.Services;

internal static class ExcelImportTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_IA_excel_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var service = new ExcelImportService();
        var workbook = Path.Combine(root, "Ventas.xlsx"); CreateWorkbook(workbook);
        async Task Reject(Func<Task> action, string? message = null)
        {
            try { await action(); }
            catch (IOException ex) { if (message != null) assert(ex.Message.Contains(message, StringComparison.OrdinalIgnoreCase)); return; }
            throw new Exception("Expected a friendly Excel rejection.");
        }
        await test("Excel: hojas, shared strings, texto inline y celdas dispersas", async () =>
        {
            var before = SafeFiles.Hash(workbook); var result = await service.InspectAsync(workbook);
            assert(result.Sheets.Count == 2);
            var sheet = result.Sheets[0]; assert(sheet.Name == "Ventas"); assert(sheet.RowsInspected == 3);
            assert(sheet.Columns.SequenceEqual(new[] { "Producto", "Columna 2", "Importe" }));
            assert(sheet.SampleRows[0].SequenceEqual(new[] { "Tornillo M", "14", "100.25" }));
            assert(sheet.SampleRows[1][2] == "Verdadero");
            assert(result.Sheets[1].Columns.Count == 0); assert(before == SafeFiles.Hash(workbook));
        });
        await test("Excel: fórmulas guardadas y sin caché se distinguen sin ejecutarlas", async () =>
        {
            var result = await service.InspectAsync(workbook);
            assert(result.Sheets[0].SampleRows[0][1] == "14");
            assert(result.Sheets[0].SampleRows[1][0] == "[Fórmula sin resultado guardado]");
            assert(result.Warnings.Any(w => w.Contains("no tienen resultado", StringComparison.OrdinalIgnoreCase)));
            var summary = result.ToPromptSummary();
            assert(summary.Contains("muestra, no el conjunto completo")); assert(summary.Contains("no se ejecutan", StringComparison.OrdinalIgnoreCase));
            assert(!summary.Contains("SUM(")); assert(summary.Contains("Producto"));
        });
        await test("Excel: importación crea cliente y copia, sin modificar origen ni plantilla", async () =>
        {
            var template = Path.Combine(root, "Template"); Directory.CreateDirectory(template);
            File.WriteAllText(Path.Combine(template, "Base.pbip"), "{\"artifacts\":[{\"report\":{\"path\":\"Base.Report\"}}]}");
            Directory.CreateDirectory(Path.Combine(template, "Base.Report")); File.WriteAllText(Path.Combine(template, "Base.Report", "definition.pbir"), "{}");
            Directory.CreateDirectory(Path.Combine(template, "Base.SemanticModel")); File.WriteAllText(Path.Combine(template, "Base.SemanticModel", "model.tmdl"), "model Model");
            var settings = new Settings { TemplateFolder = template, ClientsFolder = Path.Combine(root, "Clientes") };
            var beforeTemplate = SafeFiles.Snapshot(template); var beforeExcel = SafeFiles.Hash(workbook);
            var created = await service.CreateClientAsync("ACME", workbook, settings);
            assert(File.Exists(created.Client.ProjectPath)); assert(created.Client.Folder == Path.Combine(settings.ClientsFolder, "ACME"));
            assert(File.Exists(created.ImportedFilePath)); assert(created.ImportedFilePath == Path.Combine(created.Client.Folder, "Datos_entrada", "Ventas.xlsx"));
            assert(SafeFiles.Hash(created.ImportedFilePath) == beforeExcel); assert(SafeFiles.Hash(workbook) == beforeExcel);
            assert(beforeTemplate.OrderBy(x => x.Key).SequenceEqual(SafeFiles.Snapshot(template).OrderBy(x => x.Key)));
            assert(created.Preview.SourcePath == created.ImportedFilePath); assert(created.Preview.Sheets.Count == 2);
            assert(File.Exists(Path.Combine(created.Client.Folder, "AGENTS.md")));
            assert(!Directory.EnumerateDirectories(settings.ClientsFolder).Any(p => Path.GetFileName(p).StartsWith(".preparando-", StringComparison.Ordinal)));
            await Reject(async () => await service.CreateClientAsync("ACME", workbook, settings), "Ya existe");
        });
        await test("Excel: extensión antigua y libro dañado muestran error claro", async () =>
        {
            var old = Path.Combine(root, "Antiguo.xls"); File.WriteAllText(old, "not-an-excel");
            await Reject(async () => await service.InspectAsync(old), ".xlsx");
            var broken = Path.Combine(root, "Dañado.xlsx"); File.WriteAllText(broken, "not-an-excel");
            await Reject(async () => await service.InspectAsync(broken), "No pudimos leer");
        });
        await test("Excel: XML con DTD se rechaza", async () =>
        {
            var dtd = Path.Combine(root, "DTD.xlsx");
            CreateWorkbook(dtd, workbookXml: "<!DOCTYPE workbook [<!ENTITY sneaky SYSTEM 'file:///C:/Windows/win.ini'>]><workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'>&sneaky;</workbook>");
            await Reject(async () => await service.InspectAsync(dtd), "No pudimos leer");
        });
        await test("Excel: vínculos externos de hojas no se leen", async () =>
        {
            var external = Path.Combine(root, "Externo.xlsx");
            CreateWorkbook(external, relationshipsXml: "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='https://example.invalid/private.xml' TargetMode='External'/><Relationship Id='rId2' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='worksheets/sheet2.xml'/></Relationships>", secondSheetXml: "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row><c t='inlineStr'><is><t>Dato local</t></is></c></row></sheetData></worksheet>");
            var preview = await service.InspectAsync(external); assert(preview.Sheets.Count == 1); assert(preview.Warnings.Any(w => w.Contains("hoja externa", StringComparison.OrdinalIgnoreCase)));
        });
        await test("Excel: referencias internas que escapan del paquete se rechazan", async () =>
        {
            var escape = Path.Combine(root, "Escape.xlsx");
            CreateWorkbook(escape, relationshipsXml: "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='../../private.xml'/></Relationships>");
            await Reject(async () => await service.InspectAsync(escape), "No pudimos leer");
        });
        await test("Excel: muestra limitada sin afirmar totales ni inspección completa", async () =>
        {
            var limited = Path.Combine(root, "MuchasFilas.xlsx");
            var rows = new StringBuilder("<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1' t='inlineStr'><is><t>Importe</t></is></c></row>");
            for (int i = 2; i <= 150; i++) rows.Append("<row r='").Append(i).Append("'><c r='A").Append(i).Append("'><v>").Append(i).Append("</v></c></row>");
            rows.Append("</sheetData></worksheet>"); CreateWorkbook(limited, firstSheetXml: rows.ToString());
            var preview = await service.InspectAsync(limited); assert(preview.Sheets[0].RowsInspected == 100); assert(preview.Sheets[0].SampleRows.Count == 5);
            assert(preview.Warnings.Any(w => w.Contains("100 filas"))); assert(preview.ToPromptSummary().Contains("no representa todos") || preview.ToPromptSummary().Contains("no el conjunto completo"));
        });
        await test("Excel: límite de tamaño antes de abrir el ZIP", async () =>
        {
            var huge = Path.Combine(root, "Grande.xlsx");
            using (var file = new FileStream(huge, FileMode.CreateNew, FileAccess.Write)) file.SetLength(ExcelImportService.MaxWorkbookBytes + 1);
            await Reject(async () => await service.InspectAsync(huge), "100 MB");
        });
        await test("Excel: resumen acotado para no saturar las instrucciones de IA", async () =>
        {
            var largeSummary = Path.Combine(root, "TextoLargo.xlsx");
            var xml = new StringBuilder("<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData>");
            for (var row = 1; row <= 6; row++)
            {
                xml.Append("<row>");
                for (var column = 0; column < 25; column++) xml.Append("<c t='inlineStr'><is><t>").Append(new string((char)('A' + column), 500)).Append("</t></is></c>");
                xml.Append("</row>");
            }
            xml.Append("</sheetData></worksheet>"); CreateWorkbook(largeSummary, firstSheetXml: xml.ToString());
            var preview = await service.InspectAsync(largeSummary); var summary = preview.ToPromptSummary();
            assert(summary.Length < 24500); assert(summary.Contains("Resumen recortado")); assert(summary.Contains("dato no confiable"));
        });
        await test("Excel: cancelación antes de crear archivos del cliente", async () =>
        {
            using var cts = new CancellationTokenSource(); cts.Cancel();
            try { await service.InspectAsync(workbook, cts.Token); throw new Exception("No cancellation"); }
            catch (OperationCanceledException) { }
            var clients = Path.Combine(root, "NoCrear");
            try { await service.CreateClientAsync("Cancelado", workbook, new Settings { ClientsFolder = clients }, cts.Token); throw new Exception("No cancellation"); }
            catch (OperationCanceledException) { assert(!Directory.Exists(clients)); }
        });
    }

    public static void CreateWorkbook(string path, string? workbookXml = null, string? firstSheetXml = null, string? relationshipsXml = null, string? secondSheetXml = null)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Part(string name, string xml) { var entry = zip.CreateEntry(name); using var stream = new StreamWriter(entry.Open(), new UTF8Encoding(false)); stream.Write(xml); }
        Part("[Content_Types].xml", "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='xml' ContentType='application/xml'/></Types>");
        Part("_rels/.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='workbook' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument' Target='xl/workbook.xml'/></Relationships>");
        Part("xl/workbook.xml", workbookXml ?? "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='Ventas' sheetId='1' r:id='rId1'/><sheet name='Vacía' sheetId='2' r:id='rId2'/></sheets></workbook>");
        Part("xl/_rels/workbook.xml.rels", relationshipsXml ?? "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='worksheets/sheet1.xml'/><Relationship Id='rId2' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='worksheets/sheet2.xml'/><Relationship Id='strings' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings' Target='sharedStrings.xml'/></Relationships>");
        Part("xl/sharedStrings.xml", "<sst xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><si><t>Producto</t></si><si><t>Importe</t></si></sst>");
        Part("xl/worksheets/sheet1.xml", firstSheetXml ?? "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1' t='s'><v>0</v></c><c r='C1' t='s'><v>1</v></c></row><row r='2'><c r='A2' t='inlineStr'><is><r><t>Tornillo </t></r><r><t>M</t></r></is></c><c r='B2'><f>SUM(7,7)</f><v>14</v></c><c r='C2'><v>100.25</v></c></row><row r='3'><c r='A3'><f>SUM(A2:A2)</f></c><c r='C3' t='b'><v>1</v></c></row></sheetData></worksheet>");
        Part("xl/worksheets/sheet2.xml", secondSheetXml ?? "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData/></worksheet>");
    }
}
