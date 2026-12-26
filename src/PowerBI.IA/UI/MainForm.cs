using System.Diagnostics;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm : Form
{
    private readonly LocalStore store;
    private readonly ProjectService projects = new();
    private readonly ICodexService codex = new CodexExecService();
    private Settings settings;
    private readonly List<Client> clients;
    private readonly List<HistoryEntry> history;
    private readonly List<ExcelReportJob> excelReports;
    private Client? selected;
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly Label system = Theme.Text("Verificá el sistema\nen Configuración", 9);
    private bool running;
    private bool fittingWindow;
    private void FitWindowToScreen()
    {
        if (fittingWindow || WindowState != FormWindowState.Normal) return;
        fittingWindow = true;
        try
        {
            var work = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, work.Width), Math.Min(MinimumSize.Height, work.Height));
            int width = Math.Min(Width, work.Width), height = Math.Min(Height, work.Height);
            Bounds = new Rectangle(Math.Clamp(Left, work.Left, work.Right - width), Math.Clamp(Top, work.Top, work.Bottom - height), width, height);
        }
        finally { fittingWindow = false; }
    }
    private readonly Dictionary<string, Button> navigationButtons = new();
    private void SetNavigation(string active)
    {
        foreach (var (name, button) in navigationButtons) { button.BackColor = name == active ? Color.White : Theme.Navy; button.ForeColor = name == active ? Theme.Navy : Color.White; button.Invalidate(); }
    }

    public MainForm(LocalStore localStore)
    {
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        store = localStore; settings = store.Read("settings", () => new Settings()); clients = store.Read("clients", () => new List<Client>()); history = store.Read("history", () => new List<HistoryEntry>());
        excelReports = store.Read("excel-reports", () => new List<ExcelReportJob>());
        selected = clients.FirstOrDefault(c => c.Id == settings.SelectedClientId) ?? clients.FirstOrDefault();
        Text = "Power BI + IA"; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96); ClientSize = new Size(1200, 820); MinimumSize = new Size(800, 580); StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10); BackColor = Theme.Background;
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 220, BackColor = Theme.Navy, Padding = new Padding(14, 24, 14, 16) };
        var navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var brand = Theme.Text("Mis Informes", 14, true); brand.ForeColor = Color.White; brand.Margin = new Padding(8, 0, 0, 24); navigation.Controls.Add(brand);
        foreach (var item in new[] { "Mis clientes", "Ayuda" })
        {
            var label = item; var button = Theme.Button(label, (_, _) => Navigate(label)); button.Width = 190; button.AutoSize = false; button.Height = 52; button.Margin = new Padding(0, 12, 0, 0); navigationButtons[item] = button; navigation.Controls.Add(button);
        }
        var configuration = Theme.Button("⚙  Configuración", (_, _) => Configuration()); configuration.Dock = DockStyle.Bottom; configuration.AutoSize = false; configuration.AccessibleName = "Configuración"; configuration.BackColor = Theme.Navy; configuration.ForeColor = Color.White; system.ForeColor = Color.White;
        system.Dock = DockStyle.Bottom; system.Height = 50; system.AutoSize = false; sidebar.Controls.Add(navigation); sidebar.Controls.Add(system); sidebar.Controls.Add(configuration);
        Controls.Add(content); Controls.Add(UsageBanner()); Controls.Add(sidebar); Clients();
        Shown += async (_, _) => { FitWindowToScreen(); if (!settings.SetupComplete) await SetupAsync(); else await CheckSystemAsync(false); await RefreshUsageAsync(); };
        ResizeEnd += (_, _) => FitWindowToScreen();
        DpiChanged += (_, _) => BeginInvoke((MethodInvoker)FitWindowToScreen);
        FormClosing += (_, e) => { if (running) { e.Cancel = true; MessageBox.Show(this, "Cancelá la tarea y esperá a que termine antes de cerrar."); } };
    }
    private void Guard(Action action) { try { action(); } catch (Exception ex) { Error(ex); } }
    private void Error(Exception ex) => MessageBox.Show(this, ex.Message, "Power BI + IA", MessageBoxButtons.OK, MessageBoxIcon.Error);
    private void SaveClients() { store.Save("clients", clients); SaveSelectedClient(); }
    private void SaveSelectedClient() { settings.SelectedClientId = selected?.Id; store.Save("settings", settings); }
    private void Navigate(string name)
    {
        if (running) return;
        switch (name) { case "Ayuda": HelpPage(); break; case "Inicio": Home(); break; case "Nuevo informe": if (wizardCompleted != null) ResetWizard(); ExcelReportPage(); break; case "Crear informe": ExcelReportPage(); break; case "Archivos": FileBrowserPage(); break; case "Mis clientes": case "Clientes": Clients(); break; case "Conexión Power BI": DesktopIntegrationPage(); break; case "Automatizaciones": Automations(); break; case "Historial": History(); break; default: Configuration(); break; }
    }
    private FlowLayoutPanel Page(string title, string subtitle)
    {
        SetNavigation(title == "Configuración" ? "" : "Mis clientes");
        foreach (Control old in content.Controls.Cast<Control>().ToArray()) old.Dispose(); content.Controls.Clear();
        var page = Theme.Stack(); page.Controls.Add(Theme.Text(title, 26, true)); page.Controls.Add(Theme.Text(subtitle)); content.Controls.Add(page); return page;
    }
    private Client RequireClient() => selected ?? throw new InvalidOperationException("Primero elegí o creá un cliente.");
    private void NewClient()
    {
        var name = Dialogs.Ask(this, "Nuevo cliente · Paso 1", "¿Cómo se llama el cliente?"); if (name == null) return; name = ProjectService.ValidateName(name);
        var mode = MessageBox.Show(this, "¿Querés crear el cliente desde la plantilla?\n\nSí: copiar plantilla.\nNo: elegir un informe PBIP o PBIX existente.", "Nuevo cliente · Paso 2", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        Client client;
        if (mode == DialogResult.Yes) client = projects.FromTemplate(name, settings);
        else if (mode == DialogResult.No)
        {
            var report = Dialogs.File(this, "Elegí el informe", "Informe Power BI|*.pbip;*.pbix|Proyecto Power BI|*.pbip|Archivo Power BI|*.pbix"); if (report == null) return;
            client = new Client(Guid.NewGuid(), name, report); ValidateDesktopReportClient(client);
        }
        else return;
        if (clients.Any(c => c.ProjectPath.Equals(client.ProjectPath, StringComparison.OrdinalIgnoreCase))) throw new IOException("Ese proyecto ya está registrado.");
        clients.Add(client); selected = client; SaveClients(); Home();
    }
    private void EditClient(Client client)
    {
        var name = Dialogs.Ask(this, "Editar cliente", "Nombre del cliente", client.Name); if (name == null) return;
        var updated = client with { Name = ProjectService.ValidateName(name) };
        if (MessageBox.Show(this, "¿Cambiar también el archivo del informe?", "Editar", MessageBoxButtons.YesNo) == DialogResult.Yes)
        {
            var path = Dialogs.File(this, "Elegí el informe", "Informe Power BI|*.pbip;*.pbix"); if (path == null) return; updated = updated with { ProjectPath = path }; ValidateDesktopReportClient(updated);
            if (clients.Any(c => c.Id != client.Id && c.ProjectPath.Equals(path, StringComparison.OrdinalIgnoreCase))) throw new IOException("Ese proyecto ya está registrado.");
        }
        clients[clients.IndexOf(client)] = updated; if (selected == client) selected = updated; SaveClients(); Clients();
    }
    private void Duplicate(Client client)
    {
        var name = Dialogs.Ask(this, "Duplicar cliente", "Nombre de la copia", client.Name + " Copia"); if (name == null) return;
        var target = SafeFiles.Inside(settings.ClientsFolder, ProjectService.ValidateName(name)); if (Directory.Exists(target)) throw new IOException("La carpeta de destino ya existe.");
        ValidateDesktopReportClient(client);
        if (IsPbix(client)) { SafeFiles.NoLink(target); Directory.CreateDirectory(target); File.Copy(client.ProjectPath, SafeFiles.Inside(target, Path.GetFileName(client.ProjectPath))); }
        else SafeFiles.Copy(client.Folder, target);
        var copy = new Client(Guid.NewGuid(), name, Path.Combine(target, Path.GetFileName(client.ProjectPath))); ValidateDesktopReportClient(copy);
        if (FindExcelJob(client) is { } originalJob)
        {
            var copiedExcel = SafeFiles.Inside(copy.Folder, Path.GetRelativePath(client.Folder, originalJob.ImportedFilePath));
            SaveExcelJob(originalJob with { ClientId = copy.Id, ImportedFilePath = copiedExcel, SourceSha256 = SafeFiles.Hash(copiedExcel), ApprovedPlan = null, LastPlan = null, Status = "AwaitingPlan", DataVerification = null, DataLoadError = null });
        }
        clients.Add(copy); SaveClients(); Clients();
    }
    private void AddData(Client client)
    {
        var file = Dialogs.File(this, "Agregar archivo de datos", "Datos|*.xlsx;*.xls;*.csv;*.txt"); if (file == null) return;
        var folder = Path.Combine(client.Folder, "Datos_entrada"); SafeFiles.NoLink(folder); Directory.CreateDirectory(folder);
        var dest = SafeFiles.Inside(folder, Path.GetFileName(file)); SafeFiles.NoLink(dest);
        if (File.Exists(dest)) throw new IOException("Ya existe un archivo con ese nombre. Renombralo antes de agregarlo.");
        File.Copy(file, dest); MessageBox.Show(this, "Archivo agregado. Power Query no fue modificado. Usá Adaptar nuevos datos para revisar una propuesta.");
    }
    private void Automations()
    {
        if (selected is { } pbixClient && IsPbix(pbixClient)) { DesktopIntegrationPage(); return; }
        var page = Page("Automatizaciones", "Elegí una acción. Las modificaciones requieren revisión antes de aplicarse.");
        page.Controls.Add(Theme.Text("Cliente: " + (selected?.Name ?? "Sin seleccionar"), 13, true));
        foreach (var action in Actions.All.Where(a => a.Key != "Question"))
            page.Controls.Add(Theme.Row(Theme.Button(action.Title, async (_, _) => await RunActionAsync(action), action.Write), Theme.Text(action.Description + (action.Write ? " · Modificación" : " · Solo lectura"), 10)));
    }
    private async Task RunActionAsync(ActionSpec action, string request = "", ExcelReportJob? excelJob = null)
    {
        if (running) return;
        Client client;
        try
        {
            client = RequireClient();
            if (IsPbix(client)) throw new InvalidOperationException("Este informe es un PBIX. Usá Actualizar y revisar para conectar con sus datos. Para editar el diseño con IA, guardá una copia como proyecto Power BI (.pbip) desde Desktop y agregala como informe existente.");
            ProjectService.Validate(client);
            if (FindExcelJob(client) is { Status: not "Ready" } && excelJob == null) throw new InvalidOperationException("Primero terminá de crear el informe desde Inicio → Continuar creación.");
            if (action.Key == ExcelReportActions.Build.Key && (excelJob?.ApprovedPlan == null || !ExcelReportActions.IsPlanReady(excelJob.ApprovedPlan) || ExcelReportState.FilesBuilt(excelJob))) throw new InvalidOperationException("Primero revisá y aprobá la propuesta para este informe nuevo.");
            if (excelJob != null && SafeFiles.Hash(excelJob.ImportedFilePath) != excelJob.SourceSha256) throw new IOException("El Excel importado cambió desde la preparación. Creá una nueva solicitud con la versión actual del archivo.");
        }
        catch (Exception ex) { Error(ex); return; }
        if (action.Key == "CreateAnalysis") { var answer = Dialogs.Ask(this, action.Title, "¿Qué análisis querés agregar?"); if (answer == null) return; request = answer; }
        if (action.Write && excelJob == null && !Dialogs.Confirm(this, "Esta acción puede modificar el informe. Se creará una copia de seguridad.\n\nGuardá los cambios en Power BI y cerrá este proyecto antes de continuar.")) return;
        if (action.Write && Process.GetProcessesByName("PBIDesktop").Length > 0)
        {
            MessageBox.Show(this, "Power BI Desktop está abierto. Guardá y cerrá Desktop antes de modificar archivos. Esta versión no puede consultar cambios sin guardar directamente.", "Guardar primero", MessageBoxButtons.OK, MessageBoxIcon.Warning); return;
        }
        running = true; var watch = Stopwatch.StartNew(); var run = Guid.NewGuid(); string? backup = null; string result = ""; string state = "Error"; int? exitCode = null; string excelEvidence = "";
        string? workFolder = null, codexAnswer = null; bool applying = false;
        using var progress = new ProgressDialog(action.Title + " · " + client.Name);
        var reporter = new Progress<string>(progress.Report);
        progress.Show(this); Enabled = false;
        try
        {
            store.Log(run, $"start client={client.Id} action={action.Key} command=codex-exec-json");
            var baseline = await Task.Run(() => SafeFiles.Snapshot(client.Folder), progress.Token);
            if (action.Write) { progress.Report("Creando backup…"); backup = await Task.Run(() => projects.Backup(client, Path.Combine(store.Root, "Backups", client.Id.ToString()), progress.Token), progress.Token); }
            var stage = Path.Combine(store.Root, "Work", run.ToString("N"));
            workFolder = stage;
            if (excelJob != null && action.Key == ExcelReportActions.Build.Key) excelJob = excelJob with { LastBuildWorkFolder = stage };
            progress.Report("Preparando copia del proyecto…"); await Task.Run(() => SafeFiles.Copy(client.Folder, stage, progress.Token), progress.Token);
            var stagedClient = client with { ProjectPath = Path.Combine(stage, Path.GetFileName(client.ProjectPath)) }; ProjectService.Validate(stagedClient);
            if (action.Key == ExcelReportActions.Build.Key && excelJob?.ApprovedPlan != null)
            {
                var briefFolder = SafeFiles.Inside(stage, "_brief"); Directory.CreateDirectory(briefFolder);
                await File.WriteAllTextAsync(Path.Combine(briefFolder, "report-spec.md"), excelJob.ApprovedPlan, progress.Token);
            }
            ExcelPromptContext? excelContext = null;
            if (excelJob != null)
            {
                progress.Report("Leyendo el Excel completo…");
                excelContext = await new ExcelPromptPreparationService().PrepareAsync(client, stage, excelJob, progress.Token);
            }
            var prompt = new PromptTemplates(Path.Combine(AppContext.BaseDirectory, "Prompts")).Render(action, client, stage, request, settings.SkillsFolder, excelContext);
            var executable = EnvironmentChecker.FindExecutable("codex", settings.CodexPath);
            if (action.Key == ExcelReportActions.Plan.Key) await StartUsageMeasurementAsync(client.Id);
            var response = action.Key == ExcelReportActions.Build.Key && excelContext != null
                ? await new ExcelReportBuildService().ExecuteAsync(codex, executable, client, stage, request, settings.SkillsFolder, excelContext, reporter, progress.Token)
                : await codex.ExecuteAsync(executable, stage, prompt, action.Write, reporter, progress.Token);
            exitCode = response.ExitCode; result = response.Answer; codexAnswer = response.Answer;
            if (response.Failed) throw new InvalidOperationException("Codex no completó la tarea (código " + response.ExitCode + "). Revisá los detalles y tu sesión.\n" + response.Answer);
            if (action.Write)
            {
                progress.Report("Validando archivos de la copia…"); ProjectService.Validate(stagedClient);
                foreach (var json in SafeFiles.Files(stage).Where(p => Path.GetExtension(p).Equals(".json", StringComparison.OrdinalIgnoreCase))) { using var _ = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(json, progress.Token)); }
                var buildExcel = action.Key == ExcelReportActions.Build.Key && excelJob != null;
                if (buildExcel) excelEvidence = await Task.Run(() => ExcelBuildValidator.Validate(stage, excelJob!.ImportedFilePath, excelJob.SourceSha256), progress.Token);
                var changes = await Task.Run(() => ProjectService.Changed(client.Folder, stage, includeDeleted: buildExcel), progress.Token);
                if (buildExcel)
                {
                    ExcelBuildScope.Validate(client, changes);
                }
                progress.Hide(); Enabled = true;
                if (changes.Length == 0) state = "Completado sin cambios";
                else
                {
                    if (buildExcel || Dialogs.Review(this, client.Folder, stage, changes, result + "\n\nBackup: " + backup + "\nLa app valida JSON y rutas; DAX, PBIR y revisión visual dependen de herramientas disponibles para Codex."))
                    {
                        if (Process.GetProcessesByName("PBIDesktop").Length > 0) throw new IOException("Power BI Desktop está abierto. Cerralo antes de aplicar. La copia se conserva en " + stage);
                        var authorizedDeletions = buildExcel ? baseline.Keys.Where(r => !File.Exists(SafeFiles.Inside(stage, r))).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
                        applying = true;
                        await Task.Run(() => ProjectService.Apply(client.Folder, stage, baseline, authorizedDeletions)); state = "Completado";
                    }
                    else state = "Cambios no aplicados";
                }
            }
            else state = "Completado";
            if (excelJob == null) result += "\n\nCopia de trabajo conservada: " + stage;
        }
        catch (OperationCanceledException) { state = "Cancelado"; result = "Tarea cancelada. No se aplicaron cambios al original. La copia parcial se conserva en la carpeta Work de la aplicación."; }
        catch (Exception ex)
        {
            result = excelJob != null && action.Key == ExcelReportActions.Build.Key && workFolder != null && !applying
                ? BuildFailureDetails.Describe(workFolder, ex.Message, codexAnswer) : ex.Message;
            state = "Error";
        }
        finally
        {
            watch.Stop(); progress.Close(); Enabled = true; running = false;
            try
            {
                if (excelJob != null)
                {
                    if (action.Key == ExcelReportActions.Plan.Key && state == "Completado") excelJob = excelJob with { LastPlan = result, ApprovedPlan = null, Status = ExcelReportActions.IsPlanReady(result) ? "PlanReady" : "NeedsData" };
                    else if (action.Key == ExcelReportActions.Build.Key) excelJob = excelJob with { Status = state == "Completado" ? "FilesReady" : state, DataVerification = null, DataLoadError = null };
                    SaveExcelJob(excelJob);
                }
                history.Add(new HistoryEntry(DateTimeOffset.Now, client.Name, action.Title, watch.Elapsed.TotalSeconds, state, CodexEvents.Redact(result), backup) { ReportId = client.Id }); store.Save("history", history); store.Log(run, $"end status={state} exit={exitCode?.ToString() ?? "none"} seconds={watch.Elapsed.TotalSeconds:F1}");
            }
            catch (Exception ex) { Error(ex); }
        }
        if (excelJob != null)
        {
            await CompleteUsageMeasurementAsync(client.Id, action.Key == ExcelReportActions.Build.Key && state == "Completado");
            Home();
            if (action.Key == ExcelReportActions.Plan.Key && state == "Completado")
            {
                var planReady = ExcelReportActions.IsPlanReady(result);
                NotifyCompletion(planReady ? "Plan listo para revisar" : "Análisis terminado: faltan datos",
                    planReady ? $"El plan de {client.Name} está listo. Revisalo y aprobalo para crear el informe."
                        : $"Terminó el análisis de {client.Name}. Revisá los datos pendientes antes de continuar.");
                await ReviewExcelPlanAsync(excelJob, excelJob.ApprovedPlan ?? result);
            }
            else if (action.Key == ExcelReportActions.Build.Key && state == "Completado")
            {
                await PrepareReportDataAsync(client, excelJob, false);
            }
            else Dialogs.Result(this, action.Title + " · " + state, result);
            return;
        }
        Dialogs.Result(this, action.Title + " · " + state, result);
    }
    private void History(string? clientName = null)
    {
        clientName ??= selected?.Name;
        var page = Page("Historial", "Consultá resultados anteriores y recuperá una versión del proyecto.");
        if (clientName == null) { Clients(); return; }
        var owner = clientName;
        page.Controls.Add(Theme.Button("← " + owner, (_, _) => ClientDetails(owner)));
        foreach (var entry in history.Where(h => ClientNames.Normalize(h.Client) == ClientNames.Normalize(owner)).OrderByDescending(h => h.Date))
        {
            var card = new Card { Width = 865, Height = 150 };
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            stack.Controls.Add(Theme.Text(entry.Client + " · " + entry.Action, 14, true));
            stack.Controls.Add(Theme.Text($"{entry.Date.LocalDateTime:g} · {entry.Status} · {entry.Seconds:F0} s", 10));
            stack.Controls.Add(Theme.Row(Theme.Button("Ver resultado", (_, _) => Dialogs.Result(this, entry.Action, entry.Summary)), Theme.Button("Restaurar backup", async (_, _) => await RestoreAsync(entry)))); card.Controls.Add(stack); page.Controls.Add(card);
        }
        FitClientPage(page);
    }
    private async Task RestoreAsync(HistoryEntry entry)
    {
        try
        {
            var client = entry.ReportId is { } reportId ? clients.FirstOrDefault(c => c.Id == reportId)
                : clients.FirstOrDefault(c => ClientNames.Normalize(c.Name) == ClientNames.Normalize(entry.Client) && entry.Backup != null && entry.Backup.StartsWith(Path.Combine(store.Root, "Backups", c.Id.ToString()) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (client == null) throw new IOException("No se encontró el informe correspondiente a este backup. Los archivos se conservan.");
            selected = client; SaveSelectedClient();
            if (entry.Backup == null || !Directory.Exists(entry.Backup)) throw new IOException("Este registro no tiene un backup disponible.");
            var allowedRoot = Path.Combine(store.Root, "Backups", client.Id.ToString());
            SafeFiles.Inside(allowedRoot, Path.GetRelativePath(allowedRoot, entry.Backup));
            if (!File.Exists(Path.Combine(entry.Backup, Path.GetFileName(client.ProjectPath)))) throw new IOException("El backup no corresponde al cliente seleccionado.");
            if (Process.GetProcessesByName("PBIDesktop").Length > 0) throw new IOException("Guardá y cerrá Power BI Desktop antes de restaurar.");
            if (!Dialogs.Confirm(this, "¿Restaurar este backup sobre " + client.Name + "? Se sobrescribirán los archivos correspondientes. Se creará primero otro backup. Los archivos adicionales actuales se conservarán.")) return;
            running = true;
            var safety = await Task.Run(() => projects.Backup(client, Path.Combine(store.Root, "Backups", client.Id.ToString())));
            if (FindExcelJob(client) is { } restoreJob) SaveExcelJob(restoreJob with { ApprovedPlan = null, LastPlan = null, Status = "NeedsReview" });
            await Task.Run(() => { foreach (var file in SafeFiles.Files(entry.Backup)) { var dest = SafeFiles.Inside(client.Folder, Path.GetRelativePath(entry.Backup, file)); SafeFiles.NoLink(dest); Directory.CreateDirectory(Path.GetDirectoryName(dest)!); File.Copy(file, dest, true); } });
            if (FindExcelJob(client) is { } restoredJob) SaveExcelJob(restoredJob with { SourceSha256 = SafeFiles.Hash(restoredJob.ImportedFilePath), Status = "AwaitingPlan" });
            history.Add(new HistoryEntry(DateTimeOffset.Now, client.Name, "Restaurar backup", 0, "Completado", "Restaurado: " + entry.Backup + ". Se conservaron archivos adicionales.", safety) { ReportId = client.Id }); store.Save("history", history); History(client.Name); MessageBox.Show(this, "Backup restaurado. Podés volver a abrir Power BI.");
        }
        catch (Exception ex) { Error(ex); }
        finally { running = false; }
    }
    private void Configuration()
    {
        var page = Page("Configuración", "Conectá tus herramientas. No necesitás claves API ni contraseñas.");
        var fields = new Dictionary<string, TextBox>();
        void Field(string label, string value, bool folder)
        {
            page.Controls.Add(Theme.Text(label, 11, true)); var input = new TextBox { Text = value, Width = 655 }; fields[label] = input;
            page.Controls.Add(Theme.Row(input, Theme.Button("Examinar", (_, _) => { var path = folder ? Dialogs.Folder(this, label) : Dialogs.File(this, label, "Ejecutable|*.exe"); if (path != null) input.Text = path; })));
        }
        page.Controls.Add(Theme.Row(Theme.Button("Ver conexión de Power BI", (_, _) => DesktopIntegrationPage()), Theme.Text("Power BI se detecta automáticamente, incluida la instalación de Microsoft Store.", 9)));
        Field("Carpeta de clientes", settings.ClientsFolder, true); Field("Carpeta de archivos", settings.FilesFolder, true); Field("Carpeta plantilla", settings.TemplateFolder, true); Field("Ruta Power BI Desktop", EnvironmentChecker.FindExecutable("PBIDesktop", settings.PowerBiPath), false); Field("Ruta Codex", EnvironmentChecker.FindExecutable("codex", settings.CodexPath), false); Field("Ruta VS Code (opcional)", settings.VsCodePath, false); Field("Skills for Fabric", settings.SkillsFolder, true);
        void Save()
        {
            if (!Path.IsPathFullyQualified(fields["Carpeta de clientes"].Text)) throw new ArgumentException("Elegí una carpeta de clientes con ruta completa.");
            if (!Path.IsPathFullyQualified(fields["Carpeta de archivos"].Text)) throw new ArgumentException("Elegí una carpeta de archivos con ruta completa.");
            settings.FilesFolder = fields["Carpeta de archivos"].Text;
            settings.ClientsFolder = fields["Carpeta de clientes"].Text; settings.TemplateFolder = fields["Carpeta plantilla"].Text; settings.PowerBiPath = fields["Ruta Power BI Desktop"].Text; settings.CodexPath = fields["Ruta Codex"].Text; settings.VsCodePath = fields["Ruta VS Code (opcional)"].Text; settings.SkillsFolder = fields["Skills for Fabric"].Text; settings.SetupComplete = true; store.Save("settings", settings);
        }
        page.Controls.Add(Theme.Row(Theme.Button("Guardar", (_, _) => Guard(() => { Save(); MessageBox.Show(this, "Configuración guardada."); }), true), Theme.Button("Verificar sistema", async (_, _) => { try { Save(); await CheckSystemAsync(true); } catch (Exception ex) { Error(ex); } }), Theme.Button("Abrir Codex", (_, _) => Guard(() =>
        {
            var exe = EnvironmentChecker.FindExecutable("codex", fields["Ruta Codex"].Text); if (!File.Exists(exe)) throw new IOException("Codex no está instalado o no pudo encontrarse.");
            Process.Start(new ProcessStartInfo(exe) { ArgumentList = { "login" }, UseShellExecute = true });
        }))));
        page.Controls.Add(Theme.Row(Theme.Button("Ver instrucciones", (_, _) => Dialogs.Result(this, "Instalación y sesión", "Codex no está instalado o no pudo encontrarse.\n\nUn administrador puede instalar el CLI oficial de Codex. Consultá README_INSTALACION.md y https://developers.openai.com/codex/cli/\n\nSi ya está instalado con npm, usá Examinar y elegí el codex.exe nativo dentro del paquete @openai. No elijas codex.ps1 o codex.cmd.\n\nPara autenticarte, pulsá Abrir Codex y completá el inicio de sesión habitual con tu cuenta. Esta operación puede abrir la ventana de autenticación de Codex. No ingreses contraseñas ni claves en esta aplicación.")), Theme.Button("Abrir carpeta de la app", (_, _) => Guard(() => EnvironmentChecker.OpenFolder(store.Root)))));
    }
    private async Task CheckSystemAsync(bool show)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35)); var checks = await new EnvironmentChecker().CheckAsync(settings, selected, timeout.Token);
            system.Text = checks.Any(c => c.Name == "Power BI Desktop" && c.Ok) && checks.Any(c => c.Name == "Codex / sesión" && c.Ok) ? "● Herramientas listas" : "○ Revisá Configuración";
            if (show) Dialogs.Result(this, "Estado del sistema", string.Join("\n\n", checks.Select(c => (c.Ok ? "✓ " : "⚠ ") + c.Name + "\n" + c.Detail)));
        }
        catch (Exception ex) { system.Text = "○ Verificación pendiente"; if (show) Error(ex); }
    }
    private async Task SetupAsync()
    {
        using var form = new Form { Text = "Configuremos Power BI + IA", Width = 740, Height = 560, StartPosition = FormStartPosition.CenterParent, Font = Font, BackColor = Theme.Background };
        var page = Theme.Stack(); page.Controls.Add(Theme.Text("Configuremos Power BI + IA", 22, true));
        page.Controls.Add(Theme.Text("Podés completar los pasos ahora o continuarlos desde Configuración."));
        var paths = new[] { EnvironmentChecker.FindExecutable("codex", settings.CodexPath), EnvironmentChecker.FindExecutable("PBIDesktop", settings.PowerBiPath), settings.TemplateFolder, settings.ClientsFolder, settings.SkillsFolder };
        var labels = new[] { "1. Buscar Codex", "2. Buscar Power BI Desktop", "3. Elegir plantilla", "4. Carpeta de clientes", "6. Skills for Fabric" };
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i; var label = Theme.Text(paths[i].Length > 0 ? "Configurado" : "Pendiente", 10);
            page.Controls.Add(Theme.Row(Theme.Button(labels[i], (_, _) => { var path = index < 2 ? Dialogs.File(form, labels[index], "Ejecutable|*.exe") : Dialogs.Folder(form, labels[index]); if (path != null) { paths[index] = path; label.Text = "Configurado"; } }), label));
        }
        page.Controls.Add(Theme.Text("5. Verificar MCP: se comprobará al finalizar. No se cambia la configuración global.", 10));
        page.Controls.Add(Theme.Button("Empezar", (_, _) => form.DialogResult = DialogResult.OK, true)); form.Controls.Add(page);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            settings.CodexPath = paths[0]; settings.PowerBiPath = paths[1]; settings.TemplateFolder = paths[2]; settings.ClientsFolder = paths[3]; settings.SkillsFolder = paths[4]; settings.SetupComplete = true; store.Save("settings", settings); await CheckSystemAsync(true);
        }
    }
}
