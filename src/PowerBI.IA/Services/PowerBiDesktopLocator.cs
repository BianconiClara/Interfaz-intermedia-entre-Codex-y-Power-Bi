using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace PowerBI.IA.Services;

public sealed record PowerBiDesktopInstallation(string ExecutablePath, string InstallationKind, string Version, string? PackageFamilyName = null);
public sealed record PowerBiDesktopInstance(int ProcessId, string ExecutablePath, string WindowTitle, bool HasVisibleWindow);

/// <summary>Current-user discovery only. Never enumerates or changes WindowsApps permissions.</summary>
public static class PowerBiDesktopLocator
{
    private static readonly object PackageLock = new();
    private static DateTimeOffset packageReadAt;
    private static IReadOnlyList<PowerBiDesktopInstallation> cachedPackages = [];

    public static PowerBiDesktopInstallation? Find(string configured = "") => GetInstallations(configured).FirstOrDefault();

    public static IReadOnlyList<PowerBiDesktopInstallation> GetInstallations(string configured = "")
    {
        var found = new List<PowerBiDesktopInstallation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? candidate, string kind, string? version = null, string? family = null)
        {
            if (!TryExecutable(candidate, out var fullPath) || !seen.Add(fullPath)) return;
            if (fullPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) kind = "Microsoft Store";
            if (string.IsNullOrWhiteSpace(version))
            {
                try { version = FileVersionInfo.GetVersionInfo(fullPath).ProductVersion; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { }
            }
            found.Add(new(fullPath, kind, version ?? "", family));
        }
        Add(configured, "Configurada");
        Add(Environment.GetEnvironmentVariable("PBI_DESKTOP_PATH"), "Entorno del proceso");
        foreach (var instance in GetRunningInstances()) Add(instance.ExecutablePath, "Instancia abierta");
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\PBIDesktop.exe");
                Add(key?.GetValue(null) as string, "Instalación tradicional");
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
        {
            Add(Path.Combine(root, "Microsoft Power BI Desktop", "bin", "PBIDesktop.exe"), "Instalación tradicional");
            Add(Path.Combine(root, "Programs", "Microsoft Power BI Desktop", "bin", "PBIDesktop.exe"), "Instalación tradicional");
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { Add(Path.Combine(folder.Trim().Trim('"'), "PBIDesktop.exe"), "PATH"); }
            catch (ArgumentException) { }
        }
        foreach (var package in GetStorePackages()) Add(package.ExecutablePath, package.InstallationKind, package.Version, package.PackageFamilyName);
        return found;
    }

    public static IReadOnlyList<PowerBiDesktopInstance> GetRunningInstances()
    {
        var found = new List<PowerBiDesktopInstance>();
        foreach (var process in Process.GetProcessesByName("PBIDesktop"))
        {
            using (process)
            {
                try
                {
                    var executable = ReadProcessPath(process);
                    found.Add(new(process.Id, executable, process.MainWindowTitle, process.MainWindowHandle != IntPtr.Zero));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException) { }
            }
        }
        return found;
    }

    /// <summary>Sets only the child's environment; the user's global settings and ACLs are untouched.</summary>
    public static void ApplyEnvironment(ProcessStartInfo startInfo, string configured = "")
    {
        var installation = Find(configured);
        if (installation != null) startInfo.Environment["PBI_DESKTOP_PATH"] = installation.ExecutablePath;
    }

    public static ProcessStartInfo CreateOpenStartInfo(string reportPath, string configured = "")
    {
        var fullPath = ValidateReportPath(reportPath);
        var installation = Find(configured);
        if (installation == null)
        {
            // The registered Windows file association can also activate a Store installation.
            return new ProcessStartInfo(fullPath) { UseShellExecute = true };
        }
        var info = new ProcessStartInfo(installation.ExecutablePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(fullPath)! };
        info.ArgumentList.Add(fullPath);
        info.Environment["PBI_DESKTOP_PATH"] = installation.ExecutablePath;
        return info;
    }

    public static string ValidateReportPath(string reportPath)
    {
        if (string.IsNullOrWhiteSpace(reportPath)) throw new IOException("Elegí un archivo PBIP o PBIX.");
        var fullPath = Path.GetFullPath(reportPath);
        var extension = Path.GetExtension(fullPath);
        if (!extension.Equals(".pbip", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".pbix", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Power BI Desktop necesita un archivo PBIP o PBIX.");
        if (!File.Exists(fullPath)) throw new FileNotFoundException("No se encontró el archivo del informe.", fullPath);
        SafeFiles.NoLink(fullPath);
        return fullPath;
    }

    internal static bool TryExecutable(string? candidate, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        try
        {
            var path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(candidate.Trim().Trim('"')));
            if (!Path.GetFileName(path).Equals("PBIDesktop.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
            fullPath = path; return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { return false; }
    }

    internal static IReadOnlyList<PowerBiDesktopInstallation> ParseStorePackages(string json)
    {
        var result = new List<PowerBiDesktopInstallation>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using var document = JsonDocument.Parse(json.Trim().TrimStart('\uFEFF'));
            var packages = document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.EnumerateArray().ToArray() : new[] { document.RootElement };
            foreach (var package in packages)
            {
                if (package.ValueKind != JsonValueKind.Object || !package.TryGetProperty("InstallLocation", out var location) || location.ValueKind != JsonValueKind.String) continue;
                var folder = location.GetString(); if (string.IsNullOrWhiteSpace(folder)) continue;
                var version = package.TryGetProperty("Version", out var versionProperty) && versionProperty.ValueKind == JsonValueKind.String ? versionProperty.GetString() ?? "" : "";
                var family = package.TryGetProperty("PackageFamilyName", out var familyProperty) && familyProperty.ValueKind == JsonValueKind.String ? familyProperty.GetString() : null;
                foreach (var relative in new[] { Path.Combine("bin", "PBIDesktop.exe"), "PBIDesktop.exe" })
                {
                    var candidate = Path.Combine(folder, relative);
                    if (TryExecutable(candidate, out var executable)) { result.Add(new(executable, "Microsoft Store", version, family)); break; }
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or IOException or UnauthorizedAccessException) { }
        return result;
    }

    private static IReadOnlyList<PowerBiDesktopInstallation> GetStorePackages()
    {
        lock (PackageLock)
        {
            if (DateTimeOffset.UtcNow - packageReadAt < TimeSpan.FromSeconds(30)) return cachedPackages;
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "[Console]::OutputEncoding=[System.Text.UTF8Encoding]::new($false); Get-AppxPackage -Name Microsoft.MicrosoftPowerBIDesktop -ErrorAction SilentlyContinue | Select-Object InstallLocation,PackageFamilyName,@{Name='Version';Expression={$_.Version.ToString()}} | ConvertTo-Json -Compress" }) info.ArgumentList.Add(arg);
            try
            {
                using var process = Process.Start(info);
                if (process != null)
                {
                    var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(8000)) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
                    else if (process.ExitCode == 0) cachedPackages = ParseStorePackages(output.GetAwaiter().GetResult());
                }
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException) { }
            packageReadAt = DateTimeOffset.UtcNow;
            return cachedPackages;
        }
    }

    private static string ReadProcessPath(Process process)
    {
        // QueryFullProcessImageName only needs limited query access, including packaged Desktop apps.
        var handle = OpenProcess(0x1000, false, process.Id);
        if (handle == IntPtr.Zero) return "";
        try
        {
            var buffer = new StringBuilder(32768); var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : "";
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder executableName, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
}
