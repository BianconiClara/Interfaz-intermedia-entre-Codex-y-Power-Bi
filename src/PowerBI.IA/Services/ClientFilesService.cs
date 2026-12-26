using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

/// <summary>A physical client file library, independent from Power BI projects.</summary>
public sealed class ClientFilesService
{
    private const string PendingPrefix = ".powerbi-ia-upload-";
    private const string PendingSuffix = ".parcial";
    public string Root { get; }

    public ClientFilesService(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        VerifyPath(Root);
        Directory.CreateDirectory(Root);
        VerifyPath(Root);
    }

    public string CreateClient(string name)
    {
        VerifyRoot();
        var path = ClientPath(name);
        VerifyPath(path);
        if (File.Exists(path)) throw new IOException("Ya existe un archivo con ese nombre. Elegí otro nombre para el cliente.");
        Directory.CreateDirectory(path);
        VerifyPath(path);
        return path;
    }

    public IReadOnlyList<ClientFileFolder> ListClients()
    {
        VerifyRoot();
        var clients = new List<ClientFileFolder>();
        foreach (var folder in Directory.EnumerateDirectories(Root))
        {
            var name = Path.GetFileName(folder);
            try
            {
                if (ProjectService.ValidateName(name) != name) continue;
                VerifyPath(folder);
                clients.Add(new ClientFileFolder(name, folder));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                // Unknown links and folders that cannot be safely read are not navigable entries.
            }
        }
        return clients.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public string GetFolder(string clientName, string relativeFolder = "")
    {
        VerifyRoot();
        var client = ClientPath(clientName);
        VerifyPath(client);
        if (!Directory.Exists(client)) throw new DirectoryNotFoundException("No se encontró la carpeta de este cliente. Creala o elegí otro cliente.");
        if (Path.IsPathRooted(relativeFolder)) throw new IOException("Elegí una subcarpeta dentro del cliente.");
        var full = Path.GetFullPath(Path.Combine(client, relativeFolder));
        if (!full.Equals(client, StringComparison.OrdinalIgnoreCase)) full = SafeFiles.Inside(client, relativeFolder);
        VerifyPath(full);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException("Esta carpeta ya no está disponible. Actualizá la lista de archivos.");
        return full;
    }

    public IReadOnlyList<ClientFileEntry> ListEntries(string clientName, string relativeFolder = "")
    {
        var folder = GetFolder(clientName, relativeFolder);
        var client = GetFolder(clientName);
        var entries = new List<ClientFileEntry>();
        foreach (var path in Directory.EnumerateFileSystemEntries(folder))
        {
            var name = Path.GetFileName(path);
            if (IsPendingName(name)) continue;
            try
            {
                VerifyPath(path);
                var attributes = File.GetAttributes(path);
                var isFolder = (attributes & FileAttributes.Directory) != 0;
                var size = isFolder ? 0 : new FileInfo(path).Length;
                entries.Add(new ClientFileEntry(name, path, Path.GetRelativePath(client, path), isFolder, size, File.GetLastWriteTime(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A concurrently removed file or an unsafe link must never become an openable entry.
            }
        }
        return entries.OrderByDescending(e => e.IsFolder).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<string>> UploadAsync(string clientName, IEnumerable<string> files, string relativeFolder = "", CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        ct.ThrowIfCancellationRequested();
        var folder = GetFolder(clientName, relativeFolder);
        var sources = files.Select(path =>
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path)) throw new IOException("Elegí un archivo para subir.");
            var full = Path.GetFullPath(path);
            var fileName = Path.GetFileName(full);
            if (fileName.Length == 0 || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new IOException("El nombre de uno de los archivos no es válido para guardarlo en la carpeta del cliente.");
            VerifyPath(full);
            if (!File.Exists(full)) throw new IOException("No se encontró uno de los archivos seleccionados. Volvé a elegirlo.");
            return full;
        }).ToArray();
        var completed = new List<string>();
        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            VerifyPath(folder); VerifyPath(source);
            var temporaryName = PendingPrefix + Guid.NewGuid().ToString("N") + PendingSuffix;
            var temporaryPath = SafeFiles.Inside(folder, temporaryName);
            VerifyPath(temporaryPath);
            var temporaryOwned = false;
            try
            {
                await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    temporaryOwned = true;
                    await input.CopyToAsync(output, 81920, ct);
                    await output.FlushAsync(ct);
                }
                ct.ThrowIfCancellationRequested();
                for (int copyNumber = 1; ; copyNumber++)
                {
                    ct.ThrowIfCancellationRequested();
                    VerifyPath(folder);
                    var fileName = CopyName(Path.GetFileName(source), copyNumber);
                    var destination = SafeFiles.Inside(folder, fileName);
                    VerifyPath(destination);
                    if (File.Exists(destination) || Directory.Exists(destination)) continue;
                    try
                    {
                        File.Move(temporaryPath, destination, false);
                        completed.Add(destination);
                        break;
                    }
                    catch (IOException) when (File.Exists(destination) || Directory.Exists(destination))
                    {
                        // Explorer or another upload used this name. Choose another without overwriting it.
                    }
                }
            }
            finally
            {
                // Cleanup only the random, app-owned temporary name in this validated client folder.
                // If its path was replaced with an unsafe link, leave it untouched instead of following it.
                if (temporaryOwned && File.Exists(temporaryPath))
                {
                    VerifyPath(folder); VerifyPath(temporaryPath);
                    var checkedPath = SafeFiles.Inside(folder, temporaryName);
                    if (checkedPath.Equals(temporaryPath, StringComparison.OrdinalIgnoreCase) && IsPendingName(Path.GetFileName(checkedPath))) File.Delete(checkedPath);
                }
            }
        }
        return completed;
    }

    private static string CopyName(string fileName, int copyNumber)
    {
        if (copyNumber == 1) return fileName;
        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var suffix = " (" + copyNumber + ")";
        var maxStem = 255 - extension.Length - suffix.Length;
        if (maxStem <= 0) throw new IOException("El nombre del archivo es demasiado largo. Renombralo y volvé a subirlo.");
        if (stem.Length > maxStem) stem = stem[..maxStem];
        return stem + suffix + extension;
    }

    private string ClientPath(string name) => SafeFiles.Inside(Root, ProjectService.ValidateName(name));
    private void VerifyRoot()
    {
        VerifyPath(Root);
        if (!Directory.Exists(Root)) throw new DirectoryNotFoundException("La carpeta de archivos no está disponible. Revisá su ubicación en Configuración.");
    }
    private static bool IsPendingName(string name) => name.StartsWith(PendingPrefix, StringComparison.Ordinal) && name.EndsWith(PendingSuffix, StringComparison.Ordinal);
    private static void VerifyPath(string path)
    {
        SafeFiles.NoLink(path);
        // File.Exists/Directory.Exists return false for dangling links. Inspect attributes as well,
        // including every ancestor, before allowing a directory creation or a destination write.
        for (var current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0 && !WindowsReparsePoints.IsCloudTag(WindowsReparsePoints.GetTag(current)))
                throw new IOException("Por seguridad no se admiten enlaces simbólicos, uniones ni redirecciones desconocidas: " + current);
        }
    }
}
