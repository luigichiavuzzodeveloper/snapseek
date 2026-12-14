using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Snapseek.App.Controls;

/// <summary>Single-line text that, when too long, keeps the start and the end: "C:\Users\…\Project\src".</summary>
public sealed class MiddleTrimTextBlock : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MiddleTrimTextBlock),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(MiddleTrimTextBlock), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(MiddleTrimTextBlock), new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(MiddleTrimTextBlock), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    /// <summary>The text actually drawn after the last render (exposed for tooltips and tests).</summary>
    public string DisplayedText { get; private set; } = string.Empty;

    protected override Size MeasureOverride(Size availableSize)
    {
        var full = Format(Text ?? string.Empty);
        var width = double.IsInfinity(availableSize.Width) ? full.WidthIncludingTrailingWhitespace : Math.Min(full.WidthIncludingTrailingWhitespace, availableSize.Width);
        return new Size(width, full.Height);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var text = Text ?? string.Empty;
        DisplayedText = MiddleEllipsis.Trim(text, RenderSize.Width, s => Format(s).WidthIncludingTrailingWhitespace);
        drawingContext.DrawText(Format(DisplayedText), new Point(0, 0));
    }

    private FormattedText Format(string text) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection, new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            FontSize, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}

/// <summary>Pure middle-ellipsis logic, independent of WPF rendering.</summary>
public static class MiddleEllipsis
{
    public const string Ellipsis = "…";

    /// <summary>
    /// Returns <paramref name="text"/> unchanged when it fits, otherwise the longest
    /// "head…tail" that fits, keeping about 40% of the visible characters at the start.
    /// </summary>
    public static string Trim(string text, double maxWidth, Func<string, double> measure)
    {
        if (text.Length == 0 || measure(text) <= maxWidth)
        {
            return text;
        }

        int low = 0, high = text.Length - 1;
        var best = Ellipsis;
        while (low <= high)
        {
            var keep = (low + high) / 2;
            var candidate = Compose(text, keep);
            if (measure(candidate) <= maxWidth)
            {
                best = candidate;
                low = keep + 1;
            }
            else
            {
                high = keep - 1;
            }
        }

        return best;
    }

    public static string Compose(string text, int keep)
    {
        keep = Math.Clamp(keep, 0, text.Length);
        var head = (int)Math.Ceiling(keep * 0.4);
        var tail = keep - head;
        return string.Concat(text.AsSpan(0, head), Ellipsis, text.AsSpan(text.Length - tail));
    }
}
