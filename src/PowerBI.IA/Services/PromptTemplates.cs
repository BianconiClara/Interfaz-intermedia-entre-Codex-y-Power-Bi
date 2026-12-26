using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public sealed class PromptTemplates(string folder)
{
    public string Render(ActionSpec action, Client client, string workingFolder, string userRequest, string skillsFolder, ExcelPromptContext? excel = null)
    {
        var path = Path.Combine(folder, action.Key + ".txt");
        if (!File.Exists(path)) throw new IOException("No se encontró la plantilla de instrucciones: " + action.Key);
        var template = File.ReadAllText(path);
        // A single pass never expands template-looking text inside names, questions or spreadsheet cells.
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CLIENT_NAME"] = client.Name, ["PROJECT_PATH"] = Path.Combine(workingFolder, Path.GetFileName(client.ProjectPath)),
            ["SKILLS_PATH"] = skillsFolder, ["USER_REQUEST"] = userRequest
        };
        if (excel != null)
        {
            values["DATA_FILE_PATH"] = excel.FinalDataPath; values["STAGED_DATA_FILE_PATH"] = excel.StagedDataPath;
            values["WORKBOOK_SUMMARY"] = excel.WorkbookSummary; values["APPROVED_PLAN"] = excel.ApprovedPlan;
            values["DATA_FILE_SHA256"] = excel.SourceSha256;
        }
        return System.Text.RegularExpressions.Regex.Replace(template, @"\{\{([A-Z_]+)\}\}", match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : throw new InvalidDataException("Falta información para preparar las instrucciones: " + match.Groups[1].Value));
    }
}
