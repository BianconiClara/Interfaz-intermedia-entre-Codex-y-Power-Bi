using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

/// <summary>Prepares complete readable workbook data in the app process, before starting the read-only agent.</summary>
public sealed class ExcelPromptPreparationService
{
    public async Task<ExcelPromptContext> PrepareAsync(Client client, string workingFolder, ExcelReportJob job, CancellationToken ct = default)
    {
        var relative = Path.GetRelativePath(client.Folder, job.ImportedFilePath);
        var stagedWorkbook = SafeFiles.Inside(workingFolder, relative);
        SafeFiles.NoLink(job.ImportedFilePath); SafeFiles.NoLink(stagedWorkbook);
        var sourceHash = await Task.Run(() => SafeFiles.Hash(job.ImportedFilePath), ct);
        var stagedHash = await Task.Run(() => SafeFiles.Hash(stagedWorkbook), ct);
        if (!sourceHash.Equals(job.SourceSha256, StringComparison.OrdinalIgnoreCase) || !stagedHash.Equals(sourceHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("El Excel cambió desde la preparación. Volvé a elegir la versión que querés usar.");
        var outputFolder = SafeFiles.Inside(workingFolder, Path.Combine(".powerbi-ia", "excel-data", Guid.NewGuid().ToString("N")));
        var export = await new ExcelDataExporter().ExportAsync(stagedWorkbook, outputFolder, ct);
        ct.ThrowIfCancellationRequested();
        return new ExcelPromptContext(job.ImportedFilePath, stagedWorkbook, export.PromptSummary,
            job.ApprovedPlan ?? "", job.SourceSha256);
    }
}
