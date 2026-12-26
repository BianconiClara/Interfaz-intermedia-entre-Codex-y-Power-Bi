using System.Security.Cryptography;
using System.Text;
using PowerBI.IA.Services;

namespace PowerBI.IA.Models;

public sealed record ReportCache(string Path, string Sha256);
public sealed record ReportDataVerification(DateTimeOffset VerifiedAt, string SourceSha256, string ModelFingerprint,
    ReportCache[] Caches, DesktopTableRows[] Tables, int MeasuresChecked)
{
    public static string Fingerprint(Client client)
    {
        var models = Directory.EnumerateDirectories(client.Folder, "*.SemanticModel", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        if (models.Length == 0) throw new IOException("No se encontró el modelo del informe.");
        var contents = string.Join("\n", models.SelectMany(SafeFiles.Files).OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => Path.GetRelativePath(client.Folder, p) + ":" + SafeFiles.Hash(p)));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contents)));
    }
    public static string[] CachePaths(Client client) => Directory.EnumerateDirectories(client.Folder, "*.SemanticModel", SearchOption.TopDirectoryOnly)
        .Select(p => SafeFiles.Inside(client.Folder, Path.GetRelativePath(client.Folder, Path.Combine(p, ".pbi", "cache.abf")))).ToArray();

    public bool IsCurrent(Client client, ExcelReportJob job)
    {
        try
        {
            if (Caches.Length == 0 || Tables.Length == 0 || Tables.Any(t => t.Rows <= 0) || !SourceSha256.Equals(job.SourceSha256, StringComparison.OrdinalIgnoreCase)
                || !SourceSha256.Equals(SafeFiles.Hash(job.ImportedFilePath), StringComparison.OrdinalIgnoreCase)
                || ModelFingerprint != Fingerprint(client)) return false;
            var expected = CachePaths(client);
            return expected.Length == Caches.Length && Caches.All(c => expected.Contains(c.Path, StringComparer.OrdinalIgnoreCase)
                && new FileInfo(c.Path).Length > 0 && SafeFiles.Hash(c.Path) == c.Sha256);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}

public static class ExcelReportState
{
    public static bool FilesBuilt(ExcelReportJob job) => job.Status is "FilesReady" or "Ready";
    public static bool DataReady(ExcelReportJob job) => job.Status == "Ready" && job.DataVerification != null;
}
