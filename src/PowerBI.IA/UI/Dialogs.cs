namespace PowerBI.IA.UI;

internal static class Dialogs
{
    public static string? Ask(IWin32Window owner, string title, string label, string value = "")
    {
        using var form = new Form { Text = title, Width = 620, Height = 310, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = new Font("Segoe UI", 11), BackColor = Theme.Background };
        var panel = Theme.Stack(); panel.Padding = new Padding(22);
        var input = new TextBox { Text = value, Multiline = true, Width = 550, Height = 95, ScrollBars = ScrollBars.Vertical };
        panel.Controls.Add(Theme.Text(label, 12, true)); panel.Controls.Add(input);
        var ok = Theme.Button("Continuar", (_, _) => form.DialogResult = DialogResult.OK, true);
        panel.Controls.Add(Theme.Row(ok, Theme.Button("Cancelar", (_, _) => form.DialogResult = DialogResult.Cancel)));
        form.Controls.Add(panel); form.AcceptButton = ok;
        return form.ShowDialog(owner) == DialogResult.OK && !string.IsNullOrWhiteSpace(input.Text) ? input.Text.Trim() : null;
    }
    public static bool Confirm(IWin32Window owner, string message) => MessageBox.Show(owner, message, "Power BI + IA", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK;
    public static string? Folder(IWin32Window owner, string title)
    {
        using var dialog = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }
    public static string? File(IWin32Window owner, string title, string filter)
    {
        using var dialog = new OpenFileDialog { Title = title, Filter = filter }; return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }
    public static void Result(IWin32Window owner, string title, string text)
    {
        using var form = new Form { Text = title, Width = 880, Height = 650, StartPosition = FormStartPosition.CenterParent, Font = new Font("Segoe UI", 11) };
        form.Controls.Add(new TextBox { Text = text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"), Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, BackColor = Color.White, BorderStyle = BorderStyle.None }); form.ShowDialog(owner);
    }
    public static bool Review(IWin32Window owner, string original, string stage, string[] files, string summary)
    {
        using var form = new Form { Text = "Revisar cambios antes de aplicar", Width = 1100, Height = 740, MinimumSize = new Size(850, 600), StartPosition = FormStartPosition.CenterParent, Font = new Font("Segoe UI", 10), BackColor = Theme.Background };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(16) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 95)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        layout.Controls.Add(Theme.Text("Revisá los archivos. Aplicar autoriza explícitamente los cambios mostrados, incluidos los que afecten consultas, fuentes, tablas, columnas o relaciones. Las credenciales no deben incluirse. Se conserva el backup previo.", 11, true), 0, 0);
        layout.Controls.Add(new TextBox { Text = summary, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill }, 0, 1);
        var picker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill }; picker.Items.AddRange(files); layout.Controls.Add(picker, 0, 2);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        TextBox Pane(Control parent, string label)
        {
            var text = new TextBox { Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 9), Dock = DockStyle.Fill };
            var title = new Label { Text = label, Dock = DockStyle.Top, Height = 26, ForeColor = Theme.Ink }; parent.Controls.Add(text); parent.Controls.Add(title); return text;
        }
        var before = Pane(split.Panel1, "Original"); var after = Pane(split.Panel2, "Propuesto"); layout.Controls.Add(split, 0, 3);
        string Read(string root, string relative)
        {
            var path = Services.SafeFiles.Inside(root, relative);
            if (!System.IO.File.Exists(path)) return "Archivo nuevo";
            if (new FileInfo(path).Length > 2_000_000) return "Archivo de más de 2 MB. Revisalo externamente antes de aplicar.\r\n" + path;
            return System.IO.File.ReadAllText(path);
        }
        picker.SelectedIndexChanged += (_, _) => { var relative = (string)picker.SelectedItem!; before.Text = Read(original, relative); after.Text = Read(stage, relative); };
        layout.Controls.Add(Theme.Row(Theme.Button("Aplicar cambios", (_, _) => form.DialogResult = DialogResult.OK, true), Theme.Button("Conservar sin aplicar", (_, _) => form.DialogResult = DialogResult.Cancel)), 0, 4);
        form.Controls.Add(layout); if (files.Length > 0) picker.SelectedIndex = 0;
        form.Shown += (_, _) => split.SplitterDistance = split.Width / 2;
        return form.ShowDialog(owner) == DialogResult.OK;
    }
}

internal sealed class ProgressDialog : Form
{
    private readonly Label status = Theme.Text("Preparando…", 14, true);
    private readonly TextBox details = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, Font = new Font("Consolas", 9), Visible = false };
    private readonly CancellationTokenSource cancellation = new();
    public CancellationToken Token => cancellation.Token;
    public ProgressDialog(string title)
    {
        Text = title; Width = 760; Height = 380; StartPosition = FormStartPosition.CenterParent; ControlBox = false; Font = new Font("Segoe UI", 11); BackColor = Theme.Background;
        status.MaximumSize = new Size(690, 70);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 170, Padding = new Padding(20), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        top.Controls.Add(status); top.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Width = 690, Height = 6 });
        top.Controls.Add(Theme.Row(Theme.Button("Cancelar", (_, _) => { cancellation.Cancel(); status.Text = "Cancelando…"; }), Theme.Button("Ver detalles", (_, _) => details.Visible = !details.Visible)));
        Controls.Add(details); Controls.Add(top);
    }
    public void Report(string line)
    {
        if (IsDisposed) return;
        if (line.StartsWith("stdout:") || line.StartsWith("stderr:"))
        {
            if (details.TextLength > 150000) details.Text = details.Text[^75000..];
            details.AppendText(line + Environment.NewLine);
        }
        else status.Text = line;
    }
    protected override void Dispose(bool disposing) { if (disposing) cancellation.Dispose(); base.Dispose(disposing); }
}
