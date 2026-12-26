using PowerBI.IA.Persistence;
using PowerBI.IA.UI;

namespace PowerBI.IA;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "Power BI + IA", MessageBoxButtons.OK, MessageBoxIcon.Error);
        try
        {
            if (args.Length == 2 && args[0] == "--smoke")
            {
                var folder = Path.GetFullPath(args[1]); Directory.CreateDirectory(folder);
                var store = new LocalStore(Path.Combine(folder, "state")); store.Save("settings", new Models.Settings { SetupComplete = true, FilesFolder = Path.Combine(folder, "Archivos"), ClientsFolder = Path.Combine(folder, "Clientes") });
                var smokeClient = new Services.ClientFilesService(Path.Combine(folder, "Archivos")).CreateClient("Cliente de prueba");
                File.WriteAllText(Path.Combine(smokeClient, "Notas.txt"), "Archivo para comprobar la interfaz; no son datos de producción.");
                var externalFile = Path.Combine(smokeClient, "Agregado desde Explorador.txt"); if (File.Exists(externalFile)) File.Delete(externalFile);
                using var form = new MainForm(store);
                using var timer = new System.Windows.Forms.Timer { Interval = 2000 };
                bool waitingForFileRefresh = false;
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    void Capture(string name) { using var bitmap = new Bitmap(form.Width, form.Height); form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size)); bitmap.Save(Path.Combine(folder, name + ".png")); }
                    IEnumerable<Control> Descendants(Control root) { foreach (Control child in root.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; } }
                    if (waitingForFileRefresh)
                    {
                        var grid = Descendants(form).OfType<DataGridView>().First(g => g.Name == "ClientFilesGrid");
                        var updated = grid.Rows.Cast<DataGridViewRow>().Any(row => row.Cells[0].Value?.ToString()?.Contains("Agregado desde Explorador.txt", StringComparison.Ordinal) == true);
                        Capture("Archivos actualizado");
                        File.WriteAllText(Path.Combine(folder, "smoke.txt"), updated ? "MainForm opened; all six pages captured; external file creation automatically appeared in the file grid." : "FAIL: External file did not appear automatically in the file grid.");
                        if (!updated) Environment.ExitCode = 1;
                        form.Close(); return;
                    }
                    Capture("inicio");
                    void NavigateSmoke(string method, params object?[] arguments) => typeof(MainForm).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(form, arguments);
                    foreach (var page in new[] { "ExcelReportPage", "FileBrowserPage", "Clients", "History", "Configuration" })
                    {
                        if (page == "FileBrowserPage" || page == "History") NavigateSmoke(page, "Cliente de prueba"); else NavigateSmoke(page);
                        form.PerformLayout(); Capture(page);
                    }
                    NavigateSmoke("FileBrowserPage", "Cliente de prueba");
                    File.WriteAllText(externalFile, "Simula agregar un archivo desde el Explorador; la aplicación debe detectarlo.");
                    waitingForFileRefresh = true; timer.Interval = 1200; timer.Start();
                };
                timer.Start(); Application.Run(form);
            }
            else Application.Run(new MainForm(new LocalStore()));
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "No se pudo iniciar Power BI + IA", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
