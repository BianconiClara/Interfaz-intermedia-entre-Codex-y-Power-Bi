using System.Globalization;
using System.Text;

namespace PowerBI.IA.Services;

public static class ClientNames
{
    public static string Normalize(string name) => string.Join(" ", new string(name.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
        .Normalize(NormalizationForm.FormC).ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string? Match(string name, IEnumerable<string> names) => names.FirstOrDefault(n => Normalize(n) == Normalize(name));

    public static IReadOnlyList<string> Suggestions(string name, IEnumerable<string> names)
    {
        var key = Normalize(name);
        if (key.Length < 2) return [];
        return names.DistinctBy(Normalize).Where(n =>
        {
            var candidate = Normalize(n);
            if (candidate == key) return false;
            if (candidate.Contains(key, StringComparison.Ordinal) || key.Contains(candidate, StringComparison.Ordinal)) return true;
            if (Math.Abs(candidate.Length - key.Length) > 2) return false;
            var previous = Enumerable.Range(0, candidate.Length + 1).ToArray();
            for (int i = 1; i <= key.Length; i++)
            {
                var next = new int[candidate.Length + 1]; next[0] = i;
                for (int j = 1; j <= candidate.Length; j++) next[j] = Math.Min(Math.Min(next[j - 1] + 1, previous[j] + 1), previous[j - 1] + (key[i - 1] == candidate[j - 1] ? 0 : 1));
                previous = next;
            }
            return previous[^1] <= (key.Length < 5 ? 1 : 2);
        }).Take(4).ToArray();
    }
}
