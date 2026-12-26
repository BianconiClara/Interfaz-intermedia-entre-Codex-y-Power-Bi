using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

/// <summary>Reads a bounded XLSX preview without Office, executing formulas or extracting ZIP entries.</summary>
public sealed class ExcelImportService
{
    private static readonly SemaphoreSlim CreationGate = new(1, 1);

    public async Task<ExcelProject> CreateReportAsync(string name, string workbook, Settings settings,
        IReadOnlyList<Client> registered, string reportTitle, CancellationToken ct = default)
    {
        name = ProjectService.ValidateName(name);
        await InspectAsync(workbook, ct);
        await CreationGate.WaitAsync(ct);
        try
        {
            var existing = registered.FirstOrDefault(c => ClientNames.Normalize(c.Name) == ClientNames.Normalize(name));
            var folderNames = Directory.Exists(settings.ClientsFolder)
                ? Directory.EnumerateDirectories(settings.ClientsFolder).Select(Path.GetFileName).OfType<string>().Where(n => !n.StartsWith('.')).ToArray() : [];
            name = existing?.Name ?? ClientNames.Match(name, folderNames) ?? name;
            var libraryNames = Directory.Exists(settings.FilesFolder)
                ? Directory.EnumerateDirectories(settings.FilesFolder).Select(Path.GetFileName).OfType<string>().Where(n => !n.StartsWith('.')).ToArray() : [];
            var libraryMatch = ClientNames.Match(name, libraryNames);
            if (existing == null && ClientNames.Match(name, folderNames) == null && libraryMatch != null) name = libraryMatch;
            var home = existing?.HomeFolder ?? (ClientNames.Match(name, folderNames) == null && libraryMatch != null
                ? SafeFiles.Inside(settings.FilesFolder, libraryMatch) : SafeFiles.Inside(settings.ClientsFolder, name));
            SafeFiles.NoLink(home);
            var reportRoot = SafeFiles.Inside(home, Path.Combine(".powerbi-ia", "Informes"));
            SafeFiles.NoLink(reportRoot);
            var unique = "Informe " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + " " + Guid.NewGuid().ToString("N")[..8];
            var prepared = await CreateClientAsync(unique, workbook, new Settings { ClientsFolder = reportRoot, TemplateFolder = settings.TemplateFolder }, ct);
            return prepared with { Client = prepared.Client with { Name = name, ClientFolder = home, ReportTitle = reportTitle } };
        }
        finally { CreationGate.Release(); }
    }

    public const long MaxWorkbookBytes = 100 * 1024 * 1024;
    public const int MaxPreviewRows = 100;
    public const int MaxPreviewColumns = 100;
    private const int MaxSheets = 25;
    private const int MaxSharedStrings = 20000;
    private const int MaxCellCharacters = 500;
    private const long MaxPackageUncompressedBytes = 512 * 1024 * 1024;
    private const long MaxMetadataBytes = 4 * 1024 * 1024;
    private static readonly HashSet<string> SpreadsheetNamespaces = new(StringComparer.Ordinal)
    {
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main",
        "http://purl.oclc.org/ooxml/spreadsheetml/main"
    };

    public Task<WorkbookPreview> InspectAsync(string path, CancellationToken ct = default) => Task.Run(() => Inspect(path, ct), ct);

