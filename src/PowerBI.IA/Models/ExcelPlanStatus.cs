using System.Text.RegularExpressions;

namespace PowerBI.IA.Models;

/// <summary>Interprets the explicit final status of a proposal without inferring readiness from its prose.</summary>
public sealed record ExcelPlanStatus(bool Ready, bool MarkerPresent, string VisibleText, string Explanation)
{
    public string State => !MarkerPresent ? "MissingStatus" : Ready ? "Ready" : "Blocked";

    private const string StatusPattern = @"RESULTADO_PLAN:[ \t]*(?<status>LISTO|DATOS_INSUFICIENTES)";
    private static readonly Regex FencedStatus = new(
        @"(?:^|\n)[ \t]*```(?:text|txt|plaintext)?[ \t]*\n[ \t]*" + StatusPattern + @"[ \t]*\n[ \t]*```[ \t]*\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex FinalLineStatus = new(
        @"(?:^|\n)[ \t]*(?:`" + StatusPattern + @"`|" + StatusPattern + @")[ \t]*\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex OtherStatus = new(@"RESULTADO_PLAN[ \t]*:", RegexOptions.CultureInvariant);

    public static ExcelPlanStatus Parse(string? response)
    {
        var text = (response ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        var match = FencedStatus.Match(text);
        if (!match.Success) match = FinalLineStatus.Match(text);
        if (!match.Success)
            return new(false, false, text,
                "No pudimos confirmar que la propuesta esté lista para construir. Reintentá la lectura del Excel.");

        var visible = text[..match.Index].Trim();
        if (OtherStatus.IsMatch(visible))
            return new(false, true, visible,
                "La respuesta contiene estados contradictorios. Reintentá la lectura antes de crear el informe.");
        if (visible.Length == 0)
            return new(false, true, "",
                "Todavía no recibimos una propuesta para revisar. Reintentá la lectura del Excel.");
        if (match.Groups["status"].Value == "DATOS_INSUFICIENTES")
            return new(false, true, visible,
                "La propuesta todavía tiene datos o comprobaciones pendientes. Revisá el detalle y reintentá la lectura del Excel.");

        return new(true, true, visible,
            "La propuesta está lista. Revisala y pulsá Crear informe para aprobarla.");
    }
}
