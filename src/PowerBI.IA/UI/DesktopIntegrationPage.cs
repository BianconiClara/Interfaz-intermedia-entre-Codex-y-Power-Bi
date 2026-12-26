using System.Diagnostics;
using PowerBI.IA.Models;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private static bool IsPbix(Client client) => Path.GetExtension(client.ProjectPath).Equals(".pbix", StringComparison.OrdinalIgnoreCase);

    private static void ValidateDesktopReportClient(Client client)
    {
        if (!IsPbix(client)) { ProjectService.Validate(client); return; }
        if (!Path.IsPathFullyQualified(client.ProjectPath) || !File.Exists(client.ProjectPath))
            throw new IOException("No encontramos el archivo PBIX. Elegí el informe nuevamente.");
        SafeFiles.NoLink(client.ProjectPath);
    }

    private void DesktopIntegrationPage()
    {
        var page = Page("Conexión con Power BI", "Abrí tu informe, actualizá los datos y comprobá el resultado desde esta aplicación.");
        page.Name = "DesktopIntegrationPage";
        page.Controls.Add(Theme.Text("1  Elegí el informe de tu cliente", 13, true));
        var picker = new ComboBox
        {
            Name = "DesktopClientPicker", Width = 610, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Cliente para comprobar Power BI"
        };
        picker.Items.AddRange(clients.Cast<object>().ToArray());
        var caption = Theme.Text("Agregá un informe existente o crealo desde Excel para continuar.", 10);
        caption.Name = "DesktopReportCaption";
        page.Controls.Add(Theme.Row(picker, Theme.Button("Agregar informe", (_, _) => Guard(NewClient))));
        page.Controls.Add(caption);

        page.Controls.Add(Theme.Text("2  Actualizá y revisá", 13, true));
        page.Controls.Add(Theme.Text("Para los informes creados desde Excel, la app carga, verifica y guarda los datos antes de mostrar el informe."));
        page.Controls.Add(Theme.Text("Guardá primero cualquier cambio pendiente en Power BI. Si una operación no está disponible, verás cuál quedó pendiente y cómo continuar.", 10));
        var verify = Theme.Button("Actualizar y revisar", async (_, _) =>
        {
            if (picker.SelectedItem is Client client) await VerifyDesktopIntegrationAsync(client);
        }, true);
        verify.Name = "VerifyDesktopIntegration";
        var open = Theme.Button("Abrir informe", (_, _) =>
        {
            if (picker.SelectedItem is Client client) Guard(() => OpenClientReport(client));
        });
        open.Name = "OpenDesktopReport";
        page.Controls.Add(Theme.Row(verify, open, Theme.Button("Verificar herramientas", async (_, _) => await CheckSystemAsync(true))));
        var lastResult = new TextBox
        {
            Name = "DesktopIntegrationLastResult", Multiline = true, ReadOnly = true,
            Width = 850, Height = 205, ScrollBars = ScrollBars.Vertical,
            BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
            AccessibleName = "Resultado de la última comprobación"
        };
        page.Controls.Add(Theme.Text("Última comprobación", 12, true));
        page.Controls.Add(lastResult);
        void RefreshSelection()
        {
            var client = picker.SelectedItem as Client;
            verify.Enabled = open.Enabled = client != null;
            if (client == null) { lastResult.Text = "Todavía no elegiste un informe."; return; }
            selected = client; SaveSelectedClient();
            var job = FindExcelJob(client);
            var pending = job != null && !ExcelReportState.FilesBuilt(job);
            caption.Text = Path.GetFileName(client.ProjectPath) + (IsPbix(client) ? " · Archivo Power BI" : " · Proyecto editable de Power BI") + (pending ? " · Creación pendiente" : "");
            verify.Enabled = open.Enabled = !pending;
            var last = history.LastOrDefault(entry => (entry.ReportId == client.Id || entry.ReportId == null && entry.Client == client.Name) && entry.Action == "Conexión y revisión Power BI");
            lastResult.Text = last == null ? "Todavía no se comprobó la conexión, la actualización y la revisión visual de este informe." : $"{last.Date.LocalDateTime:g} · {last.Status}\r\n\r\n{last.Summary.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n")}";
        }
        picker.SelectedIndexChanged += (_, _) => RefreshSelection();
        if (selected != null) picker.SelectedItem = selected;
        if (picker.SelectedIndex < 0 && picker.Items.Count > 0) picker.SelectedIndex = 0;
        RefreshSelection();
        page.SizeChanged += (_, _) => lastResult.Width = Math.Min(850, Math.Max(500, page.ClientSize.Width - 75));
    }

    private async Task VerifyDesktopIntegrationAsync(Client client)
    {
        if (running) return;
        if (FindExcelJob(client) is { } excelJob && ExcelReportState.FilesBuilt(excelJob))
        {
            await PrepareReportDataAsync(client, excelJob, true); return;
        }
        try
        {
            ValidateDesktopReportClient(client);
            if (FindExcelJob(client) is { Status: not "Ready" })
                throw new InvalidOperationException("Primero terminá de crear el informe desde Inicio → Continuar creación.");
        }
        catch (Exception ex) { Error(ex); return; }

        selected = client; SaveSelectedClient();
        running = true;
        var watch = Stopwatch.StartNew();
        var status = "Bloqueado";
        var resultText = "";
        using var progress = new ProgressDialog("Actualizar y revisar · " + client.Name);
        var reporter = new Progress<string>(progress.Report);
        progress.Show(this); Enabled = false;
        try
        {
            var result = await new PowerBiIntegrationService().VerifyAsync(client, settings, reporter, progress.Token);
            status = result.Success ? "Comprobado" : "Con operaciones pendientes";
            resultText = result.Summary + (string.IsNullOrWhiteSpace(result.Details) ? "" : "\n\n" + result.Details);
        }
        catch (OperationCanceledException)
        {
            status = "Cancelado";
            resultText = "Se detuvo la comprobación. Las operaciones que ya finalizaron se conservan. No se completó la verificación de conexión, actualización y revisión visual.";
        }
        catch (Exception ex) { resultText = ex.Message; }
        finally
        {
            watch.Stop(); progress.Close(); Enabled = true; running = false;
        }
        resultText = CodexEvents.Redact(resultText);
        try
        {
            history.Add(new HistoryEntry(DateTimeOffset.Now, client.Name, "Conexión y revisión Power BI", watch.Elapsed.TotalSeconds, status, resultText, null) { ReportId = client.Id });
            store.Save("history", history);
        }
        catch (Exception ex) { Error(ex); }
        DesktopIntegrationPage();
        Dialogs.Result(this, "Power BI · " + status, resultText);
    }
}