    public async Task<ExcelProject> CreateClientAsync(string name, string workbook, Settings settings, CancellationToken ct = default)
    {
        name = ProjectService.ValidateName(name);
        var finalFolder = SafeFiles.Inside(settings.ClientsFolder, name);
        SafeFiles.NoLink(finalFolder);
        if (Directory.Exists(finalFolder)) throw new IOException("Ya existe un informe con ese nombre. Elegí otro nombre para crear un informe nuevo.");
        await InspectAsync(workbook, ct); // Validate before creating project files.
        ct.ThrowIfCancellationRequested();
        var preparingRoot = SafeFiles.Inside(settings.ClientsFolder, ".preparando-" + Guid.NewGuid().ToString("N"));
        var preparationSettings = new Settings { ClientsFolder = preparingRoot, TemplateFolder = settings.TemplateFolder };
        var pending = await Task.Run(() => new ProjectService().FromTemplate(name, preparationSettings), ct);
        var dataFolder = SafeFiles.Inside(pending.Folder, "Datos_entrada");
        Directory.CreateDirectory(dataFolder);
        var copiedPath = SafeFiles.Inside(dataFolder, Path.GetFileName(workbook));
        SafeFiles.NoLink(workbook); SafeFiles.NoLink(copiedPath);
        await using (var input = new FileStream(workbook, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
        await using (var output = new FileStream(copiedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            await input.CopyToAsync(output, ct);
        var preview = await InspectAsync(copiedPath, ct);
        ct.ThrowIfCancellationRequested();
        SafeFiles.NoLink(finalFolder); SafeFiles.NoLink(pending.Folder);
        Directory.Move(pending.Folder, finalFolder); // Same volume; does not overwrite an existing project.
        Directory.Delete(preparingRoot, false); // Only our now-empty preparation container.
        var client = pending with { ProjectPath = Path.Combine(finalFolder, Path.GetFileName(pending.ProjectPath)) };
        var importedPath = Path.Combine(finalFolder, "Datos_entrada", Path.GetFileName(workbook));
        return new ExcelProject(client, importedPath, preview with { SourcePath = importedPath });
    }

    public Task<WorkbookPreview> InspectSelectionAsync(IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        if (paths.Count != 1) throw new ArchivoInvalidoException("Elegí un solo Excel por informe. Arrastrá únicamente el archivo .xlsx que querés usar.");
        return InspectAsync(paths[0], ct);
    }

    private static WorkbookPreview Inspect(string path, CancellationToken ct)
    {
        try { return InspectCore(path, ct); }
        catch (OperationCanceledException) { throw; }
        catch (ArchivoInvalidoException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            var reason = ex is IOException io && ((io.HResult & 0xffff) is 32 or 33)
                ? "está abierto y bloqueado. Cerrá el archivo en Excel y volvé a elegirlo."
                : ex is UnauthorizedAccessException ? "no se puede abrir. Revisá los permisos o elegí una copia local."
                : "no se pudo leer. Guardá una copia nueva como .xlsx y volvé a elegirla.";
            throw new ArchivoInvalidoException(Path.GetFileName(path) + " " + reason, ex);
        }
    }

    private static WorkbookPreview InspectCore(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArchivoInvalidoException(Path.GetFileName(path) + " no es un Excel .xlsx. Elegí un archivo .xlsx; si es .xls, guardá una copia como Libro de Excel (.xlsx).");
        SafeFiles.NoLink(path);
        if (!File.Exists(path)) throw new ArchivoInvalidoException("No se encontró el Excel seleccionado. Volvé a elegir el archivo.");
        var info = new FileInfo(path);
        if (info.Length > MaxWorkbookBytes) throw new ArchivoInvalidoException("El Excel supera 100 MB. Prepará un libro más pequeño para crear el informe.");
        if (info.Length == 0) throw new ArchivoInvalidoException(Path.GetFileName(path) + " está vacío. Guardá un libro con datos y volvé a elegirlo.");
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> signature = stackalloc byte[8];
            var signatureLength = file.Read(signature); file.Position = 0;
            if (signatureLength == 8 && signature.SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }))
                throw new ArchivoInvalidoException(Path.GetFileName(path) + " está protegido con contraseña o usa el formato antiguo de Excel. Abrilo en Excel y guardá una copia .xlsx sin contraseña.");
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, false);
            if (archive.Entries.Count > 10000) throw new InvalidDataException("El libro contiene demasiados componentes.");
            long uncompressed = 0;
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                uncompressed = checked(uncompressed + entry.Length);
                if (uncompressed > MaxPackageUncompressedBytes) throw new InvalidDataException("El contenido descomprimido supera el límite seguro de 512 MB.");
                if (!entries.TryAdd(entry.FullName, entry)) throw new InvalidDataException("El libro tiene componentes duplicados.");
                if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                {
                    // Parse the complete XML, including rows beyond the bounded preview, without executing anything.
                    using var reader = OpenXml(entry, MaxPackageUncompressedBytes);
                    while (reader.Read()) ct.ThrowIfCancellationRequested();
                }
            }
            ZipArchiveEntry Required(string part) => entries.TryGetValue(part, out var entry) ? entry : throw new InvalidDataException("Falta un componente necesario del libro.");
            var workbookPath = "xl/workbook.xml";
            if (entries.TryGetValue("_rels/.rels", out var rootRelations))
            {
                var documentRelation = LoadSmallXml(rootRelations).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Relationship" && ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true);
                if (documentRelation != null)
                {
                    if (IsExternal(documentRelation)) throw new InvalidDataException("La definición principal del libro no puede ser externa.");
                    workbookPath = ResolvePart("", (string?)documentRelation.Attribute("Target") ?? "");
                }
            }
            var workbook = LoadSmallXml(Required(workbookPath));
            if (workbook.Root?.Name.LocalName != "workbook" || !SpreadsheetNamespaces.Contains(workbook.Root.Name.NamespaceName))
                throw new InvalidDataException("El archivo no contiene un libro Excel reconocido.");
            var slash = workbookPath.LastIndexOf('/');
            var directory = slash >= 0 ? workbookPath[..(slash + 1)] : "";
            var relationshipsPath = directory + "_rels/" + workbookPath[(slash + 1)..] + ".rels";
            var relationships = LoadSmallXml(Required(relationshipsPath)).Root?.Elements().Where(e => e.Name.LocalName == "Relationship").ToArray() ?? [];
            var relationById = relationships.ToDictionary(e => (string?)e.Attribute("Id") ?? throw new InvalidDataException("Relación de Excel incompleta."), StringComparer.Ordinal);
            var stringsRelation = relationships.FirstOrDefault(e => ((string?)e.Attribute("Type"))?.EndsWith("/sharedStrings", StringComparison.Ordinal) == true);
            var strings = new List<string>();
            if (stringsRelation != null)
            {
                if (IsExternal(stringsRelation)) throw new InvalidDataException("Los textos del libro no pueden provenir de un vínculo externo.");
                strings = ReadSharedStrings(Required(ResolvePart(workbookPath, (string?)stringsRelation.Attribute("Target") ?? "")), warnings, ct);
            }
            else if (entries.TryGetValue(directory + "sharedStrings.xml", out var implicitStrings))
                strings = ReadSharedStrings(implicitStrings, warnings, ct);
            if (entries.Keys.Any(p => p.Contains("externalLinks/", StringComparison.OrdinalIgnoreCase))) warnings.Add("El libro tiene vínculos externos. No se consultan; los valores guardados pueden estar desactualizados.");
            var sheets = new List<SheetPreview>();
            var sheetElements = workbook.Root.Descendants().Where(e => e.Name.LocalName == "sheet").ToArray();
            if (sheetElements.Length > MaxSheets) warnings.Add("La vista previa incluye solamente las primeras 25 hojas.");
            foreach (var sheet in sheetElements.Take(MaxSheets))
            {
                ct.ThrowIfCancellationRequested();
                var name = Clip((string?)sheet.Attribute("name") ?? "Hoja", warnings);
                var id = sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value ?? "";
                if (!relationById.TryGetValue(id, out var relation)) throw new InvalidDataException("No se encontró una hoja referenciada por el libro.");
                if (IsExternal(relation)) { warnings.Add("Se omitió una hoja externa: " + name); continue; }
                if (!(((string?)relation.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) ?? false)) { warnings.Add("Se omitió una hoja que no es una tabla de celdas: " + name); continue; }
                if ((string?)sheet.Attribute("state") is "hidden" or "veryHidden") warnings.Add("La muestra incluye la hoja oculta: " + name);
                sheets.Add(ReadSheet(name, Required(ResolvePart(workbookPath, (string?)relation.Attribute("Target") ?? "")), strings, warnings, ct));
            }
            if (sheets.Count == 0) throw new InvalidDataException("El libro no contiene hojas de datos que podamos leer.");
            // Check the entire referenced worksheets, not just the first 100 preview rows / 25 sheets.
            bool hasData = sheets.Any(s => s.Columns.Count > 0);
            if (!hasData)
                foreach (var relation in relationships.Where(r => !IsExternal(r) && (((string?)r.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) ?? false)))
                {
                    using var reader = OpenXml(Required(ResolvePart(workbookPath, (string?)relation.Attribute("Target") ?? "")), MaxPackageUncompressedBytes);
                    while (reader.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "c") continue;
                        using var subtree = reader.ReadSubtree(); var cell = XElement.Load(subtree);
                        if (!string.IsNullOrWhiteSpace(CellValue(cell, strings, warnings))) { hasData = true; break; }
                    }
                    if (hasData) break;
                }
            if (!hasData) throw new ArchivoInvalidoException(Path.GetFileName(path) + " no contiene datos. Completá el libro y guardalo antes de elegirlo.");
            return new WorkbookPreview(Path.GetFullPath(path), Path.GetFileName(path), sheets, warnings.ToArray());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or OverflowException or ArgumentException)
        {
            throw new ArchivoInvalidoException("No pudimos leer " + Path.GetFileName(path) + ". No es un Excel válido, está dañado o supera los límites de lectura segura. Guardá una copia nueva como .xlsx y volvé a intentarlo.", ex);
        }
    }

    private static bool IsExternal(XElement relationship) => string.Equals((string?)relationship.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

    private static string ResolvePart(string sourcePart, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Contains('\\') || target.IndexOfAny([':', '?', '#', '\0']) >= 0) throw new InvalidDataException("Referencia de Excel no permitida.");
        target = Uri.UnescapeDataString(target);
        if (target.Contains('\\') || target.IndexOfAny([':', '?', '#', '\0']) >= 0) throw new InvalidDataException("Referencia de Excel no permitida.");
        var parts = new List<string>();
        if (!target.StartsWith('/'))
        {
            var slash = sourcePart.LastIndexOf('/');
            if (slash >= 0) parts.AddRange(sourcePart[..slash].Split('/'));
        }
        foreach (var part in target.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (parts.Count == 0) throw new InvalidDataException("Referencia fuera del libro."); parts.RemoveAt(parts.Count - 1); }
            else parts.Add(part);
        }
        return string.Join('/', parts);
    }

    private static XmlReader OpenXml(ZipArchiveEntry entry, long maxCharacters)
    {
        return XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true, IgnoreComments = true, IgnoreProcessingInstructions = true, MaxCharactersInDocument = maxCharacters });
    }
    private static XDocument LoadSmallXml(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxMetadataBytes) throw new InvalidDataException("La estructura del libro es demasiado grande.");
        using var reader = OpenXml(entry, MaxMetadataBytes); return XDocument.Load(reader, LoadOptions.None);
    }
    private static List<string> ReadSharedStrings(ZipArchiveEntry entry, HashSet<string> warnings, CancellationToken ct)
    {
        var strings = new List<string>();
        using var reader = OpenXml(entry, 8 * 1024 * 1024);
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") continue;
            if (strings.Count == MaxSharedStrings) { warnings.Add("La vista previa de textos se limitó a 20.000 cadenas compartidas."); break; }
            using var subtree = reader.ReadSubtree(); var item = XElement.Load(subtree);
            strings.Add(Clip(string.Concat(item.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)), warnings));
        }
        return strings;
    }
    private static SheetPreview ReadSheet(string name, ZipArchiveEntry entry, IReadOnlyList<string> strings, HashSet<string> warnings, CancellationToken ct)
    {
        var columns = new List<string>(); var samples = new List<string[]>(); int rows = 0;
        using var reader = OpenXml(entry, 8 * 1024 * 1024);
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row") continue;
            if (rows >= MaxPreviewRows) { warnings.Add("Se inspeccionaron como máximo 100 filas por hoja; la vista previa no representa todos los registros."); break; }
            using var subtree = reader.ReadSubtree(); var row = XElement.Load(subtree);
            var values = new Dictionary<int, string>(); int nextColumn = 0;
            foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                ct.ThrowIfCancellationRequested();
                var reference = (string?)cell.Attribute("r"); var column = reference != null ? ColumnIndex(reference) : nextColumn; nextColumn = column + 1;
                if (column >= MaxPreviewColumns) { warnings.Add("La vista previa incluye como máximo las primeras 100 columnas de cada hoja."); continue; }
                if (column < 0) throw new InvalidDataException("Referencia de celda inválida.");
                values[column] = CellValue(cell, strings, warnings);
            }
            rows++;
            if (values.Count == 0 || values.Values.All(string.IsNullOrWhiteSpace)) continue;
            var width = Math.Min(MaxPreviewColumns, values.Keys.Max() + 1);
            var cells = Enumerable.Range(0, width).Select(i => values.GetValueOrDefault(i, "")).ToArray();
            if (columns.Count == 0)
            {
                columns.AddRange(cells.Select((c, i) => string.IsNullOrWhiteSpace(c) ? "Columna " + (i + 1) : c));
                continue;
            }
            while (columns.Count < width) columns.Add("Columna " + (columns.Count + 1));
            if (samples.Count < 5) samples.Add(cells);
        }
        if (columns.Count == 0) warnings.Add("La hoja " + name + " no tiene datos dentro de la muestra inspeccionada.");
        return new SheetPreview(name, columns, samples, rows);
    }
    private static int ColumnIndex(string reference)
    {
        int index = 0, count = 0;
        foreach (var character in reference)
        {
            if (character is >= 'A' and <= 'Z') { index = checked(index * 26 + character - 'A' + 1); count++; }
            else if (char.IsDigit(character)) break;
            else throw new InvalidDataException("Referencia de celda inválida.");
        }
        return count == 0 ? -1 : index - 1;
    }
    private static string CellValue(XElement cell, IReadOnlyList<string> strings, HashSet<string> warnings)
    {
        var type = (string?)cell.Attribute("t");
        var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
        bool formula = cell.Elements().Any(e => e.Name.LocalName == "f");
        if (formula)
        {
            warnings.Add("Hay fórmulas: se muestran sus resultados guardados, que pueden estar desactualizados. No se ejecutan fórmulas.");
            if (value == null) { warnings.Add("Algunas fórmulas no tienen resultado guardado. Abrí el Excel, recalculá y guardá antes de crear el informe."); return "[Fórmula sin resultado guardado]"; }
        }
        if (type == "inlineStr") return Clip(string.Concat(cell.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)), warnings);
        if (type == "s")
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0) throw new InvalidDataException("Índice de texto compartido inválido.");
            if (index >= strings.Count) { warnings.Add("Algunos textos compartidos quedaron fuera del límite de vista previa."); return "[Texto fuera de la muestra]"; }
            return strings[index];
        }
        if (type == "b") return value == "1" ? "Verdadero" : value == "0" ? "Falso" : value ?? "";
        if (type == "e") warnings.Add("Hay celdas con errores de Excel; deben revisarse antes de modelar.");
        if (cell.Attribute("s") != null && type is null or "n") warnings.Add("Los números se muestran en su valor guardado, sin formato. Las fechas de Excel pueden aparecer como números de serie.");
        return Clip(value ?? "", warnings);
    }
    private static string Clip(string value, HashSet<string> warnings)
    {
        if (value.Length <= MaxCellCharacters) return value;
        warnings.Add("Los textos de más de 500 caracteres se recortan solamente en la vista previa.");
        return value[..MaxCellCharacters] + "…";
    }
}
