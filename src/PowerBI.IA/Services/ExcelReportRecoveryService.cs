using System.Diagnostics;
using System.Text.Json;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public sealed record ExcelReportRecoveryResult(ExcelReportJob Job, string Backup, string Evidence);

/// <summary>Applies a completed, previously rejected build without invoking Codex.</summary>
public sealed class ExcelReportRecoveryService(Func<bool>? desktopIsOpen = null)
{
    private readonly Func<bool> isDesktopOpen = desktopIsOpen ?? (() => Process.GetProcessesByName("PBIDesktop").Length > 0);
    public static bool HasCompletedCopy(ExcelReportJob job) => job.LastBuildWorkFolder != null &&
        File.Exists(Path.Combine(job.LastBuildWorkFolder, "_brief", "excel-build-result.json"));

    public ExcelReportRecoveryResult Recover(string storeRoot, Client client, ExcelReportJob job, string previousBackup, CancellationToken ct)
    {
        if (isDesktopOpen()) throw new IOException("Guardá y cerrá Power BI antes de recuperar los archivos del informe. La copia generada se conserva.");
        if (job.ClientId != client.Id || ExcelReportState.FilesBuilt(job) || job.ApprovedPlan == null || !ExcelReportActions.IsPlanReady(job.ApprovedPlan))
            throw new IOException("No hay una creación pendiente con un plan aprobado para recuperar.");
        var workRoot = Path.Combine(storeRoot, "Work");
        var stage = SafeFiles.Inside(workRoot, Path.GetRelativePath(workRoot, job.LastBuildWorkFolder ?? ""));
        var backupRoot = Path.Combine(storeRoot, "Backups", client.Id.ToString());
        var previous = SafeFiles.Inside(backupRoot, Path.GetRelativePath(backupRoot, previousBackup));
        SafeFiles.NoLink(stage); SafeFiles.NoLink(previous);
        if (!Directory.Exists(stage) || !Directory.Exists(previous)) throw new IOException("Falta la copia generada o su backup original. No se regeneró el informe ni se consumió cuota.");
        var spec = SafeFiles.Inside(stage, Path.Combine("_brief", "report-spec.md"));
        SafeFiles.NoLink(spec);
        if (!File.Exists(spec) || Normalize(File.ReadAllText(spec)) != Normalize(job.ApprovedPlan))
            throw new IOException("La copia generada no corresponde al plan aprobado actual.");
        ct.ThrowIfCancellationRequested();
        ProjectService.Validate(client);
        ProjectService.Validate(client with { ProjectPath = Path.Combine(stage, Path.GetFileName(client.ProjectPath)) });
        foreach (var file in SafeFiles.Files(stage).Where(f => Path.GetExtension(f).Equals(".json", StringComparison.OrdinalIgnoreCase)))
        { ct.ThrowIfCancellationRequested(); using var parsed = JsonDocument.Parse(File.ReadAllText(file)); }
        var evidence = ExcelBuildValidator.Validate(stage, job.ImportedFilePath, job.SourceSha256);
        var changes = ProjectService.Changed(client.Folder, stage, includeDeleted: true);
        ExcelBuildScope.Validate(client, changes);
        var baseline = SafeFiles.Snapshot(previous);
        var current = SafeFiles.Snapshot(client.Folder);
        if (baseline.Count != current.Count || baseline.Any(p => !current.TryGetValue(p.Key, out var hash) || hash != p.Value))
            throw new IOException("El informe cambió después de esa generación. Se conserva la copia para revisión; no se sobrescribieron tus cambios.");
        var removed = baseline.Keys.Where(r => !File.Exists(SafeFiles.Inside(stage, r))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ct.ThrowIfCancellationRequested();
        var backup = new ProjectService().Backup(client, backupRoot, ct);
        if (isDesktopOpen()) throw new IOException("Power BI se abrió durante la recuperación. Cerralo y reintentá; no se aplicaron los cambios.");
        ct.ThrowIfCancellationRequested();
        ProjectService.Apply(client.Folder, stage, baseline, removed);
        return new(job with { Status = "FilesReady", DataVerification = null, DataLoadError = null }, backup, evidence);
    }
    private static string Normalize(string value) => value.Replace("\r\n", "\n").Trim();
}
