using System.Diagnostics;
using System.Text;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;

namespace PowerBI.IA.Services;

public interface IFirstRunSetupService
{
    Task<IReadOnlyList<CheckResult>> InspectAsync(Settings settings, CancellationToken ct);
    Task PrepareAsync(Settings settings, IProgress<string> progress, CancellationToken ct);
    Task SignInAsync(Settings settings, CancellationToken ct);
    Task VerifyAccountAsync(Settings settings, CancellationToken ct);
    Task CompleteAsync(Settings settings, string? reportsFolder, CancellationToken ct);
}

public class FirstRunSetupService(LocalStore store, string? applicationFolder = null) : IFirstRunSetupService
{
    private readonly string appFolder = applicationFolder ?? AppContext.BaseDirectory;

    public static void RefreshPath()
    {
        var paths = new[] { Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm") };
        Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct()));
    }

    public static void Detect(Settings settings)
    {
        RefreshPath();
        settings.CodexPath = EnvironmentChecker.FindExecutable("codex", settings.CodexPath);
        settings.PowerBiPath = EnvironmentChecker.FindExecutable("PBIDesktop", settings.PowerBiPath);
        if (Directory.Exists(settings.SkillsFolder)) return;
        var home = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var root = Path.Combine(home, "plugins", "cache", "fabric-collection", "powerbi-authoring");
        if (Directory.Exists(root)) settings.SkillsFolder = Directory.EnumerateDirectories(root)
            .OrderByDescending(Directory.GetLastWriteTimeUtc).Select(p => Path.Combine(p, "skills"))
            .FirstOrDefault(p => File.Exists(Path.Combine(p, "powerbi-report-cli", "SKILL.md"))) ?? "";
    }

    public virtual async Task<IReadOnlyList<CheckResult>> InspectAsync(Settings settings, CancellationToken ct)
    {
        return await Task.Run(async () =>
        {
            Detect(settings);
            var checks = new List<CheckResult>
            {
                new("Windows de 64 bits", OperatingSystem.IsWindowsVersionAtLeast(10) && Environment.Is64BitOperatingSystem, "Se necesita Windows 10/11 de 64 bits."),
                new("Codex", File.Exists(settings.CodexPath), "Asistente de inteligencia artificial."),
                new("Power BI Desktop", File.Exists(settings.PowerBiPath), "Programa para abrir y revisar tus informes.")
            };
            var node = EnvironmentChecker.FindExecutable("node");
            var nodeReady = false;
            if (File.Exists(node))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    var (code, output) = await CodexExecService.ProbeAsync(node, ["--version"], timeout.Token);
                    nodeReady = code == 0 && Version.TryParse(output.Trim().TrimStart('v'), out var version) && version.Major >= 20;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
            checks.Add(new("Node.js", nodeReady, "Se necesita la versión 20 o superior."));
            checks.Add(new("Git", File.Exists(EnvironmentChecker.FindExecutable("git")), "Herramienta de trabajo local."));
            foreach (var command in new[] { "npm", "npx" })
            {
                var available = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                    .Any(folder => File.Exists(Path.Combine(folder.Trim('"'), command + ".cmd")));
                checks.Add(new(command, available, "Componente de Node.js para preparar las herramientas."));
            }
            var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@microsoft");
            var bridge = File.Exists(Path.Combine(npm, "powerbi-desktop-bridge-cli", "dist", "cli.js"));
            checks.Add(new("Conexión con Power BI", bridge, "Permite cargar y guardar los datos."));
            checks.Add(new("Editor de informes", File.Exists(Path.Combine(npm, "powerbi-report-authoring-cli", "package.json")), "Permite preparar las páginas del informe."));
            try { _ = new DesktopDataGateway(settings); checks.Add(new("Carga y guardado de datos", true, "Componentes locales disponibles.")); }
            catch (IOException) { checks.Add(new("Carga y guardado de datos", false, "Revisá la instalación de Power BI Desktop y reintentá la preparación.")); }
            var configHome = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            var configPath = Path.Combine(configHome, "config.toml");
            var config = File.Exists(configPath) ? await File.ReadAllTextAsync(configPath, ct) : "";
            checks.Add(new("Herramientas de Power BI", File.Exists(Path.Combine(settings.SkillsFolder, "powerbi-report-cli", "SKILL.md"))
                && (config.Contains("powerbi-authoring", StringComparison.OrdinalIgnoreCase) || config.Contains("powerbi-modeling", StringComparison.OrdinalIgnoreCase)), "Complemento de Microsoft para crear informes."));
            ct.ThrowIfCancellationRequested();
            return (IReadOnlyList<CheckResult>)checks;
        }, ct);
    }

    public string EnsureTemplate(Settings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.TemplateFolder) && Directory.Exists(settings.TemplateFolder))
        {
            ValidateTemplate(settings.TemplateFolder);
            return settings.TemplateFolder;
        }
        var source = Path.Combine(appFolder, "Templates", "Base");
        ValidateTemplate(source);
        var destination = Path.Combine(store.Root, "Plantillas", "Base-1");
        if (!Directory.Exists(destination))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var stage = destination + "." + Guid.NewGuid().ToString("N");
            SafeFiles.Copy(source, stage);
            ValidateTemplate(stage);
            Directory.Move(stage, destination);
        }
        ValidateTemplate(destination);
        settings.TemplateFolder = destination;
        return destination;
    }

    public static void ValidateTemplate(string folder)
    {
        if (!Directory.Exists(folder)) throw new IOException("No encontramos la base incluida. Reinstalá la app para recuperarla.");
        var project = ProjectService.Detect(folder);
        ProjectService.Validate(new Client(Guid.Empty, "Base", project));
        if (!Directory.EnumerateFiles(folder, "definition.pbir", SearchOption.AllDirectories).Any()
            || !Directory.EnumerateFiles(folder, "definition.pbism", SearchOption.AllDirectories).Any()
            || !Directory.EnumerateFiles(folder, "model.tmdl", SearchOption.AllDirectories).Any())
            throw new IOException("La base del informe está incompleta. Usá la base incluida o revisala en Configuración avanzada.");
    }

    public ProcessStartInfo PreparationStartInfo()
    {
        var script = Path.Combine(appFolder, "Setup", "Instalar-requisitos.ps1");
        if (!File.Exists(script)) throw new IOException("Falta el preparador del equipo. Reinstalá la app y volvé a intentarlo.");
        var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-FromApp", "-AppFolder", appFolder, "-StateFolder", store.Root }) info.ArgumentList.Add(arg);
        info.Environment.Remove("OPENAI_API_KEY"); info.Environment.Remove("CODEX_API_KEY");
        return info;
    }

    public async Task PrepareAsync(Settings settings, IProgress<string> progress, CancellationToken ct)
    {
        settings.SetupComplete = false;
        store.Save("settings", settings);
        var checks = await InspectAsync(settings, ct);
        if (checks.Any(c => !c.Ok))
        {
            progress.Report("Preparando las herramientas. Windows puede pedir permisos de administrador…");
            using var process = new Process { StartInfo = PreparationStartInfo() };
            process.Start();
            using var cancellation = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // An elevated Windows installer may finish independently; keep setup pending.
                    System.Diagnostics.Debug.WriteLine(ex);
                    try { if (!process.HasExited) process.Kill(); }
                    catch (Exception stopError) when (stopError is InvalidOperationException or System.ComponentModel.Win32Exception) { System.Diagnostics.Debug.WriteLine(stopError); }
                }
            });
            async Task ReadAsync(StreamReader reader)
            {
                while (await reader.ReadLineAsync(ct) is { } line) progress.Report(CodexEvents.Redact(line));
            }
            await Task.WhenAll(process.WaitForExitAsync(ct), ReadAsync(process.StandardOutput), ReadAsync(process.StandardError));
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException("No pudimos completar la preparación. Revisá tu conexión y los permisos de Windows. Podés ver los detalles y reintentar; si falta WinGet, instalá App Installer desde Microsoft Store.");
            var saved = store.Read("settings", () => new Settings());
            settings.CodexPath = saved.CodexPath; settings.PowerBiPath = saved.PowerBiPath; settings.SkillsFolder = saved.SkillsFolder;
        }
        progress.Report("Preparando la base de tus informes…");
        EnsureTemplate(settings);
        store.Save("settings", settings);
        checks = await InspectAsync(settings, ct);
        if (checks.Any(c => !c.Ok)) throw new IOException("Todavía faltan componentes: " + string.Join(", ", checks.Where(c => !c.Ok).Select(c => c.Name)) + ". Reintentá la preparación.");
    }

    public async Task SignInAsync(Settings settings, CancellationToken ct)
    {
        Detect(settings);
        var result = await CodexExecService.ProbeAsync(settings.CodexPath, ["-c", "forced_login_method=\"chatgpt\"", "login"], ct);
        if (result.Code != 0) throw new IOException("No se completó el inicio de sesión. Reintentá y completá el acceso en tu navegador.");
        await VerifyAccountAsync(settings, ct);
    }

    public virtual async Task VerifyAccountAsync(Settings settings, CancellationToken ct)
    {
        Detect(settings);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await new CodexExecService().VerifyAsync(settings.CodexPath, timeout.Token);
        var login = await CodexExecService.ProbeAsync(settings.CodexPath, ["login", "status"], timeout.Token);
        if (login.Code != 0 || !login.Output.Contains("ChatGPT", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Conectá tu cuenta con Iniciar sesión con ChatGPT para continuar.");
    }

    public async Task CompleteAsync(Settings settings, string? reportsFolder, CancellationToken ct)
    {
        settings.SetupComplete = false;
        store.Save("settings", settings);
        var checks = await InspectAsync(settings, ct);
        if (checks.Any(c => !c.Ok)) throw new IOException("Falta preparar el equipo. Volvé al primer paso y reintentá.");
        await VerifyAccountAsync(settings, ct);
        EnsureTemplate(settings);
        string clients = settings.ClientsFolder, files = settings.FilesFolder;
        if (reportsFolder != null)
        {
            if (!Path.IsPathFullyQualified(reportsFolder)) throw new IOException("Elegí una carpeta completa para tus informes.");
            clients = Path.Combine(reportsFolder, "Clientes"); files = Path.Combine(reportsFolder, "Archivos");
        }
        foreach (var folder in new[] { clients, files })
        {
            ct.ThrowIfCancellationRequested(); SafeFiles.NoLink(folder); Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, ".comprobar-" + Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(probe, "", ct); File.Delete(probe);
        }
        ct.ThrowIfCancellationRequested();
        settings.ClientsFolder = clients; settings.FilesFolder = files;
        settings.SetupComplete = true;
        try { store.Save("settings", settings); }
        catch { settings.SetupComplete = false; throw; }
    }
}
