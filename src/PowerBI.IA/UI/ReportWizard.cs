using System.Drawing.Drawing2D;
using PowerBI.IA.Models;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private int wizardStep = 1;
    private string reportKind = "Ventas", reportDesign = "Sobrio";
    private bool dataConsent;
    private Client? wizardCompleted;
    private void ResetWizard()
    {
        wizardStep = 1; excelDraftName = excelDraftFile = excelDraftInstructions = "";
        excelDraftPreview = null; reportKind = "Ventas"; reportDesign = "Sobrio"; dataConsent = false; wizardCompleted = null;
    }
    private static readonly string[] ReportKinds = ["Ventas", "Gastos y resultados", "Cobros pendientes"];
    private static readonly string[] KindDescriptions = ["Cuánto y qué se vende", "En qué se gasta y qué queda", "Quién debe y cuánto"];
    private static readonly string[] Designs = ["Sobrio", "Moderno", "Colorido"];

    private IEnumerable<string> KnownClientNames()
    {
        var names = clients.Select(c => c.Name).ToList();
        foreach (var root in new[] { settings.FilesFolder, settings.ClientsFolder })
        {
            try { if (Directory.Exists(root)) names.AddRange(Directory.EnumerateDirectories(root).Select(Path.GetFileName).OfType<string>().Where(n => !n.StartsWith('.'))); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return names.DistinctBy(ClientNames.Normalize).ToArray();
    }

    private void ExcelReportPage()
    {
        if (!settings.SetupComplete) { Configuration(); return; }
        SetNavigation("Nuevo informe");
        foreach (Control old in content.Controls.Cast<Control>().ToArray()) old.Dispose();
        content.Controls.Clear();
        var layout = new TableLayoutPanel { Name = "ReportWizard", Dock = DockStyle.Fill, BackColor = Theme.Background,
            Padding = new Padding(30, 20, 30, 18), ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        var steps = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        for (int i = 1; i <= 3; i++)
        {
            steps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            var label = Theme.Text(i + ". " + new[] { "Cliente y datos", "Qué mostrar", "Revisar" }[i - 1], 11, true);
            label.Dock = DockStyle.Fill; label.AutoSize = false; label.TextAlign = ContentAlignment.MiddleCenter;
            label.BackColor = i == wizardStep ? Theme.Blue : ColorTranslator.FromHtml("#E8EAF2");
            label.ForeColor = i == wizardStep ? Color.White : Theme.Muted; steps.Controls.Add(label, i - 1, 0);
        }
        layout.Controls.Add(steps, 0, 0);
        var heading = Theme.Text(new[] { "¿De quién es el informe?", "¿Qué querés mostrar?", "Revisá antes de crear" }[wizardStep - 1], 24, true);
        heading.Dock = DockStyle.Fill; heading.AutoSize = false; heading.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(heading, 0, 1);
        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = Padding.Empty };
        layout.Controls.Add(body, 0, 2);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 10, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var back = Theme.Button("← Atrás", (_, _) => { if (wizardStep == 1) Clients(); else { wizardStep--; ExcelReportPage(); } });
        back.Text = wizardStep == 1 ? "← Volver al inicio" : "← Atrás"; back.Visible = wizardCompleted == null; back.Anchor = AnchorStyles.Left | AnchorStyles.Bottom; footer.Controls.Add(back, 0, 0);
        var next = Theme.Button(wizardStep == 3 ? "Crear informe" : "Siguiente →", (_, _) => { }, true);
        next.Name = "WizardNext"; next.Anchor = AnchorStyles.Right | AnchorStyles.Bottom; footer.Controls.Add(next, 2, 0);
        layout.Controls.Add(footer, 0, 3); content.Controls.Add(layout);
        void Fit()
        {
            int width = Math.Max(220, body.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            foreach (Control child in body.Controls)
            {
                if (child is Label && child.AutoSize) child.MaximumSize = new Size(width, 0);
                else child.Width = width;
            }
        }
        body.SizeChanged += (_, _) => Fit();

        if (wizardStep == 1)
        {
            body.Controls.Add(Theme.Section("Paso A · El cliente", Theme.Blue)); body.Controls.Add(Theme.Text("Nombre del cliente", 11, true));
            var name = new TextBox { Name = "WizardClientName", Text = excelDraftName, PlaceholderText = "Ej.: Comercial del Centro", Margin = new Padding(0, 0, 0, 4), AccessibleName = "Nombre del cliente" };
            body.Controls.Add(name);
            var clientStatus = Theme.Text("", 10); clientStatus.Name = "WizardClientStatus"; body.Controls.Add(clientStatus);
            var suggestions = new FlowLayoutPanel { AutoSize = false, Height = 58, WrapContents = true, AutoScroll = true, Margin = Padding.Empty, Visible = false }; body.Controls.Add(suggestions);
            body.Controls.Add(Theme.Section("Paso B · Sus datos", Theme.Teal)); var drop = new ExcelDropPanel { Name = "WizardDrop", Height = 182, AllowDrop = true, Padding = new Padding(3), Margin = new Padding(0, 8, 0, 6) };
            var dropLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(12) };
            var title = Theme.Text("Cargá el Excel del cliente", 16, true); title.Anchor = AnchorStyles.None;
            var file = Theme.Text(excelDraftPreview == null ? "Un archivo .xlsx" : Path.GetFileName(excelDraftFile), 10); file.Name = "WizardFileName"; file.Anchor = AnchorStyles.None;
            var choose = Theme.Button("Buscar el archivo en mi compu", (_, _) => { }); choose.Anchor = AnchorStyles.None;
            dropLayout.Controls.Add(title); dropLayout.Controls.Add(file); dropLayout.Controls.Add(choose); drop.Controls.Add(dropLayout); body.Controls.Add(drop);
            var error = Theme.Text("", 10); error.Name = "WizardFileError"; error.ForeColor = ColorTranslator.FromHtml("#B42318"); error.Visible = false; body.Controls.Add(error);
            var note = Theme.Text("O arrastralo hasta acá · Tu Excel original no se modifica.", 9); body.Controls.Add(note);
            var viewData = Theme.Button("Ver mis datos", (_, _) => { if (excelDraftPreview != null) Dialogs.Result(this, "Vista previa del Excel", excelDraftPreview.ToPromptSummary()); });
            viewData.Enabled = excelDraftPreview != null; body.Controls.Add(viewData);
            var cancellation = new CancellationTokenSource();
            bool inspecting = false; int selection = 0;
            body.Disposed += (_, _) => { cancellation.Cancel(); cancellation.Dispose(); };
            void Update()
            {
                excelDraftName = name.Text;
                bool validName = true;
                try { ProjectService.ValidateName(name.Text); } catch (ArgumentException) { validName = false; }
                next.Enabled = validName && excelDraftPreview != null && !inspecting;
                viewData.Enabled = excelDraftPreview != null && !inspecting;
                string? match = ClientNames.Match(name.Text, KnownClientNames());
                clientStatus.Text = string.IsNullOrWhiteSpace(name.Text) ? "Escribí el nombre para buscarlo entre tus clientes." : !validName ? "Usá un nombre válido, sin símbolos de ruta ni nombres reservados." : match != null ? "✓ Cliente existente: el informe se guardará en su carpeta" : "Cliente nuevo: se creará su carpeta";
                clientStatus.ForeColor = match != null ? ColorTranslator.FromHtml("#147D57") : Theme.Muted;
                foreach (Control child in suggestions.Controls.Cast<Control>().ToArray()) child.Dispose();
                var options = match == null ? ClientNames.Suggestions(name.Text, KnownClientNames()) : [];
                foreach (var option in options.Take(2))
                {
                    var button = Theme.Button("¿Quisiste decir " + option + "?", (_, _) => name.Text = option);
                    button.Font = new Font("Segoe UI", 9); suggestions.Controls.Add(button);
                }
                suggestions.Visible = options.Count > 0;
            }
            async Task Inspect(string[] paths)
            {
                int current = ++selection; inspecting = true; excelDraftPreview = null; excelDraftFile = "";
                dataConsent = false; wizardCompleted = null; choose.Enabled = false; error.Visible = false; file.Text = "Revisando el archivo…"; Update();
                try
                {
                    var preview = await new ExcelImportService().InspectSelectionAsync(paths, cancellation.Token);
                    if (body.IsDisposed || current != selection) return;
                    excelDraftFile = paths[0]; excelDraftPreview = preview; file.Text = Path.GetFileName(paths[0]); note.Text = PreviewCaption(preview);
                }
                catch (OperationCanceledException) { }
                catch (ArchivoInvalidoException ex)
                {
                    if (body.IsDisposed || current != selection) return;
                    file.Text = "Elegí otro archivo para continuar"; error.Text = ex.Message; error.Visible = true; note.Text = "O arrastralo hasta acá · Tu Excel original no se modifica.";
                }
                catch (Exception)
                {
                    if (body.IsDisposed || current != selection) return;
                    file.Text = "Elegí otro archivo para continuar"; error.Text = "No pudimos abrir el archivo. Elegí una copia local .xlsx y volvé a intentarlo."; error.Visible = true;
                }
                finally { if (!body.IsDisposed && current == selection) { inspecting = false; choose.Enabled = true; Update(); Fit(); } }
            }
            choose.Click += async (_, _) =>
            {
                using var picker = new OpenFileDialog { Title = "Elegí el Excel de tu cliente", Filter = "Libro de Excel (*.xlsx)|*.xlsx|Todos los archivos|*.*", Multiselect = false };
                if (picker.ShowDialog(this) == DialogResult.OK) await Inspect(picker.FileNames);
            };
            foreach (var target in new Control[] { drop, dropLayout, title, file })
            {
                target.AllowDrop = true;
                target.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
                target.DragDrop += async (_, e) => await Inspect(e.Data?.GetData(DataFormats.FileDrop) as string[] ?? []);
            }
            name.TextChanged += (_, _) => { dataConsent = false; wizardCompleted = null; Update(); };
            next.Click += (_, _) => { wizardStep = 2; ExcelReportPage(); };
            Update();
        }
        else if (wizardStep == 2)
        {
            body.Controls.Add(Theme.Section("Tema del informe", Theme.Blue));
            TableLayoutPanel Choices(string[] values, string[] captions, bool design)
            {
                var row = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Height = design ? 118 : 105, Margin = new Padding(0, 0, 0, 8) };
                for (int i = 0; i < values.Length; i++)
                {
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3)); var value = values[i];
                    var card = new ChoiceButton(value, captions[i], design, value == (design ? reportDesign : reportKind)) { Dock = DockStyle.Fill, Margin = new Padding(i == 0 ? 0 : 5, 0, i == 2 ? 0 : 5, 0) };
                    card.Click += (_, _) =>
                    {
                        if (design) reportDesign = value; else reportKind = value;
                        dataConsent = false;
                        foreach (var sibling in row.Controls.OfType<ChoiceButton>()) sibling.Selected = sibling == card;
                    };
                    row.Controls.Add(card, i, 0);
                }
                return row;
            }
            body.Controls.Add(Choices(ReportKinds, KindDescriptions, false));
            body.Controls.Add(Theme.Section("¿Con qué colores?", Theme.Purple));
            body.Controls.Add(Choices(Designs, ["Azules y grises", "Verde y azul", "Varios colores"], true));
            body.Controls.Add(Theme.Section("Afiná el pedido", Theme.Teal));
            var examples = Theme.Row(); foreach (var example in new[] { "Comparar con el mes pasado", "Los productos más vendidos" }) { var text = example; examples.Controls.Add(Theme.Button(text, (_, _) => { excelDraftInstructions = string.IsNullOrWhiteSpace(excelDraftInstructions) ? text : excelDraftInstructions + ". " + text; ExcelReportPage(); })); } body.Controls.Add(examples); var extra = new TextBox { Name = "WizardExtra", Text = excelDraftInstructions, Multiline = true, Height = 58, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Ej.: Me interesa comparar los últimos meses." };
            extra.TextChanged += (_, _) => { excelDraftInstructions = extra.Text; dataConsent = false; }; body.Controls.Add(extra);
            next.Click += (_, _) => { wizardStep = 3; ExcelReportPage(); };
        }
        else
        {
            string clientName = ClientNames.Match(excelDraftName, KnownClientNames()) ?? excelDraftName.Trim();
            var summary = new TableLayoutPanel { ColumnCount = 2, RowCount = 4, Height = 166, BackColor = Color.White, Padding = new Padding(16), Margin = new Padding(0, 0, 0, 14) };
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95)); summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var values = new[] { clientName, Path.GetFileName(excelDraftFile), wizardCompleted == null ? reportKind + ", diseño " + reportDesign : wizardCompleted.ReportTitle ?? "Informe desde Excel", "Totales, evolución y detalle, según los datos disponibles" };
            for (int i = 0; i < 4; i++)
            {
                summary.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
                var label = Theme.Text(new[] { "Cliente", "Archivo", "Informe", "Vas a ver" }[i], 10, true); label.Dock = DockStyle.Fill;
                var value = Theme.Text(values[i], 10); value.Dock = DockStyle.Fill; value.AutoSize = false; value.AutoEllipsis = true;
                summary.Controls.Add(label, 0, i); summary.Controls.Add(value, 1, i);
            }
            body.Controls.Add(Theme.Section("Tu informe", Theme.Blue)); body.Controls.Add(summary); body.Controls.Add(Theme.Section("Tu permiso", ColorTranslator.FromHtml("#8A5300")));
            var notice = Theme.Text("Parte de los datos se enviará a la IA para armar el informe.", 11); notice.BackColor = ColorTranslator.FromHtml("#FFF4CE"); notice.Padding = new Padding(12); body.Controls.Add(notice);
            var consent = new CheckBox { Name = "WizardConsent", Text = "Estoy de acuerdo", Checked = dataConsent, AutoSize = false, Height = 36, AccessibleName = "Estoy de acuerdo" }; body.Controls.Add(consent);
            consent.CheckedChanged += (_, _) => { dataConsent = consent.Checked; next.Enabled = dataConsent && excelDraftPreview != null; };
            body.Controls.Add(Theme.Text("Vas a revisar la propuesta antes de construir el informe.", 9));
            next.Enabled = dataConsent && excelDraftPreview != null;
            if (wizardCompleted != null)
            {
                consent.Enabled = false; next.Text = "Abrir informe"; next.Enabled = true;
                notice.Visible = consent.Visible = false;
                body.Controls.Add(Theme.Text("✓ Informe listo. Los datos ya están cargados, verificados y guardados.", 11, true));
                next.Click += (_, _) => Guard(() => OpenClientReport(wizardCompleted));
            }
            else next.Click += async (_, _) =>
            {
                if (!dataConsent || running) return;
                var description = KindDescriptions[Array.IndexOf(ReportKinds, reportKind)];
                var instructions = $"Informe de {reportKind}: {description}. Diseño {reportDesign}. Mostrá totales, evolución y detalle únicamente si las columnas del Excel lo permiten. No inventes datos.\n{excelDraftInstructions}";
                await PrepareExcelAsync(clientName, excelDraftFile, instructions);
            };
        }
        // Pages created after the initial Form autoscale need their logical dimensions scaled too.
        if (IsHandleCreated && DeviceDpi != 96)
        {
            layout.SuspendLayout();
            layout.Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f));
            layout.ResumeLayout(true);
        }
        Fit();
    }
}

