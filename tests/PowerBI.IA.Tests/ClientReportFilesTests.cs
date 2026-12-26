using PowerBI.IA.Models;
using PowerBI.IA.Services;

internal static class ClientReportFilesTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_linked_files_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        (Client Client, ExcelReportJob Job) Report(string folder, string name, string extension = ".pbip")
        {
            var directory = Path.Combine(root, folder); Directory.CreateDirectory(directory);
            var project = Path.Combine(directory, "Informe" + extension); File.WriteAllText(project, "{}");
            var excel = Path.Combine(directory, "Datos.xlsx"); File.WriteAllText(excel, "datos de prueba");
            var client = new Client(Guid.NewGuid(), name, project) { ReportTitle = "Ventas · Sobrio" };
            return (client, new(client.Id, excel, "", "Ventas", SafeFiles.Hash(excel), null, "FilesReady"));
        }
        var one = Report("one", "Restaurante Clara"); var two = Report("two", "Restaurante Clara", ".pbix"); var other = Report("other", "Otro cliente");
        var clients = new[] { one.Client, two.Client, other.Client }; var jobs = new[] { one.Job, two.Job, other.Job };
        await test("Archivos vinculados: reúne Excel y Power BI solo del cliente elegido", () =>
        {
            var entries = ClientReportFilesService.List("  RESTAURANTE clara ", clients, jobs);
            assert(entries.Count == 4 && entries.Count(e => Path.GetExtension(e.File.Name) == ".xlsx") == 2);
            assert(entries.Any(e => e.File.FullPath == one.Client.ProjectPath) && entries.Any(e => e.File.FullPath == two.Client.ProjectPath));
            assert(entries.All(e => e.ReportId != other.Client.Id));
            return Task.CompletedTask;
        });
        await test("Archivos vinculados: conserva nombres repetidos de informes distintos y sus ubicaciones", () =>
        {
            var before = SafeFiles.Snapshot(root);
            var entries = ClientReportFilesService.List("Restaurante Clara", clients, jobs);
            assert(entries.Where(e => e.File.Name == "Datos.xlsx").Select(e => e.File.FullPath).Distinct().Count() == 2);
            assert(entries.Select(e => e.Origin).Distinct().Count() == 2);
            assert(before.OrderBy(p => p.Key).SequenceEqual(SafeFiles.Snapshot(root).OrderBy(p => p.Key)));
            return Task.CompletedTask;
        });
        await test("Archivos vinculados: un Excel compartido no se duplica por ruta", () =>
        {
            var shared = jobs.Select(j => j.ClientId == two.Client.Id ? j with { ImportedFilePath = one.Job.ImportedFilePath } : j).ToArray();
            var entries = ClientReportFilesService.List("Restaurante Clara", clients, shared);
            assert(entries.Count == 3 && entries.Count(e => e.File.FullPath == one.Job.ImportedFilePath) == 1);
            return Task.CompletedTask;
        });
        await test("Archivos vinculados: actualizar refleja archivos retirados y no muestra ejecutables", () =>
        {
            File.Delete(two.Job.ImportedFilePath);
            var executable = Path.Combine(root, "program.exe"); File.WriteAllText(executable, "no ejecutar");
            var unsafeClient = new Client(Guid.NewGuid(), "Restaurante Clara", executable);
            var entries = ClientReportFilesService.List("Restaurante Clara", clients.Append(unsafeClient), jobs);
            assert(entries.Count == 3 && entries.All(e => e.File.FullPath != executable && e.File.FullPath != two.Job.ImportedFilePath));
            return Task.CompletedTask;
        });
    }
}
