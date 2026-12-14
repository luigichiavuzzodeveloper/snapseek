namespace Snapseek.Core.Text;

/// <summary>Detects where "words" start inside a file name: after separators, camelCase humps, digit runs.</summary>
public static class WordBoundaries
{
    public static bool IsSeparator(char c) => c switch
    {
        ' ' or '_' or '-' or '.' or '(' or ')' or '[' or ']' or '{' or '}' or ',' or '+' or '&'
            or '\'' or '!' or '@' or '#' or '~' or '=' or ';' or '$' or '%' => true,
        _ => false,
    };

    /// <param name="original">The original (not folded) name, needed for camelCase detection.</param>
    public static bool IsWordStart(ReadOnlySpan<char> original, int index)
    {
        if (index <= 0)
        {
            return true;
        }

        if (index >= original.Length)
        {
            return false;
        }

        var previous = original[index - 1];
        var current = original[index];
        if (IsSeparator(previous))
        {
            return !IsSeparator(current);
        }

        // camelCase: "myFile" -> "File"
        if (char.IsLower(previous) && char.IsUpper(current))
        {
            return true;
        }

        // Acronym followed by a word: "HTTPServer" -> "Server"
        if (char.IsUpper(previous) && char.IsUpper(current)
            && index + 1 < original.Length && char.IsLower(original[index + 1]))
        {
            return true;
        }

        // Letter/digit boundary: "report2024" -> "2024", "v2Final" -> "Final"
        if (char.IsLetter(previous) && char.IsDigit(current))
        {
            return true;
        }

        return char.IsDigit(previous) && char.IsLetter(current);
    }
}
