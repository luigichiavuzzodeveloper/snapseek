using Snapseek.Core.Search;
using Snapseek.Core.Text;

namespace Snapseek.Tests;

public class TextTests
{
    [Theory]
    [InlineData("Café", "cafe")]
    [InlineData("ÀÉÎÕÜ", "aeiou")]
    [InlineData("Ærøskøbing", "æroskobing")]
    [InlineData("Łódź", "lodz")]
    [InlineData("Straße", "straße")]
    [InlineData("ΆΈΉ", "αεη")]
    [InlineData("Йога", "йога")]
    [InlineData("報告", "報告")]
    [InlineData("🎉A", "🎉a")]
    public void FoldingLowercasesAndStripsAccentsKeepingLength(string input, string expected)
    {
        var folded = CharFolding.Fold(input);

        Assert.Equal(expected, folded);
        Assert.Equal(input.Length, folded.Length);
    }

    [Theory]
    [InlineData("myFile", 2, true)]
    [InlineData("HTTPServer", 4, true)]
    [InlineData("HTTPServer", 2, false)]
    [InlineData("v2Final", 1, true)]
    [InlineData("v2Final", 2, true)]
    [InlineData("a__b", 2, false)]
    [InlineData("a__b", 3, true)]
    [InlineData("readme", 3, false)]
    [InlineData("x", 0, true)]
    public void DetectsWordStarts(string name, int index, bool expected)
    {
        Assert.Equal(expected, WordBoundaries.IsWordStart(name, index));
    }

    [Fact]
    public void QueryTokensAreFoldedDedupedAndLongestFirst()
    {
        var query = SearchQuery.Parse("  Ab  RÉPORT ab  ");

        Assert.Equal(new[] { "report", "ab" }, query.Tokens);
        Assert.False(query.PreferDirectories);
    }

    [Theory]
    [InlineData(@"docs\")]
    [InlineData("docs/")]
    [InlineData(@"my docs\ ")]
    public void TrailingSeparatorPrefersDirectories(string text)
    {
        var query = SearchQuery.Parse(text);

        Assert.True(query.PreferDirectories);
        Assert.DoesNotContain(query.Tokens, t => t.EndsWith('\\') || t.EndsWith('/'));
    }

    [Fact]
    public void BlankQueryIsEmpty()
    {
        Assert.True(SearchQuery.Parse(null).IsEmpty);
        Assert.True(SearchQuery.Parse(@" \ ").IsEmpty);
    }
}
