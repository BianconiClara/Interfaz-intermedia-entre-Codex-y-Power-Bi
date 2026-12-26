using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public static class ExcelBuildScope
{
    public static void Validate(Client client, IEnumerable<string> changes)
    {
        foreach (var relative in changes)
        {
            var parts = relative.Replace('/', '\\').Split('\\');
            if (Path.IsPathRooted(relative) || parts.Any(p => p is "" or "." or ".."))
                throw new IOException("Ruta inválida en el informe generado: " + relative);
            var artifact = parts.Length > 1 && (parts[0].EndsWith(".Report", StringComparison.OrdinalIgnoreCase) || parts[0].EndsWith(".SemanticModel", StringComparison.OrdinalIgnoreCase));
            // These are retained as text evidence, never evaluated or used as model sources.
            var evidence = parts.Length > 1 && parts[0].Equals("_brief", StringComparison.OrdinalIgnoreCase)
                && Path.GetExtension(relative).ToLowerInvariant() is ".json" or ".md" or ".dax" or ".csv";
            var project = parts.Length == 1 && relative.Equals(Path.GetFileName(client.ProjectPath), StringComparison.OrdinalIgnoreCase);
            if (!artifact && !evidence && !project)
                throw new IOException("La generación intentó cambiar un archivo fuera del informe autorizado: " + relative);
        }
    }
}
