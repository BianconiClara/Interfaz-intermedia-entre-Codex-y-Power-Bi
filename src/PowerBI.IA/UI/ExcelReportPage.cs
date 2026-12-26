using PowerBI.IA.Models;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private string excelDraftName = "", excelDraftFile = "", excelDraftInstructions = "";
    private WorkbookPreview? excelDraftPreview;

    private ExcelReportJob? FindExcelJob(Client client) => excelReports.FirstOrDefault(j => j.ClientId == client.Id);
    private void SaveExcelJob(ExcelReportJob job)
    {
        excelReports.RemoveAll(j => j.ClientId == job.ClientId); excelReports.Add(job); store.Save("excel-reports", excelReports);
    }
    private async void OpenClientReport(Client client)
    {
        if (running) return;
        var job = FindExcelJob(client);
        if (job == null) { Guard(() => EnvironmentChecker.OpenPowerBi(client, settings)); return; }
        if (!ExcelReportState.FilesBuilt(job)) { Error(new IOException("Todavía falta crear este informe. En Mis clientes, pulsá Continuar creación.")); return; }
        try { await PrepareReportDataAsync(client, job, true); }
        catch (Exception) { Error(new IOException("No se pudo completar la apertura. El informe se conserva; volvé a intentarlo desde Mis clientes.")); }
    }

    private async Task PrepareReportDataAsync(Client client, ExcelReportJob job, bool openAfter)
    {
        if (running) return;
        selected = client; SaveSelectedClient();
        running = true;
        using var progress = new ProgressDialog("Preparando tu informe · " + client.Name);
        progress.Show(this); Enabled = false;
        var ready = false; string? failure = null;
        try
        {
            if (openAfter)
            {
                await new ExcelImportService().InspectAsync(job.ImportedFilePath, progress.Token);
                job = job with { SourceSha256 = await Task.Run(() => SafeFiles.Hash(job.ImportedFilePath), progress.Token) };
            }
            var current = job.DataVerification != null && await Task.Run(() => job.DataVerification.IsCurrent(client, job), progress.Token);
            var gateway = new DesktopDataGateway(settings);
            var verified = current ? job.DataVerification! : await new ReportDataPreparationService(gateway)
                .PrepareAsync(client, settings, job, Path.Combine(store.Root, "Backups", client.Id.ToString()), new Progress<string>(progress.Report), progress.Token, openAfter);
            job = job with { Status = "Ready", DataVerification = verified, DataLoadError = null }; SaveExcelJob(job); ready = true;
            if (!current)
            {
                history.Add(new HistoryEntry(DateTimeOffset.Now, client.Name, "Cargar y guardar datos", 0, "Completado",
                    "Datos cargados y guardados: " + string.Join("; ", verified.Tables.Select(t => t.Table + ": " + t.Rows + " filas")) + ". Medidas comprobadas: " + verified.MeasuresChecked + ". Excel conservado.", null) { ReportId = client.Id });
                store.Save("history", history);
            }
            if (openAfter)
            {
                try { await gateway.ShowAsync(client, settings, progress.Token); }
                catch (IOException) when (current) { EnvironmentChecker.OpenPowerBi(client, settings); }
            }
        }
        catch (OperationCanceledException) { failure = "Carga cancelada. El informe creado se conserva; podés reintentar sin volver a generarlo."; }
        catch (Exception ex) { failure = ex is IOException ? ex.Message : "No se pudo terminar de cargar y guardar los datos. Revisá Power BI y reintentá desde la app."; }
        finally
        {
            progress.Close(); Enabled = true; running = false;
            if (!ready)
            {
                job = job with { Status = "FilesReady", DataVerification = null, DataLoadError = failure }; SaveExcelJob(job);
                Home();
            }
            else if (!openAfter)
            {
                excelDraftName = client.Name; excelDraftFile = job.ImportedFilePath;
                wizardCompleted = client; wizardStep = 3; ExcelReportPage();
            }
            else Home();
        }
        if (ready && failure == null)
            NotifyCompletion("Informe de Power BI listo", $"El informe de {client.Name} terminó: los datos están cargados, verificados y guardados.");
        if (failure != null) Dialogs.Result(this, "Falta completar la carga de datos", failure);
    }
    private static string PreviewCaption(WorkbookPreview preview) => $"✓ {preview.Sheets.Count} hoja(s) detectada(s): " + string.Join(", ", preview.Sheets.Take(4).Select(s => s.Name)) + (preview.Warnings.Count > 0 ? " · Revisá la vista previa." : "");

    private async Task PrepareExcelAsync(string name, string file, string instructions)
    {
        if (running) return;
        try
        {
            name = ProjectService.ValidateName(name);
            if (string.IsNullOrWhiteSpace(file)) throw new InvalidOperationException("Primero elegí el Excel que querés usar.");
            if (string.IsNullOrWhiteSpace(instructions)) throw new InvalidOperationException("Contanos qué querés mostrar en tu informe.");
            if (!Directory.Exists(settings.TemplateFolder)) throw new InvalidOperationException("Falta preparar el diseño base. En Configuración, elegí una carpeta de plantilla o pedile ayuda a quien instaló la aplicación.");
        }
        catch (Exception ex) { Error(ex); return; }
        ExcelReportJob? job = null; bool startPlan = false;
        running = true; using var progress = new ProgressDialog("Preparando tus datos"); progress.Show(this); Enabled = false;
        try
        {
            name = ClientNames.Match(name, KnownClientNames()) ?? name;
            var imported = await new ExcelImportService().CreateReportAsync(name, file, settings, clients.ToArray(), reportKind + " · " + reportDesign, progress.Token);
            // Once the import commits, retain a resumable draft even if cancellation arrives during hashing.
            var hash = await Task.Run(() => SafeFiles.Hash(imported.ImportedFilePath));
            job = new(imported.Client.Id, imported.ImportedFilePath, imported.Preview.ToPromptSummary(), instructions.Trim(), hash, null, "AwaitingPlan"); SaveExcelJob(job);
            selected = imported.Client; clients.Add(imported.Client); SaveClients();
            startPlan = !progress.Token.IsCancellationRequested;
        }
        catch (OperationCanceledException) { MessageBox.Show(this, "Preparación cancelada. Tu Excel original se conservó."); }
        catch (Exception ex) { Error(ex); }
        finally { progress.Close(); Enabled = true; running = false; }
        if (job != null)
        {
            wizardStep = 3; ExcelReportPage();
            if (startPlan) await RunActionAsync(ExcelReportActions.Plan, job.Instructions, job);
            else MessageBox.Show(this, "Preparación cancelada. Conservamos un borrador; podés continuar desde Inicio cuando quieras.");
        }
    }
    private async Task ResumeExcelAsync(ExcelReportJob job)
    {
        if (running) return;
        selected = clients.FirstOrDefault(c => c.Id == job.ClientId); if (selected == null) return;
        SaveSelectedClient();
        if (ExcelReportState.FilesBuilt(job)) { await PrepareReportDataAsync(selected, job, true); return; }
        if (ExcelReportRecoveryService.HasCompletedCopy(job)) { await RecoverExcelReportAsync(selected, job); return; }
        if (!string.IsNullOrEmpty(job.ApprovedPlan) && ExcelReportActions.IsPlanReady(job.ApprovedPlan))
        {
            await RunActionAsync(ExcelReportActions.Build, job.Instructions, job); return;
        }
        var lastPlan = job.LastPlan ?? job.ApprovedPlan;
        if (lastPlan == null && job.Status == "NeedsData") lastPlan = history.LastOrDefault(h => h.Client == selected.Name && h.Action == ExcelReportActions.Plan.Title && h.Status == "Completado")?.Summary;
        if (!string.IsNullOrEmpty(lastPlan))
        {
            await ReviewExcelPlanAsync(job, lastPlan);
        }
        else await RunActionAsync(ExcelReportActions.Plan, job.Instructions, job);
    }
    private async Task ReviewExcelPlanAsync(ExcelReportJob job, string plan)
    {
        var client = clients.FirstOrDefault(c => c.Id == job.ClientId); if (client == null) return;
        var choice = ExcelPlanDialog.Review(this, client.Name, plan);
        if (choice == DialogResult.OK)
        {
            var approved = job with { LastPlan = plan, ApprovedPlan = plan, Status = "PlanReady" }; SaveExcelJob(approved);
            await RunActionAsync(ExcelReportActions.Build, approved.Instructions, approved);
        }
        else if (choice == DialogResult.Ignore)
        {
            var retry = job with { ApprovedPlan = null, LastPlan = null, Status = "AwaitingPlan" }; SaveExcelJob(retry);
            await RunActionAsync(ExcelReportActions.Plan, retry.Instructions, retry);
        }
        else if (choice == DialogResult.Retry)
        {
            var revised = Dialogs.Ask(this, "Cambiá tu pedido", "¿Qué querés mostrar en el informe?", job.Instructions); if (revised == null) return;
            var updated = job with { Instructions = revised, ApprovedPlan = null, LastPlan = null, Status = "AwaitingPlan" }; SaveExcelJob(updated);
            await RunActionAsync(ExcelReportActions.Plan, revised, updated);
        }
    }
    private async Task RecoverExcelReportAsync(Client client, ExcelReportJob job)
    {
        if (running) return;
        running = true;
        using var progress = new ProgressDialog("Recuperando el informe ya creado · " + client.Name);
        progress.Show(this); Enabled = false;
        ExcelReportJob? recovered = null;
        try
        {
            var entry = history.LastOrDefault(h => h.ReportId == client.Id && h.Action == ExcelReportActions.Build.Title && h.Backup != null)
                ?? throw new IOException("No se encontró el backup correspondiente a esa creación. La copia se conserva y no se volvió a ejecutar Codex.");
            progress.Report("Verificando y recuperando los archivos, sin volver a generar…");
            var result = await Task.Run(() => new ExcelReportRecoveryService().Recover(store.Root, client, job, entry.Backup!, progress.Token), progress.Token);
            recovered = result.Job; SaveExcelJob(recovered);
            history.Add(new HistoryEntry(DateTimeOffset.Now, client.Name, "Recuperar informe generado", 0, "Completado", result.Evidence + "\nSe reutilizó la copia terminada, sin ejecutar Codex.", result.Backup) { ReportId = client.Id });
            store.Save("history", history);
        }
        catch (OperationCanceledException) { Error(new IOException("Recuperación cancelada. La copia generada se conserva.")); }
        catch (Exception ex) { Error(ex); }
        finally { progress.Close(); Enabled = true; running = false; }
        if (recovered != null) await PrepareReportDataAsync(client, recovered, false);
    }
    private async Task UseClientExcelFileAsync(string clientName, string filePath)
    {
        if (running) return;
        running = true; using var progress = new ProgressDialog("Revisando el Excel"); progress.Show(this); Enabled = false;
        try
        {
            var preview = await new ExcelImportService().InspectAsync(filePath, progress.Token);
            ResetWizard(); excelDraftName = clientName; excelDraftFile = filePath; excelDraftPreview = preview;
            ExcelReportPage();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error(ex); }
        finally { progress.Close(); Enabled = true; running = false; }
    }
}

