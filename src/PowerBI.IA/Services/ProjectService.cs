using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public static class SafeFiles
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "skills-for-fabric", ".git", ".pbi", ".powerbi-ia", "Backups", "bin", "obj", ".codex", ".vs" };
    public static string Inside(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("Ruta fuera de la carpeta permitida.");
        return full;
    }
    public static void NoLink(string path)
    {
        for (var item = Path.GetFullPath(path); !string.IsNullOrEmpty(item); item = Path.GetDirectoryName(item))
            if ((File.Exists(item) || Directory.Exists(item)) && (File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
            {
                if (WindowsReparsePoints.IsCloudTag(WindowsReparsePoints.GetTag(item))) continue;
                throw new IOException("Por seguridad no se admiten enlaces simbólicos, uniones ni redirecciones desconocidas: " + item);
            }
    }
    public static IEnumerable<string> Files(string root)
    {
        NoLink(root);
        foreach (var file in Directory.EnumerateFiles(root))
        {
            NoLink(file);
            if (Path.GetFileName(file).Equals("auth.json", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".env", StringComparison.OrdinalIgnoreCase)) continue;
            yield return file;
        }
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (Excluded.Contains(Path.GetFileName(dir))) continue;
            foreach (var file in Files(dir)) yield return file;
        }
    }
    public static void Copy(string source, string target, CancellationToken ct = default)
    {
        NoLink(source); NoLink(target);
        var s = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var t = Path.GetFullPath(target);
        if (t.Equals(s, StringComparison.OrdinalIgnoreCase) || t.StartsWith(s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("La copia debe estar fuera del origen.");
        Directory.CreateDirectory(target);
        foreach (var file in Files(source))
        {
            ct.ThrowIfCancellationRequested();
            var dest = Inside(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!); File.Copy(file, dest, false);
        }
    }
    public static string Hash(string file) { using var stream = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(stream)); }
    public static Dictionary<string, string> Snapshot(string root) => Files(root).ToDictionary(p => Path.GetRelativePath(root, p), Hash, StringComparer.OrdinalIgnoreCase);
}

public sealed class ProjectService
{
    private static void RequireDedicatedFolder(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var broadFolders = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles };
        if (full.Equals(Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full)!), StringComparison.OrdinalIgnoreCase)
            || broadFolders.Select(Environment.GetFolderPath).Where(p => !string.IsNullOrEmpty(p)).Any(p => full.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)), StringComparison.OrdinalIgnoreCase)))
            throw new IOException("El proyecto debe estar en una carpeta propia que contenga el .pbip y sus carpetas .Report y .SemanticModel. No uses el Escritorio ni Documentos completos como carpeta del proyecto.");
    }
    public static string ValidateName(string name)
    {
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name is "." or ".." || Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase))
            throw new ArgumentException("Usá un nombre de 1 a 80 caracteres, sin símbolos de ruta ni nombres reservados de Windows.");
        return name;
    }
    public static string Detect(string folder)
    {
        RequireDedicatedFolder(folder);
        SafeFiles.NoLink(folder);
        var files = Directory.GetFiles(folder, "*.pbip", SearchOption.TopDirectoryOnly);
        return files.Length == 1 ? files[0] : throw new IOException(files.Length == 0 ? "No se encontró un archivo PBIP en la carpeta. La plantilla debe contener el archivo .pbip y sus carpetas .Report y .SemanticModel. No selecciones solamente la carpeta .Report." : "Hay varios PBIP. Elegí el archivo que querés usar.");
    }
    public static void Validate(Client client)
    {
        RequireDedicatedFolder(client.Folder);
        SafeFiles.NoLink(client.ProjectPath);
        if (!File.Exists(client.ProjectPath) || !Path.GetExtension(client.ProjectPath).Equals(".pbip", StringComparison.OrdinalIgnoreCase)) throw new IOException("El proyecto PBIP no existe.");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(client.ProjectPath));
        if (json.RootElement.TryGetProperty("artifacts", out var artifacts))
            foreach (var artifact in artifacts.EnumerateArray())
                if (artifact.TryGetProperty("report", out var report) && report.TryGetProperty("path", out var path))
                {
                    var full = SafeFiles.Inside(client.Folder, path.GetString()!); SafeFiles.NoLink(full);
                    if (!Directory.Exists(full)) throw new IOException("Falta la carpeta del reporte referenciada por el PBIP.");
                }
        foreach (var file in SafeFiles.Files(client.Folder).Where(p => Path.GetFileName(p).Equals("definition.pbir", StringComparison.OrdinalIgnoreCase)))
        {
            using var definition = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            if (definition.RootElement.TryGetProperty("datasetReference", out var dataset) && dataset.TryGetProperty("byPath", out var byPath))
                SafeFiles.Inside(client.Folder, Path.GetRelativePath(client.Folder, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, byPath.GetProperty("path").GetString()!))));
        }
    }
    public Client FromTemplate(string name, Settings settings)
    {
        name = ValidateName(name); Detect(settings.TemplateFolder);
        var target = SafeFiles.Inside(settings.ClientsFolder, name);
        if (Directory.Exists(target)) throw new IOException("Ya existe una carpeta con ese nombre.");
        SafeFiles.Copy(settings.TemplateFolder, target);
        foreach (var platform in SafeFiles.Files(target).Where(p => Path.GetFileName(p) == ".platform"))
        {
            var metadata = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(platform))
                ?? throw new IOException("La identidad de la plantilla no tiene un formato válido.");
            if (metadata["config"] is System.Text.Json.Nodes.JsonObject config && config.ContainsKey("logicalId"))
            {
                config["logicalId"] = Guid.NewGuid().ToString();
                File.WriteAllText(platform, metadata.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
        }
        Directory.CreateDirectory(Path.Combine(target, "Datos_entrada"));
        var agents = Path.Combine(target, "AGENTS.md");
        var rules = "\n# Power BI + IA\nTrabajá solamente en este proyecto. Usá las skills compartidas skills-for-fabric, powerbi-report authoring y semantic-model-authoring si están disponibles. Nunca instales herramientas ni cambies configuración global. No elimines archivos, tablas, columnas ni relaciones. No cambies fuentes o credenciales sin autorización explícita. La aplicación crea backups antes de las tareas de escritura. Validá DAX y PBIR. Revisá visualmente las páginas cuando las herramientas estén disponibles. No uses MCP para modificar el modelo vivo; trabajá solamente sobre los archivos de la copia. Si hay hasUnsavedChanges=true, detenete y pedí guardar primero. Informá validaciones no disponibles; no inventes datos.\n";
        File.AppendAllText(agents, rules);
        var client = new Client(Guid.NewGuid(), name, Detect(target)); Validate(client); return client;
    }
    public string Backup(Client client, string? baseFolder = null, CancellationToken ct = default)
    {
        Validate(client);
        var root = baseFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA", "Backups", client.Id.ToString());
        var target = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + Guid.NewGuid().ToString("N")[..8]);
        SafeFiles.Copy(client.Folder, target, ct);
        return target;
    }
    public static string[] Changed(string source, string stage, bool includeDeleted = false)
    {
        var changed = SafeFiles.Files(stage).Select(p => Path.GetRelativePath(stage, p))
            .Where(r => !File.Exists(SafeFiles.Inside(source, r)) || SafeFiles.Hash(SafeFiles.Inside(source, r)) != SafeFiles.Hash(SafeFiles.Inside(stage, r)));
        return (includeDeleted ? changed.Concat(SafeFiles.Files(source).Select(p => Path.GetRelativePath(source, p)).Where(r => !File.Exists(SafeFiles.Inside(stage, r)))) : changed).ToArray();
    }
    public static void Apply(string source, string stage, IReadOnlyDictionary<string, string> baseline, IReadOnlySet<string>? authorizedDeletions = null)
    {
        var now = SafeFiles.Snapshot(source);
        if (baseline.Count != now.Count || baseline.Any(x => !now.TryGetValue(x.Key, out var hash) || hash != x.Value)) throw new IOException("El proyecto cambió mientras trabajaba Codex. No se aplicaron cambios. Guardá Power BI y repetí la tarea.");
        var deleted = baseline.Keys.Where(r => !File.Exists(SafeFiles.Inside(stage, r))).ToArray();
        if (deleted.Any(r => authorizedDeletions == null || !authorizedDeletions.Contains(r) || !IsTemplateArtifact(r))) throw new IOException("La tarea eliminó archivos que no están autorizados. Los cambios no se aplican automáticamente.");
        var changes = Changed(source, stage, includeDeleted: true);
        var rollback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA", "Transactions", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rollback);
        foreach (var relative in changes.Where(baseline.ContainsKey))
        {
            var copy = SafeFiles.Inside(rollback, relative); Directory.CreateDirectory(Path.GetDirectoryName(copy)!); File.Copy(SafeFiles.Inside(source, relative), copy);
        }
        var started = new List<string>();
        try
        {
            foreach (var relative in changes)
            {
                var dest = SafeFiles.Inside(source, relative); SafeFiles.NoLink(dest);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!); started.Add(relative);
                var proposed = SafeFiles.Inside(stage, relative);
                if (File.Exists(proposed)) File.Copy(proposed, dest, true); else File.Delete(dest);
            }
            PruneRemovedFileDirectories(source, deleted);
        }
        catch (Exception failure)
        {
            try
            {
                foreach (var relative in started.AsEnumerable().Reverse())
                {
                    var dest = SafeFiles.Inside(source, relative); SafeFiles.NoLink(dest);
                    if (baseline.ContainsKey(relative)) { Directory.CreateDirectory(Path.GetDirectoryName(dest)!); File.Copy(SafeFiles.Inside(rollback, relative), dest, true); }
                    else if (File.Exists(dest)) File.Delete(dest); // Undo only newly created files from this failed transaction.
                }
                PruneRemovedFileDirectories(source, started.Where(relative => !baseline.ContainsKey(relative)));
            }
            catch (Exception undo) { throw new IOException("Falló la aplicación y la recuperación automática. Restaurá el backup previo. Copia de recuperación: " + rollback, new AggregateException(failure, undo)); }
            throw new IOException("Falló la aplicación de archivos. Se recuperaron los originales. Copia de recuperación: " + rollback, failure);
        }
    }
    private static bool IsTemplateArtifact(string relative)
    {
        var rootFolder = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return rootFolder.EndsWith(".Report", StringComparison.OrdinalIgnoreCase) || rootFolder.EndsWith(".SemanticModel", StringComparison.OrdinalIgnoreCase);
    }
    public static int PruneRemovedFileDirectories(string projectRoot, IEnumerable<string> removedRelativeFiles)
    {
        SafeFiles.NoLink(projectRoot);
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in removedRelativeFiles.Where(IsTemplateArtifact))
        {
            var artifact = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            var artifactRoot = SafeFiles.Inside(projectRoot, artifact);
            var directory = Path.GetDirectoryName(SafeFiles.Inside(projectRoot, relative));
            while (directory != null && !directory.Equals(artifactRoot, StringComparison.OrdinalIgnoreCase))
            {
                SafeFiles.Inside(artifactRoot, Path.GetRelativePath(artifactRoot, directory));
                candidates.Add(directory); directory = Path.GetDirectoryName(directory);
            }
        }
        int count = 0;
        foreach (var directory in candidates.OrderByDescending(p => p.Length))
        {
            SafeFiles.NoLink(directory);
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) { Directory.Delete(directory, false); count++; }
        }
        return count;
    }
}
