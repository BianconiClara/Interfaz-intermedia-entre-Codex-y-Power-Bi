namespace PowerBI.IA.Models;

public sealed class Settings
{
    public string ClientsFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PowerBI_IA", "Clientes");
    public string TemplateFolder { get; set; } = "";
    public string FilesFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA", "Archivos");
    public string PowerBiPath { get; set; } = "";
    public string CodexPath { get; set; } = "";
    public string VsCodePath { get; set; } = "";
    public string SkillsFolder { get; set; } = "";
    public bool SetupComplete { get; set; }
    public Guid? SelectedClientId { get; set; }
}
public sealed record Client(Guid Id, string Name, string ProjectPath)
{
    public string? ClientFolder { get; init; }
    public string? ReportTitle { get; init; }
    public string HomeFolder => ClientFolder ?? Folder;
    public string Folder => Path.GetDirectoryName(ProjectPath)!;
    public override string ToString() => Name;
}
public sealed record HistoryEntry(DateTimeOffset Date, string Client, string Action, double Seconds, string Status, string Summary, string? Backup)
{
    public Guid? ReportId { get; init; }
}
public sealed record ActionSpec(string Key, string Title, string Description, bool Write);
public static class Actions
{
    public static readonly ActionSpec[] All =
    [
        new("UpdateReport", "Actualizar informe", "Actualiza métricas y visualizaciones.", true),
        new("Analyze", "Analizar resultados", "Busca variaciones, tendencias y oportunidades.", false),
        new("PrepareDelivery", "Preparar entrega", "Revisa el informe antes de enviarlo al cliente.", true),
        new("CreateAnalysis", "Crear análisis", "Agrega una página o un análisis al dashboard.", true),
        new("VisualReview", "Revisar dashboard", "Revisa legibilidad, espacios y coherencia visual.", true),
        new("AdaptData", "Adaptar nuevos datos", "Inspecciona archivos y propone cambios sin aplicarlos.", false),
        new("Question", "Pregunta personalizada", "Consultá tus datos sin modificar el proyecto.", false)
    ];
}
public sealed record CodexResult(int ExitCode, string Answer, bool Failed);
public sealed record CheckResult(string Name, bool Ok, string Detail);