internal static class ExcelPlanDialog
{
    public static DialogResult Review(IWin32Window owner, string client, string plan)
    {
        using var form = new Form { Text = "Tu informe · " + client, Width = 880, Height = 680, MinimumSize = new Size(700, 500), StartPosition = FormStartPosition.CenterParent, Font = new Font("Segoe UI", 11), BackColor = Theme.Background };
        var status = ExcelPlanStatus.Parse(plan);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        layout.Controls.Add(Theme.Text(status.Ready ? "Así vamos a presentar tus datos" : "Falta verificar tu Excel", 20, true), 0, 0);
        var explanation = Theme.Text(status.Explanation, 11, !status.Ready); explanation.Dock = DockStyle.Fill; explanation.MaximumSize = Size.Empty; explanation.AutoSize = false; layout.Controls.Add(explanation, 0, 1);
        layout.Controls.Add(new TextBox { Text = status.VisibleText.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"), ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle }, 0, 2);
        var notice = Theme.Text("Al crear, autorizás conectar el informe al Excel elegido y reemplazar los ejemplos del diseño base, solo en este informe nuevo. Se guardará un proyecto .pbip con sus carpetas de reporte y modelo. Tu Excel original se conserva.", 10); notice.Dock = DockStyle.Fill; notice.MaximumSize = Size.Empty; notice.AutoSize = false; layout.Controls.Add(notice, 0, 3);
        var create = Theme.Button("Crear informe", (_, _) => form.DialogResult = DialogResult.OK, true); create.Enabled = status.Ready;
        if (!status.Ready) create.BackColor = ColorTranslator.FromHtml("#E5E7EB");
        var retryButton = Theme.Button("Reintentar lectura", (_, _) => form.DialogResult = DialogResult.Ignore, !status.Ready); retryButton.Visible = !status.Ready;
        layout.Controls.Add(Theme.Row(create, retryButton, Theme.Button("Cambiar mi pedido", (_, _) => form.DialogResult = DialogResult.Retry), Theme.Button("Ahora no", (_, _) => form.DialogResult = DialogResult.Cancel)), 0, 4);
        form.Controls.Add(layout); return form.ShowDialog(owner);
    }
}