internal sealed class ExcelDropPanel : Panel
{
    public ExcelDropPanel() { DoubleBuffered = true; BackColor = Color.White; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); using var pen = new Pen(ColorTranslator.FromHtml("#B7C2DC"), 2) { DashStyle = DashStyle.Dash };
        e.Graphics.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
    }
}

internal sealed class ChoiceButton(string title, string caption, bool chart, bool selected) : Button
{
    private bool isSelected = selected;
    public bool Selected { get => isSelected; set { isSelected = value; Invalidate(); } }
    protected override void OnCreateControl() { base.OnCreateControl(); AccessibleName = title + ". " + caption; Text = title; Cursor = Cursors.Hand; }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.Clear(Color.White);
        using var border = new Pen(Selected ? Theme.Blue : ColorTranslator.FromHtml("#DFE4EE"), Selected ? 2 : 1);
        e.Graphics.DrawRectangle(border, 1, 1, Width - 3, Height - 3);
        using var bold = new Font("Segoe UI", 10, FontStyle.Bold); using var regular = new Font("Segoe UI", 9);
        TextRenderer.DrawText(e.Graphics, title, bold, new Rectangle(10, 10, Width - 30, 26), Theme.Ink, TextFormatFlags.WordBreak);
        TextRenderer.DrawText(e.Graphics, caption, regular, new Rectangle(10, 38, Width - 18, 42), Theme.Muted, TextFormatFlags.WordBreak);
        if (Selected) TextRenderer.DrawText(e.Graphics, "✓", bold, new Point(Width - 24, 9), Theme.Blue);
        if (chart)
        {
            Color[] colors = title == "Moderno" ? [Color.Teal, Theme.Blue, Color.SeaGreen] : title == "Colorido" ? [Theme.Blue, Color.Coral, Color.Goldenrod] : [Theme.Blue, Color.SlateGray, Color.CornflowerBlue];
            for (int i = 0; i < 3; i++) { using var brush = new SolidBrush(colors[i]); int h = 16; e.Graphics.FillRectangle(brush, 16 + i * 30, Height - 10 - h, 22, h); }
        }
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(5, 5, Width - 10, Height - 10));
    }
}
