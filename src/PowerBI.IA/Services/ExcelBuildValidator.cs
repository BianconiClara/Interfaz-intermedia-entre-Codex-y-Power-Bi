using System.Text.Json;
using System.Text.RegularExpressions;

namespace PowerBI.IA.Services;

/// <summary>
/// Structural and source-integrity checks for a newly generated report. This is
/// not a substitute for Power BI's semantic, DAX, PBIR or visual validation.
/// </summary>
public static class ExcelBuildValidator
{
    public static string Validate(string stageFolder, string finalDataPath, string expectedHash)
    {
        try { return ValidateCore(stageFolder, finalDataPath, expectedHash); }
        catch (IOException) { throw; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        { throw new IOException("No se pudo verificar el informe creado. Los cambios no se aplicaron: " + ex.Message, ex); }
    }

    private static string ValidateCore(string stageFolder, string finalDataPath, string expectedHash)
    {
        SafeFiles.NoLink(stageFolder);
        if (!Directory.Exists(stageFolder)) throw new IOException("No se encontró la copia del informe que debía verificarse.");
        if (!Path.IsPathFullyQualified(finalDataPath) || !Regex.IsMatch(expectedHash, @"\A[0-9A-Fa-f]{64}\z"))
            throw new IOException("Falta la referencia verificable del Excel importado.");
        var final = Path.GetFullPath(finalDataPath);
        var stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stageFolder));
        if (final.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La fuente de datos apunta a una copia temporal; debe usar el Excel definitivo del cliente.");
        SafeFiles.NoLink(final);
        if (!File.Exists(final) || !SafeFiles.Hash(final).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("El Excel importado cambió durante la tarea. Revisá el archivo antes de continuar.");

        var stagedExcel = SafeFiles.Inside(stage, Path.Combine("Datos_entrada", Path.GetFileName(final)));
        SafeFiles.NoLink(stagedExcel);
        if (!File.Exists(stagedExcel) || !SafeFiles.Hash(stagedExcel).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La tarea modificó o retiró la copia del Excel. No se aplicaron los cambios.");

        var manifest = SafeFiles.Inside(stage, Path.Combine("_brief", "excel-build-result.json"));
        SafeFiles.NoLink(manifest);
        if (!File.Exists(manifest)) throw new IOException("Codex no confirmó que hubiera construido el informe. Falta el resultado verificable de la tarea.");
        if (new FileInfo(manifest).Length > 1_000_000) throw new IOException("El resultado de la tarea excede el tamaño esperado.");
        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new IOException("El resultado de la tarea no tiene el formato esperado.");
        if (RequiredString(root, "status") != "ready") throw new IOException("El informe no quedó listo para aplicar. Revisá el resultado y los datos que faltan.");
        var manifestSource = RequiredString(root, "sourceFile");
        if (!Path.IsPathFullyQualified(manifestSource) || !Path.GetFullPath(manifestSource).Equals(final, StringComparison.OrdinalIgnoreCase)
            || !RequiredString(root, "sourceSha256").Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("El informe no confirma la conexión al mismo Excel que importaste.");
        if (!root.TryGetProperty("templateDataRemoved", out var removed) || removed.ValueKind != JsonValueKind.True)
            throw new IOException("No se confirmó la retirada de los datos de ejemplo de la plantilla.");
        if (!root.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array || pages.GetArrayLength() == 0 || pages.GetArrayLength() > 100)
            throw new IOException("No se informaron páginas creadas para el cliente.");
        var pageNames = pages.EnumerateArray().Select(p => p.ValueKind == JsonValueKind.String ? p.GetString() : null).ToArray();
        if (pageNames.Any(string.IsNullOrWhiteSpace)) throw new IOException("El resultado contiene nombres de página inválidos.");

        if (!root.TryGetProperty("checks", out var checks) || checks.ValueKind != JsonValueKind.Object)
            throw new IOException("Faltan los resultados de las comprobaciones del informe.");
        var checkLabels = new Dictionary<string, string> { ["dax"] = "Medidas", ["pbir"] = "Estructura del reporte", ["visual"] = "Revisión visual" };
        var checkLines = new List<string>();
        foreach (var (key, label) in checkLabels)
        {
            var value = RequiredString(checks, key);
            if (value is not ("passed" or "not_available" or "failed")) throw new IOException("El resultado de validación no es reconocido: " + key);
            if (value == "failed") throw new IOException("Una comprobación del informe falló: " + label + ". No se aplicaron los cambios.");
            checkLines.Add(label + ": " + (value == "passed" ? "Codex informó una comprobación satisfactoria." : "Requiere comprobación en Power BI; la herramienta no estuvo disponible."));
        }
        if (!root.TryGetProperty("limitations", out var limitations) || limitations.ValueKind != JsonValueKind.Array
            || limitations.EnumerateArray().Any(p => p.ValueKind != JsonValueKind.String))
            throw new IOException("Falta la lista de limitaciones y comprobaciones pendientes.");
        var limitationTexts = limitations.EnumerateArray().Select(p => p.GetString()!).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        if (checkLines.Any(p => p.Contains("no estuvo disponible", StringComparison.Ordinal)) && limitationTexts.Length == 0)
            throw new IOException("Codex debe explicar las validaciones que no estuvieron disponibles antes de aplicar el informe.");

        var files = SafeFiles.Files(stage).ToArray();
        bool IsUnderArtifact(string path, string suffix) => Path.GetRelativePath(stage, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        var models = files.Where(p => IsUnderArtifact(p, ".SemanticModel") && Path.GetExtension(p).Equals(".tmdl", StringComparison.OrdinalIgnoreCase)).ToArray();
        var pageFiles = files.Where(p => IsUnderArtifact(p, ".Report") && Path.GetFileName(p).Equals("page.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        var visualFiles = files.Where(p => IsUnderArtifact(p, ".Report") && Path.GetFileName(p).Equals("visual.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (models.Length == 0 || pageFiles.Length == 0 || visualFiles.Length == 0)
            throw new IOException("La tarea no generó los archivos de modelo, páginas y gráficos necesarios para el informe.");
        foreach (var file in pageFiles.Concat(visualFiles))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new IOException("Un archivo de página o gráfico tiene formato inválido.");
        }

        var finalLiteral = "\"" + final.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        var filePattern = @"File\s*\.\s*Contents\s*\(\s*" + Regex.Escape(finalLiteral) + @"\s*\)";
        var workbookPattern = @"Excel\s*\.\s*Workbook\s*\(\s*" + filePattern + @"\s*,\s*null\s*,\s*true\s*\)";
        var sourceText = string.Join("\n", models.Select(File.ReadAllText));
        var code = WithoutMComments(sourceText);
        var externalPattern = @"\b(?:Sql\s*\.\s*Database|Web\s*\.\s*Contents|Odbc\s*\.|OleDb\s*\.|Python\s*\.\s*Execute|R\s*\.\s*Execute|OData\s*\.\s*Feed|AnalysisServices\s*\.\s*Database|SharePoint\s*\.|Folder\s*\.\s*(?:Files|Contents)|Expression\s*\.\s*Evaluate)";
        if (Regex.IsMatch(code, externalPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new IOException("El modelo contiene una conexión externa no autorizada para este informe de Excel.");
        if (code.Contains(stage, StringComparison.OrdinalIgnoreCase)) throw new IOException("El modelo contiene una ruta de trabajo temporal. Debe usar el Excel definitivo.");
        if (!Regex.IsMatch(code, workbookPattern, RegexOptions.CultureInvariant))
            throw new IOException("No se encontró la conexión directa de Excel.Workbook al Excel definitivo del cliente.");
        var fileCalls = Regex.Matches(code, @"\bFile\s*\.\s*Contents\s*\(", RegexOptions.CultureInvariant).Count;
        var approvedCalls = Regex.Matches(code, filePattern, RegexOptions.CultureInvariant).Count;
        if (fileCalls != approvedCalls) throw new IOException("El modelo contiene otra ruta de archivo o una fuente indirecta que no fue autorizada.");

        return "Archivo Excel verificado sin cambios.\nPáginas informadas: " + string.Join(", ", pageNames) + "\n"
            + string.Join("\n", checkLines) + (limitationTexts.Length > 0 ? "\nPendiente: " + string.Join(" · ", limitationTexts) : "")
            + "\nLa aplicación comprobó archivos y referencias; esto no sustituye la validación semántica ni la revisión en Power BI Desktop.";
    }

    private static string RequiredString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new IOException("Falta un dato necesario en el resultado del informe: " + property);
        return value.GetString()!;
    }

    // Remove M comments but preserve string literals, including doubled quotes.
    // This prevents a commented-out source expression from satisfying the check.
    private static string WithoutMComments(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        bool quoted = false, line = false; int blockDepth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i]; var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (line) { if (c is '\r' or '\n') { line = false; result.Append(c); } continue; }
            if (blockDepth > 0)
            {
                if (c == '/' && next == '*') { blockDepth++; i++; }
                else if (c == '*' && next == '/') { blockDepth--; i++; result.Append(' '); }
                else if (c is '\r' or '\n') result.Append(c);
                continue;
            }
            if (quoted)
            {
                result.Append(c);
                if (c == '"') { if (next == '"') { result.Append(next); i++; } else quoted = false; }
                continue;
            }
            if (c == '/' && next == '/') { line = true; i++; continue; }
            if (c == '/' && next == '*') { blockDepth = 1; i++; result.Append(' '); continue; }
            result.Append(c); if (c == '"') quoted = true;
        }
        return result.ToString();
    }
}
