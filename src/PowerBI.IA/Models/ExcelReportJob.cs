namespace PowerBI.IA.Models;

public sealed record ExcelReportJob(Guid ClientId, string ImportedFilePath, string WorkbookSummary,
    string Instructions, string SourceSha256, string? ApprovedPlan, string Status)
{
    public string? LastPlan { get; init; }
    public string? LastBuildWorkFolder { get; init; }
    public ReportDataVerification? DataVerification { get; init; }
    public string? DataLoadError { get; init; }
}

public sealed record ExcelPromptContext(string FinalDataPath, string StagedDataPath,
    string WorkbookSummary, string ApprovedPlan, string SourceSha256);

public static class ExcelReportActions
{
    public static readonly ActionSpec Plan = new("PlanExcelReport", "Preparar informe desde Excel", "Revisa tu archivo y propone el informe.", false);
    public static readonly ActionSpec Build = new("BuildExcelReport", "Crear informe desde Excel", "Construye el informe que aprobaste.", true);
    public static bool IsPlanReady(string plan) => ExcelPlanStatus.Parse(plan).Ready;
    public static string VisiblePlan(string plan) => ExcelPlanStatus.Parse(plan).VisibleText;
}
