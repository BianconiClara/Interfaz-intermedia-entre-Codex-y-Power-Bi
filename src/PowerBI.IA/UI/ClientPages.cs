using PowerBI.IA.Models;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private void Clients()
    {
        var page = Page("¡Hola! Armemos un informe", "Con tu Excel, en 3 pasos y sin saber de Power BI.");
        foreach (Control heading in page.Controls.Cast<Control>().ToArray()) heading.Dispose(); page.Controls.Clear();
        var hero = new Card { Height = 258, BackColor = Theme.Blue, Padding = new Padding(24) };
        var heroLayout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Blue };
        var create = Theme.Button("+ Crear informe nuevo", (_, _) => { ResetWizard(); ExcelReportPage(); }); create.Font = new Font("Segoe UI", 15, FontStyle.Bold);
        var steps = Theme.Text("1  Cargás el Excel   →   2  Elegís qué mostrar   →   3  Revisás y listo", 12); steps.ForeColor = Color.White;
        var welcome = Theme.Text("¡Hola! Armemos un informe", 24, true); welcome.ForeColor = Color.White; heroLayout.Controls.Add(welcome); var subtitle = Theme.Text("Con tu Excel, en 3 pasos y sin saber de Power BI.", 12); subtitle.ForeColor = Color.White; heroLayout.Controls.Add(subtitle); heroLayout.Controls.Add(create); heroLayout.Controls.Add(steps); hero.Controls.Add(heroLayout); page.Controls.Add(hero);
        page.Controls.Add(Theme.Text("Tus clientes", 21, true));
        var search = new TextBox { PlaceholderText = "Buscar cliente...", AccessibleName = "Buscar cliente", Width = 340, Margin = new Padding(0, 0, 0, 16) }; page.Controls.Add(search);
        var cards = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty };
        var palette = new[] { Theme.Purple, ColorTranslator.FromHtml("#9D2A5B"), Theme.Teal };
        int index = 0;
        foreach (var name in KnownClientNames().OrderBy(n => n))
        {
            var reports = clients.Count(c => ClientNames.Normalize(c.Name) == ClientNames.Normalize(name));
            var color = palette[index++ % palette.Length];
            var card = new Card { Width = 286, Height = 300, Tag = name, Padding = new Padding(20) };
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var initials = Theme.Text(string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(n => n[0])).ToUpperInvariant(), 22, true);
            initials.ForeColor = color; stack.Controls.Add(initials);
            var title = Theme.Text(name, 15, true); title.MaximumSize = new Size(240, 72); stack.Controls.Add(title);
            stack.Controls.Add(Theme.Text(reports + (reports == 1 ? " informe" : " informes"), 11));
            var open = Theme.Button("Ver sus informes", (_, _) => ClientDetails(name), true); open.BackColor = color; open.Width = 214; open.AutoSize = false; stack.Controls.Add(open);
            card.Controls.Add(stack); cards.Controls.Add(card);
        }
        page.Controls.Add(cards);
        var empty = Theme.Text(cards.Controls.Count == 0 ? "Todavía no tenés clientes. Creá el primer informe para empezar." : "No encontramos clientes con ese nombre."); empty.Visible = cards.Controls.Count == 0; page.Controls.Add(empty);
        search.TextChanged += (_, _) => { foreach (Control card in cards.Controls) card.Visible = card.Tag?.ToString()?.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) == true; empty.Visible = !cards.Controls.Cast<Control>().Any(c => c.Visible); };
        page.Controls.Add(Theme.Button("¿Ya tenés un informe hecho? Traelo acá", (_, _) => Guard(NewClient)));
        FitClientPage(page);
    }

    private void HelpPage()
    {
        var page = Page("¿Cómo te ayudamos?", "Creá y organizá los informes de tus clientes."); SetNavigation("Ayuda");
        page.Controls.Add(Theme.Text("1. Cargá el Excel", 16, true)); page.Controls.Add(Theme.Text("Elegí el cliente y buscá su archivo .xlsx o arrastralo a la pantalla."));
        page.Controls.Add(Theme.Text("2. Elegí qué mostrar", 16, true)); page.Controls.Add(Theme.Text("Seleccioná el tema, los colores y contanos qué necesitás analizar."));
        page.Controls.Add(Theme.Text("3. Revisá y listo", 16, true)); page.Controls.Add(Theme.Text("Revisá los datos y el permiso. Después podrás leer la propuesta y pedir cambios antes de armar el informe."));
        page.Controls.Add(Theme.Button("Crear informe nuevo", (_, _) => { ResetWizard(); ExcelReportPage(); }, true)); FitClientPage(page);
    }
    private void Home()
    {
        if (selected == null) { Clients(); return; }
        ClientDetails(selected.Name);
    }

    private void ClientDetails(string name)
    {
        var reports = clients.Where(c => ClientNames.Normalize(c.Name) == ClientNames.Normalize(name)).ToArray();
        if (selected == null || !reports.Any(c => c.Id == selected.Id)) { selected = reports.FirstOrDefault(); SaveSelectedClient(); }
        var page = Page(name, "Informes y documentos de tu cliente.");
        page.Controls.Add(Theme.Row(
            Theme.Button("← Mis clientes", (_, _) => Clients()),
            Theme.Button("Nuevo informe", (_, _) => { ResetWizard(); excelDraftName = name; ExcelReportPage(); }, true),
            Theme.Button("Archivos", (_, _) => FileBrowserPage(name)),
            Theme.Button("Historial", (_, _) => History(name))));
        foreach (var report in reports)
        {
            var job = FindExcelJob(report);
            var filesBuilt = job == null || ExcelReportState.FilesBuilt(job);
            page.Controls.Add(Theme.Text(report.ReportTitle ?? Path.GetFileNameWithoutExtension(report.ProjectPath), 15, true));
            page.Controls.Add(Theme.Text(!filesBuilt ? "Creación pendiente · Podés continuar cuando quieras" : job != null && !ExcelReportState.DataReady(job) ? "Preparación pendiente" : File.Exists(report.ProjectPath) ? "Informe listo para abrir" : "Informe no encontrado", 10));
            if (!string.IsNullOrWhiteSpace(job?.DataLoadError)) page.Controls.Add(Theme.Text(job.DataLoadError, 10));
            void Select() { selected = report; SaveSelectedClient(); }
            page.Controls.Add(Theme.Row(
                Theme.Button(!filesBuilt ? "Continuar creación" : job?.DataLoadError != null ? "Reintentar carga" : "Abrir informe", async (_, _) => { Select(); if (!filesBuilt && job != null) await ResumeExcelAsync(job); else OpenClientReport(report); }, true),
                Theme.Button("Otras tareas", (_, _) => { Select(); Automations(); }),
                Theme.Button("Actualizar y revisar", async (_, _) => { Select(); await VerifyDesktopIntegrationAsync(report); })));
            page.Controls.Add(Theme.Row(
                Theme.Button("Editar", (_, _) => Guard(() => EditClient(report))),
                Theme.Button("Duplicar", (_, _) => Guard(() => Duplicate(report))),
                Theme.Button("Abrir carpeta", (_, _) => Guard(() => EnvironmentChecker.OpenFolder(report.Folder)))));
        }
        if (reports.Length == 0) page.Controls.Add(Theme.Text("Todavía no hay informes. Podés crear el primero desde un Excel."));
        FitClientPage(page);
    }

    private static void FitClientPage(FlowLayoutPanel page)
    {
        void Fit()
        {
            var width = Math.Max(220, page.ClientSize.Width - page.Padding.Horizontal - 24);
            foreach (Control child in page.Controls)
            {
                if (child.AutoSize) child.MaximumSize = new Size(width, 0);
                else child.Width = width;
            }
        }
        page.SizeChanged += (_, _) => Fit(); Fit();
    }
}
