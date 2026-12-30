using System.Diagnostics;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private readonly Label usageLabel = new() { Dock = DockStyle.Fill, AutoSize = false, Padding = new Padding(10, 6, 4, 4),
        Text = "Codex · Consultando cuota de tu cuenta…", Font = new Font("Segoe UI", 9), AccessibleName = "Cuota de Codex e informes estimados" };
    private CodexUsageSnapshot? usageSnapshot;
    private bool readingUsage;
    private readonly ToolTip usageTip = new() { AutoPopDelay = 20000 };
    private void ShowUsage(string text)
    {
        var lines = text.Split('\n');
        usageLabel.Text = string.Join("\n", lines.Take(2).Select(l => l.Replace(" (ventana más limitada)", "").Split(". ")[0]));
        usageTip.SetToolTip(usageLabel, text);
    }
    private Panel UsageBanner()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = ColorTranslator.FromHtml("#E9EDFF") };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 150, FlowDirection = FlowDirection.TopDown, Padding = new Padding(4), WrapContents = false };
        buttons.Controls.Add(Theme.Button("Actualizar cuota", async (_, _) => await RefreshUsageAsync()));
        buttons.Controls.Add(Theme.Button("Ver uso", (_, _) => Guard(() => Process.Start(new ProcessStartInfo("https://chatgpt.com/codex/settings/usage") { UseShellExecute = true }))));
        foreach (Button button in buttons.Controls) { button.AutoSize = false; button.MinimumSize = new Size(125, 30); button.Size = new Size(138, 30); button.Padding = Padding.Empty; button.Margin = new Padding(0, 0, 0, 3); }
        var timer = new System.Windows.Forms.Timer { Interval = 180000 };
        timer.Tick += async (_, _) => { if (!running && settings.SetupComplete) await RefreshUsageAsync(); };
        Shown += (_, _) => timer.Start();
        Disposed += (_, _) => { timer.Dispose(); usageTip.Dispose(); };
        panel.Controls.Add(usageLabel); panel.Controls.Add(buttons); return panel;
    }
    private async Task<CodexUsageSnapshot?> RefreshUsageAsync()
    {
        if (!settings.SetupComplete) { ShowUsage("Prepará tu equipo desde Configuración para conectar tu cuenta ChatGPT."); return null; }
        if (readingUsage || IsDisposed) return null;
        readingUsage = true;
        try
        {
            var executable = EnvironmentChecker.FindExecutable("codex", settings.CodexPath);
            usageSnapshot = await new CodexUsageService().ReadAsync(executable, CancellationToken.None);
            if (!IsDisposed) ShowUsage(CodexUsageService.Describe(usageSnapshot, store.Read("codex-report-costs", () => new List<CodexReportCost>()), DateTimeOffset.Now));
            return usageSnapshot;
        }
        catch (Exception)
        {
            usageSnapshot = null;
            if (!IsDisposed) ShowUsage("Codex · Cuota no disponible. Consultá Ver uso.\nInformes estimados: sin datos. Reintentá con Actualizar cuota.\nCompatible con ChatGPT Free según el acceso habilitado en tu cuenta.");
            return null;
        }
        finally { readingUsage = false; }
    }
    private async Task StartUsageMeasurementAsync(Guid clientId)
    {
        var snapshot = await RefreshUsageAsync();
        var pending = store.Read("codex-report-starts", () => new Dictionary<Guid, CodexUsageSnapshot>());
        pending.Remove(clientId);
        if (snapshot != null) pending[clientId] = snapshot;
        store.Save("codex-report-starts", pending);
    }
    private async Task CompleteUsageMeasurementAsync(Guid clientId, bool completed)
    {
        var after = await RefreshUsageAsync();
        var pending = store.Read("codex-report-starts", () => new Dictionary<Guid, CodexUsageSnapshot>());
        if (completed && after != null && pending.Remove(clientId, out var before))
        {
            var costs = store.Read("codex-report-costs", () => new List<CodexReportCost>());
            costs.AddRange(CodexUsageService.Measure(before, after));
            store.Save("codex-report-costs", costs.TakeLast(100).ToList());
            store.Save("codex-report-starts", pending);
            ShowUsage(CodexUsageService.Describe(after, costs, DateTimeOffset.Now));
        }
    }
}
