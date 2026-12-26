using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

/// <summary>Lists the actual registered files; it never moves or duplicates report sources.</summary>
public static class ClientReportFilesService
{
    public static IReadOnlyList<ClientLinkedFile> List(string clientName, IEnumerable<Client> clients, IEnumerable<ExcelReportJob> jobs)
    {
        var result = new List<ClientLinkedFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reports = clients.Where(c => ClientNames.Normalize(c.Name) == ClientNames.Normalize(clientName)).ToArray();
        var reportJobs = jobs.ToArray();
        for (int i = 0; i < reports.Length; i++)
        {
            var report = reports[i];
            var origin = $"Informe {i + 1}: " + (report.ReportTitle ?? Path.GetFileNameWithoutExtension(report.ProjectPath));
            Add(report.ProjectPath, report.Id, origin, ".pbip", ".pbix");
            var job = reportJobs.FirstOrDefault(j => j.ClientId == report.Id);
            if (job != null) Add(job.ImportedFilePath, report.Id, origin, ".xlsx", ".xls");
        }
        return result;

        void Add(string path, Guid reportId, string origin, params string[] extensions)
        {
            try
            {
                if (!Path.IsPathFullyQualified(path) || !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return;
                var full = Path.GetFullPath(path); SafeFiles.NoLink(full);
                if (!File.Exists(full) || !seen.Add(full)) return;
                var info = new FileInfo(full);
                result.Add(new(new(info.Name, full, info.Name, false, info.Length, info.LastWriteTime), reportId, origin));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
    }
}
