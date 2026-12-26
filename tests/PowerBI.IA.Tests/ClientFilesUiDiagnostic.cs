using System.Reflection;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;
using PowerBI.IA.UI;

internal static class ClientFilesUiDiagnostic
{
    public static async Task RunAsync(string clientName, string outputFolder)
    {
        var production = new LocalStore();
        var reports = production.Read("clients", () => new List<Client>()).Where(c => ClientNames.Normalize(c.Name) == ClientNames.Normalize(clientName)).ToArray();
        var jobs = production.Read("excel-reports", () => new List<ExcelReportJob>()).Where(j => reports.Any(c => c.Id == j.ClientId))
            .Select(j => new ExcelReportJob(j.ClientId, j.ImportedFilePath, "", "", j.SourceSha256, null, j.Status)).ToArray();
        var expected = ClientReportFilesService.List(clientName, reports, jobs);
        if (expected.Count == 0) throw new Exception("No hay archivos registrados para verificar.");
        var output = Path.GetFullPath(outputFolder); Directory.CreateDirectory(output);
        var store = new LocalStore(Path.Combine(output, "state"));
        store.Save("settings", new Settings { SetupComplete = true, ClientsFolder = Path.Combine(output, "Clients"), FilesFolder = Path.Combine(output, "Uploads") });
        // Only the references are read from real reports. Uploads and state stay isolated.
        store.Save("clients", reports.Select(c => c with { ClientFolder = Path.Combine(output, "Client") }).ToArray());
        store.Save("excel-reports", jobs);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm(store);
                typeof(MainForm).GetMethod("FileBrowserPage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [clientName]);
                IEnumerable<Control> Children(Control parent) { foreach (Control child in parent.Controls) { yield return child; foreach (var nested in Children(child)) yield return nested; } }
                var grid = Children(form).OfType<DataGridView>().Single(c => c.Name == "ClientFilesGrid");
                if (grid.Rows.Count != expected.Count) throw new Exception("La pantalla no muestra todos los archivos vinculados.");
                if (grid.Rows.Cast<DataGridViewRow>().Any(r => string.IsNullOrEmpty(r.Cells["FileOrigin"].Value?.ToString()))) throw new Exception("Falta identificar a qué informe pertenece un archivo.");
                Console.WriteLine($"LINKED_FILES_UI_PASSED files={grid.Rows.Count}; excel={expected.Count(e => Path.GetExtension(e.File.Name).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))}; powerbi={expected.Count(e => Path.GetExtension(e.File.Name) is ".pbip" or ".pbix")}");
                completed.TrySetResult();
            }
            catch (Exception ex) { completed.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
