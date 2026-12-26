using System.Text.RegularExpressions;

namespace PowerBI.IA.Services;

/// <summary>Recognizes literal helper tables, without permitting executable M expressions.</summary>
public static class DesktopSourcePolicy
{
    private const string Identifier = "(?:[A-Za-z_][A-Za-z0-9_]*|#\"(?:[^\"]|\"\")*\")";
    private const string Scalar = "(?:\"(?:[^\"]|\"\")*\"|[-+]?(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)(?:[eE][-+]?[0-9]+)?|null|true|false)";
    private const string Field = Identifier + @"\s*=\s*(?:nullable\s+)?(?:text|number|logical|any|Int64\.Type|Int32\.Type|Double\.Type|Currency\.Type)";
    private const string Columns = @"\[\s*" + Field + @"(?:\s*,\s*" + Field + @")*\s*\]";
    private const string Row = @"\{\s*(?:" + Scalar + @"(?:\s*,\s*" + Scalar + @")*)?\s*\}";
    private const string Rows = @"\{\s*(?:" + Row + @"(?:\s*,\s*" + Row + @")*)?\s*\}";
    public const string InlineTablePattern = @"\A\s*#table\s*\(\s*type\s+table\s*" + Columns + @"\s*,\s*" + Rows + @"\s*\)\s*\z";
    public static bool IsInlineTable(string expression) => Regex.IsMatch(expression, InlineTablePattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
}
