using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;

internal static class PruneReportDiagnostic
{
    public static void Run(string[] args)
    {
        var store = new LocalStore(); var id = Guid.Parse(args[1]);
        var client = store.Read("clients", () => new List<Client>()).Single(c => c.Id == id);
        var previousBackup = Path.GetFullPath(args[2]);
        var backupRoot = Path.Combine(store.Root, "Backups", id.ToString());
        SafeFiles.Inside(backupRoot, Path.GetRelativePath(backupRoot, previousBackup)); SafeFiles.NoLink(previousBackup);
        if (System.Diagnostics.Process.GetProcessesByName("PBIDesktop").Length > 0) throw new IOException("Cerrá Desktop antes de limpiar los directorios vacíos del reporte.");
        var safety = new ProjectService().Backup(client);
        var removed = SafeFiles.Files(previousBackup).Select(f => Path.GetRelativePath(previousBackup, f)).Where(relative => !File.Exists(SafeFiles.Inside(client.Folder, relative))).ToArray();
        var count = ProjectService.PruneRemovedFileDirectories(client.Folder, removed);
        Console.WriteLine("Directorios vacíos de artefactos retirados: " + count + ". Backup previo: " + safety);
    }
}
