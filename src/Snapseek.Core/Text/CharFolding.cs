using System.Globalization;
using System.Text;

namespace Snapseek.Core.Text;

/// <summary>
/// Length-preserving case and accent folding: every UTF-16 code unit maps to exactly one code unit,
/// so match positions in folded text are valid positions in the original text.
/// </summary>
public static class CharFolding
{
    private static readonly char[] Table = BuildTable();

    public static char Fold(char c) => Table[c];

    public static void Fold(ReadOnlySpan<char> source, Span<char> destination)
    {
        if (destination.Length < source.Length)
        {
            throw new ArgumentException("Destination is shorter than source.", nameof(destination));
        }

        var table = Table;
        for (var i = 0; i < source.Length; i++)
        {
            destination[i] = table[source[i]];
        }
    }

    public static string Fold(string text)
    {
        return string.Create(text.Length, text, static (span, s) => Fold(s.AsSpan(), span));
    }

    private static char[] BuildTable()
    {
        var table = new char[char.MaxValue + 1];
        for (var i = 0; i <= char.MaxValue; i++)
        {
            var c = (char)i;
            table[i] = char.IsSurrogate(c) ? c : char.ToLowerInvariant(c);
        }

        // Strip diacritics where the decomposition is "base letter + combining marks".
        // Limited to Latin and Greek blocks: decomposing e.g. Cyrillic "й" would change meaning.
        FoldRange(table, 0x00C0, 0x024F);
        FoldRange(table, 0x0370, 0x03FF);
        FoldRange(table, 0x1E00, 0x1FFF);

        // Letters that have no canonical decomposition but are commonly typed without the stroke.
        Map(table, 'ø', 'o'); Map(table, 'Ø', 'o');
        Map(table, 'ł', 'l'); Map(table, 'Ł', 'l');
        Map(table, 'đ', 'd'); Map(table, 'Đ', 'd');
        Map(table, 'ħ', 'h'); Map(table, 'Ħ', 'h');
        Map(table, 'ŧ', 't'); Map(table, 'Ŧ', 't');
        return table;
    }

    private static void FoldRange(char[] table, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            var lower = table[i];
            var decomposed = lower.ToString().Normalize(NormalizationForm.FormD);
            if (decomposed.Length < 2 || IsMark(decomposed[0]))
            {
                continue;
            }

            var allMarks = true;
            for (var k = 1; k < decomposed.Length; k++)
            {
                allMarks &= IsMark(decomposed[k]);
            }

            if (allMarks)
            {
                table[i] = char.ToLowerInvariant(decomposed[0]);
            }
        }
    }

    private static bool IsMark(char c) => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;

    private static void Map(char[] table, char from, char to) => table[from] = to;
}
