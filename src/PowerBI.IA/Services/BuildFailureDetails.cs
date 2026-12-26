using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PowerBI.IA.Services;

/// <summary>Preserves a failed build's explanation without changing its validation result.</summary>
public static class BuildFailureDetails
{
    public const int MaxAnswerCharacters = 20_000;
    public const int MaxManifestBytes = 1_000_000;
    private const int MaxManifestCharacters = 12_000;
    private const string TruncationNotice = "\n[El detalle se recortó por su extensión.]";

    public static string Describe(string stageFolder, string error, string? codexAnswer = null)
    {
        var text = new StringBuilder("No se aplicaron cambios al informe del cliente.");
        text.Append("\n\nMotivo:\n").Append(SafeText(string.IsNullOrWhiteSpace(error) ? "La generación no pudo completarse." : error));

        try
        {
            // This is the only file read here. Manifest fields never become paths or commands.
            var manifest = SafeFiles.Inside(stageFolder, Path.Combine("_brief", "excel-build-result.json"));
            SafeFiles.NoLink(stageFolder); SafeFiles.NoLink(manifest);
            if (File.Exists(manifest))
            {
                using var stream = new FileStream(manifest, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > MaxManifestBytes) throw new InvalidDataException("El detalle excede el límite permitido.");
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                using var document = JsonDocument.Parse(reader.ReadToEnd(), new JsonDocumentOptions { MaxDepth = 32 });
                var messages = ManifestMessages(document.RootElement);
                if (messages.Length > 0) text.Append("\n\nDetalle de la generación:\n").Append(Limit(SafeText(messages), MaxManifestCharacters));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // Diagnostics must not replace or obscure the original failure, even if their own file is damaged.
            text.Append("\n\nNo se pudo leer el detalle guardado de la generación. Se conserva el motivo original.");
        }

        if (!string.IsNullOrWhiteSpace(codexAnswer))
            text.Append("\n\nRespuesta de Codex:\n").Append(Limit(SafeText(codexAnswer), MaxAnswerCharacters));
        return text.ToString();
    }

    private static string ManifestMessages(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return "";
        var messages = new List<string>();
        foreach (var key in new[] { "reason", "summary" })
            if (root.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(property.GetString()))
                messages.Add(property.GetString()!.Trim());
        if (root.TryGetProperty("limitations", out var limitations) && limitations.ValueKind == JsonValueKind.Array)
            foreach (var limitation in limitations.EnumerateArray())
            {
                if (messages.Count >= 25) { messages.Add("Hay más observaciones en el detalle de la copia de trabajo."); break; }
                if (limitation.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(limitation.GetString()))
                    messages.Add(limitation.GetString()!.Trim());
            }
        return string.Join("\n", messages.Distinct(StringComparer.Ordinal).Select(message => "• " + message));
    }

    private static string SafeText(string value)
    {
        // Protect full Authorization headers before the shared generic key/value redactor runs.
        var headers = Regex.Replace(value, @"(?i)\b(?:proxy-authorization|authorization)[""']?\s*[:=]\s*[""']?\s*(?:Bearer|Basic)\s+[^\s,""'}\]]+", "[SECRETO OMITIDO]");
        return CodexEvents.Redact(headers);
    }

    private static string Limit(string value, int maximum) => value.Length <= maximum ? value : value[..(maximum - TruncationNotice.Length)] + TruncationNotice;
}
