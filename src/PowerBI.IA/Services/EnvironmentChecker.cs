using System.Diagnostics;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public sealed class EnvironmentChecker
{
    public static string FindExecutable(string name, string configured = "")
    {
        if (name.Equals("PBIDesktop", StringComparison.OrdinalIgnoreCase)) return PowerBiDesktopLocator.Find(configured)?.ExecutablePath ?? "";
        if (File.Exists(configured) && Path.GetExtension(configured).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return configured;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(folder.Trim('"'), name + ".exe"); if (File.Exists(candidate)) return candidate;
        }
        if (name == "codex")
        {
            var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai");
            if (Directory.Exists(npm)) return Directory.EnumerateFiles(npm, "codex.exe", SearchOption.AllDirectories).FirstOrDefault() ?? "";
        }
        return "";
    }
    public async Task<List<CheckResult>> CheckAsync(Settings settings, Client? client, CancellationToken ct)
    {
        return await Task.Run(async () =>
        {
            var results = new List<CheckResult> { new("Windows", OperatingSystem.IsWindowsVersionAtLeast(10), Environment.OSVersion.VersionString) };
            var codex = FindExecutable("codex", settings.CodexPath);
            try { using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(20)); results.Add(new("Codex / sesión", true, await new CodexExecService().VerifyAsync(codex, timeout.Token))); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { results.Add(new("Codex / sesión", false, ex.Message)); }
            foreach (var name in new[] { "node", "git" })
            {
                var exe = FindExecutable(name); results.Add(new(name, exe.Length > 0, exe.Length > 0 ? exe : "No encontrado"));
            }
            var npx = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p.Trim('"'), "npx.cmd")));
            results.Add(new("npx", npx, npx ? "Disponible" : "No encontrado"));
            var powerbi = FindExecutable("PBIDesktop", settings.PowerBiPath); results.Add(new("Power BI Desktop", powerbi.Length > 0, powerbi.Length > 0 ? powerbi : "Configurá la ruta o verificá la instalación de Microsoft Store."));
            try { _ = new DesktopDataGateway(settings); results.Add(new("Carga automática de datos", true, "Componentes locales disponibles. Cada informe se comprueba después de cargarlo y guardarlo.")); }
            catch (IOException ex) { results.Add(new("Carga automática de datos", false, ex.Message)); }
            var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            var config = Path.Combine(codexHome, "config.toml");
            results.Add(new("Configuración Codex", File.Exists(config), File.Exists(config) ? "Archivo detectado; no se modifica." : "No encontrada"));
            var configText = File.Exists(config) ? File.ReadAllText(config) : "";
            var mcp = configText.Contains("powerbi-modeling", StringComparison.OrdinalIgnoreCase) || configText.Contains("powerbi-authoring", StringComparison.OrdinalIgnoreCase);
            results.Add(new("MCP Power BI", mcp, mcp ? "Referencia detectada; la conexión real se verifica al ejecutar." : "Sin referencia detectable. Requiere configuración técnica."));
            results.Add(new("Skills for Fabric", Directory.Exists(settings.SkillsFolder), Directory.Exists(settings.SkillsFolder) ? "Carpeta compartida detectada." : "Elegí la carpeta compartida."));
            var agents = client != null && File.Exists(Path.Combine(client.Folder, "AGENTS.md"));
            results.Add(new("AGENTS.md del cliente", agents, agents ? "Detectado" : "Seleccioná un cliente con instrucciones."));
            var report = Directory.Exists(settings.SkillsFolder) && Directory.EnumerateFiles(settings.SkillsFolder, "SKILL.md", SearchOption.AllDirectories).Any(p => p.Contains("report", StringComparison.OrdinalIgnoreCase));
            results.Add(new("Power BI report authoring", report, report ? "Skill detectada; disponibilidad de herramientas no verificada." : "No detectada en la carpeta elegida."));
            return results;
        }, ct);
    }
    public static void OpenFolder(string path) { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false }); }
    public static void OpenPowerBi(Client client, Settings settings)
    {
        if (Path.GetExtension(client.ProjectPath).Equals(".pbip", StringComparison.OrdinalIgnoreCase)) ProjectService.Validate(client);
        OpenPowerBi(client.ProjectPath, settings);
    }
    public static void OpenPowerBi(string reportPath, Settings settings)
    {
        try { Process.Start(PowerBiDesktopLocator.CreateOpenStartInfo(reportPath, settings.PowerBiPath)); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new IOException("Windows no pudo abrir el informe con Power BI Desktop. Verificá que la instalación esté disponible y que PBIP/PBIX estén asociados a Power BI Desktop.", ex);
        }
    }
}
