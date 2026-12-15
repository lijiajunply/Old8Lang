using System.Text.RegularExpressions;

namespace Old8Lang.Ide.Core.Runner;

public sealed partial record RunDiagnostic(string FilePath, int Line, int Column, string Message)
{
    [GeneratedRegex(@"^\[Old8Lang\] (.+\.(?:old8|ol))\(([1-9]\d*):([1-9]\d*)\): (.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Location();

    public static RunDiagnostic? Parse(string line)
    {
        if (!line.StartsWith("[Old8Lang] ", StringComparison.Ordinal)) return null;
        var match = Location().Match(line);
        return match.Success && Path.IsPathFullyQualified(match.Groups[1].Value) &&
               int.TryParse(match.Groups[2].Value, out var row) &&
               int.TryParse(match.Groups[3].Value, out var column)
            ? new RunDiagnostic(match.Groups[1].Value, row, column, match.Groups[4].Value)
            : null;
    }
}
