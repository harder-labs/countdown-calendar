using System.Text;
using System.Text.RegularExpressions;

namespace DayDropCal.Core;

public static partial class RiddleAnswers
{
    [GeneratedRegex(@"[\p{P}\p{M}]")]
    private static partial Regex PunctuationAndMarks();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    public static string Normalize(string answer) => Whitespace().Replace(
        PunctuationAndMarks().Replace(answer.Normalize(NormalizationForm.FormD), "").Trim(), " ").ToUpperInvariant();

    public static bool Match(string expected, string answer)
    {
        var a = Normalize(expected);
        var b = Normalize(answer);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;

        // Allow a little spelling variation without turning short answers into guesses.
        var tolerance = a.Length < 4 ? 0 : a.Length < 8 ? 1 : 2;
        if (tolerance == 0 || Math.Abs(a.Length - b.Length) > tolerance) return false;

        // Restricted Damerau-Levenshtein distance: an adjacent transposition is one typo.
        // Both strings are bounded by the riddle definition/request validator (256 chars).
        var distance = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) distance[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) distance[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
        {
            distance[i, j] = Math.Min(Math.Min(distance[i - 1, j] + 1, distance[i, j - 1] + 1),
                distance[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                distance[i, j] = Math.Min(distance[i, j], distance[i - 2, j - 2] + 1);
        }
        return distance[a.Length, b.Length] <= tolerance;
    }
}
