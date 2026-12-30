using PowerBI.IA.Models;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed class SetupWizardForm : Form
{
    private readonly Settings settings;
    private readonly IFirstRunSetupService service;
    private readonly Label status = Theme.Text("Estamos buscando las herramientas de tu equipo…", 11, true);
    private readonly Label tools = Theme.Text("Pendiente de comprobar", 10);
    private readonly Label account = Theme.Text("Tu cuenta se conecta en el navegador. No necesitás claves API.", 10);
    private readonly TextBox details = new() { Name = "SetupDetails", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 690, Height = 130, Visible = false };
    private readonly TextBox folder;
    private readonly Button prepare, signIn, verifyAccount, finish, browse, later;
    private CancellationTokenSource? operation;
    private bool toolsReady, accountReady, busy, folderChanged;
    private readonly bool preserveFolders;
    public bool Completed { get; private set; }

    public SetupWizardForm(Settings settings, IFirstRunSetupService service)
    {
        this.settings = settings; this.service = service;
        preserveFolders = settings.SetupComplete || Directory.Exists(settings.ClientsFolder) || Directory.Exists(settings.FilesFolder);
        Name = "SetupWizard"; Text = "Bienvenido a Power BI + IA";
        ClientSize = new Size(790, 760); MinimumSize = new Size(650, 540);
        StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 10); BackColor = Theme.Background;
        AutoScaleMode = AutoScaleMode.Dpi; MaximizeBox = false;
        var page = Theme.Stack(); page.Padding = new Padding(28);
        page.Controls.Add(Theme.Text("Empezá sin configurar herramientas", 22, true));
        page.Controls.Add(Theme.Text("Buscamos lo que ya tenés y preparamos lo que falta. Necesitás Internet; Windows puede pedir permisos para instalar componentes.", 11));
        page.Controls.Add(Theme.Text("1. Preparar tu equipo", 14, true));
        prepare = Theme.Button("Preparar mi equipo", async (_, _) => await RunAsync(PrepareAsync), true); prepare.Name = "PrepareComputer";
        page.Controls.Add(prepare); page.Controls.Add(tools);
        page.Controls.Add(Theme.Text("2. Conectar tu cuenta", 14, true));
        signIn = Theme.Button("Iniciar sesión con ChatGPT", async (_, _) => await RunAsync(async token =>
        {
            status.Text = "Completá el inicio de sesión en el navegador. Te esperamos acá…";
            await service.SignInAsync(settings, token); MarkAccountReady();
        })); signIn.Name = "SignInChatGPT";
        verifyAccount = Theme.Button("Ya inicié sesión: comprobar", async (_, _) => await RunAsync(async token =>
        {
            await service.VerifyAccountAsync(settings, token); MarkAccountReady();
        })); verifyAccount.Name = "VerifyChatGPT";
        page.Controls.Add(Theme.Row(signIn, verifyAccount)); page.Controls.Add(account);
        page.Controls.Add(Theme.Text("3. Guardar tus informes", 14, true));
        var defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PowerBI_IA");
        folder = new TextBox { Name = "ReportsFolder", Text = Path.GetDirectoryName(settings.ClientsFolder) ?? defaultFolder, Width = 490, ReadOnly = true };
        browse = Theme.Button("Cambiar carpeta", (_, _) =>
        {
            var selected = Dialogs.Folder(this, "Dónde querés guardar tus informes");
            if (selected != null) { folder.Text = selected; folderChanged = true; }
        });
        page.Controls.Add(Theme.Row(folder, browse));
        page.Controls.Add(Theme.Text("La base de los informes viene incluida, sin datos privados. No tenés que buscar ni elegir una plantilla.", 10));
        status.Name = "SetupStatus"; page.Controls.Add(status);
        finish = Theme.Button("Comprobar y continuar", async (_, _) =>
        {
            if (Completed && !busy) { DialogResult = DialogResult.OK; Close(); return; }
            await RunAsync(CompleteSetupAsync);
        }, true); finish.Name = "FinishSetup";
        later = Theme.Button("Configurar más tarde", (_, _) =>
        {
            if (busy) { status.Text = "Cancelando. Esperá a que se detenga la preparación…"; operation?.Cancel(); }
            else { DialogResult = DialogResult.Cancel; Close(); }
        }); later.Name = "SetupLater";
        page.Controls.Add(Theme.Row(finish, later));
        page.Controls.Add(Theme.Button("Ver detalles", (_, _) => details.Visible = !details.Visible));
        page.Controls.Add(details); Controls.Add(page);
        void FitContent()
        {
            var width = Math.Max(280, page.ClientSize.Width - page.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 8);
            foreach (var label in page.Controls.OfType<Label>()) label.MaximumSize = new Size(width, 0);
            foreach (var row in page.Controls.OfType<FlowLayoutPanel>()) row.MaximumSize = new Size(width, 0);
            folder.Width = Math.Max(220, width - browse.Width - 24);
            details.Width = width;
        }
        page.SizeChanged += (_, _) => FitContent(); FitContent();
        Shown += async (_, _) => await RunAsync(InspectAsync);
        FormClosing += (_, e) =>
        {
            if (busy) { e.Cancel = true; operation?.Cancel(); status.Text = "Cancelando. Esperá y luego cerrá esta ventana."; }
        };
        UpdateButtons();
    }

    private void MarkAccountReady()
    {
        accountReady = true; account.Text = "Cuenta ChatGPT conectada y comprobada.";
        status.Text = "Elegí dónde guardar tus informes y continuá.";
    }

    private async Task CompleteSetupAsync(CancellationToken token)
    {
        status.Text = "Comprobando tu equipo y la carpeta de informes…";
        await service.CompleteAsync(settings, folderChanged || !preserveFolders ? folder.Text : null, token);
        Completed = true; status.Text = "Tu equipo está listo. Ya podés crear tu primer informe.";
        finish.Text = "Crear mi primer informe";
    }

    private async Task InspectAsync(CancellationToken token)
    {
        var checks = await service.InspectAsync(settings, token);
        toolsReady = checks.All(c => c.Ok);
        tools.Text = toolsReady ? "Herramientas detectadas. Pulsá Preparar mi equipo para preparar la base incluida."
            : "Falta preparar: " + string.Join(", ", checks.Where(c => !c.Ok).Select(c => c.Name)) + ".";
        // The first button also prepares the bundled template, even on an equipped computer.
        toolsReady = false;
        status.Text = "Pulsá Preparar mi equipo para empezar.";
    }

    private async Task PrepareAsync(CancellationToken token)
    {
        toolsReady = accountReady = false;
        status.Text = "Preparando el equipo y la base de tus informes…";
        var progress = new Progress<string>(line =>
        {
            if (IsDisposed) return;
            if (details.TextLength > 60000) details.Text = details.Text[^30000..];
            details.AppendText(line + Environment.NewLine);
            if (line.Contains("Power BI Desktop", StringComparison.OrdinalIgnoreCase)) status.Text = "Comprobando o instalando Power BI Desktop…";
            else if (line.Contains("Node", StringComparison.OrdinalIgnoreCase)) status.Text = "Preparando las herramientas de trabajo…";
            else if (line.Contains("base de tus informes", StringComparison.OrdinalIgnoreCase)) status.Text = "Preparando la base de tus informes…";
        });
        await service.PrepareAsync(settings, progress, token);
        toolsReady = true; tools.Text = "Equipo preparado. Base de informes incluida y configurada.";
        status.Text = "Ahora conectá tu cuenta ChatGPT.";
        try { await service.VerifyAccountAsync(settings, token); MarkAccountReady(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { account.Text = "Iniciá sesión con ChatGPT para continuar."; }
    }

    private void UpdateButtons()
    {
        prepare.Enabled = !busy && !Completed;
        signIn.Enabled = verifyAccount.Enabled = !busy && toolsReady && !Completed;
        finish.Enabled = !busy && (Completed || toolsReady && accountReady);
        browse.Enabled = !busy && !Completed;
        later.Text = busy ? "Cancelar" : Completed ? "Cerrar" : "Configurar más tarde";
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (busy || Completed) return;
        busy = true; operation = new CancellationTokenSource(); UpdateButtons();
        try { await action(operation.Token); }
        catch (OperationCanceledException) { status.Text = "No se completó la comprobación. Podés reintentar; las herramientas ya instaladas se conservan."; }
        catch (Exception ex)
        {
            status.Text = "No pudimos completar este paso. " + CodexEvents.Redact(ex.Message);
            details.AppendText(CodexEvents.Redact(ex.ToString()) + Environment.NewLine);
        }
        finally { operation.Dispose(); operation = null; busy = false; UpdateButtons(); }
    }
}
