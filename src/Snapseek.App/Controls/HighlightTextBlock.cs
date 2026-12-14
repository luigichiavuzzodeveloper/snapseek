using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Snapseek.App.ViewModels;

namespace Snapseek.App.Controls;

/// <summary>TextBlock that renders <see cref="TextSegment"/>s, painting matched runs with <see cref="HighlightBrush"/>.</summary>
public sealed class HighlightTextBlock : TextBlock
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<TextSegment>), typeof(HighlightTextBlock),
        new PropertyMetadata(null, (d, _) => ((HighlightTextBlock)d).Rebuild()));

    public static readonly DependencyProperty HighlightBrushProperty = DependencyProperty.Register(
        nameof(HighlightBrush), typeof(Brush), typeof(HighlightTextBlock),
        new PropertyMetadata(Brushes.Aqua, (d, _) => ((HighlightTextBlock)d).Rebuild()));

    public IReadOnlyList<TextSegment>? Segments
    {
        get => (IReadOnlyList<TextSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public Brush HighlightBrush
    {
        get => (Brush)GetValue(HighlightBrushProperty);
        set => SetValue(HighlightBrushProperty, value);
    }

    private void Rebuild()
    {
        Inlines.Clear();
        if (Segments is null)
        {
            return;
        }

        foreach (var segment in Segments)
        {
            var run = new Run(segment.Text);
            if (segment.IsMatch)
            {
                run.Foreground = HighlightBrush;
                run.FontWeight = FontWeights.SemiBold;
            }

            Inlines.Add(run);
        }
    }
}
