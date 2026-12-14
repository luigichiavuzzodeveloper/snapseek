using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Snapseek.App.Services;

/// <summary>
/// Short UI animations (all at most 150 ms). Disabled when Windows "Animation effects" is off
/// (Settings > Accessibility > Visual effects), which is what SystemParameters.ClientAreaAnimation reports.
/// </summary>
internal static class Motion
{
    private static readonly TimeSpan AppearDuration = TimeSpan.FromMilliseconds(130);
    private static readonly TimeSpan RowDuration = TimeSpan.FromMilliseconds(90);
    private static readonly TimeSpan RowStagger = TimeSpan.FromMilliseconds(8);
    private const int MaxStaggeredRows = 8;
    private static readonly IEasingFunction EaseOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    /// <summary>Window entrance: fade in while scaling from 97% to 100%.</summary>
    public static void Appear(UIElement element, ScaleTransform scale)
    {
        if (!Enabled)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            element.Opacity = 1;
            scale.ScaleX = scale.ScaleY = 1;
            return;
        }

        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, AppearDuration) { EasingFunction = EaseOut });
        var grow = new DoubleAnimation(0.97, 1, AppearDuration) { EasingFunction = EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    /// <summary>Rows that were not in the previous result list slide in one after another.</summary>
    public static void StaggerRows(ListBox list, ISet<int> newRows)
    {
        if (!Enabled || newRows.Count == 0)
        {
            return;
        }

        var order = 0;
        for (var i = 0; i < Math.Min(list.Items.Count, MaxStaggeredRows); i++)
        {
            if (!newRows.Contains(i) || list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row)
            {
                continue;
            }

            var begin = TimeSpan.FromTicks(RowStagger.Ticks * order++);
            var shift = new TranslateTransform(0, 6);
            row.RenderTransform = shift;
            row.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, RowDuration) { BeginTime = begin, EasingFunction = EaseOut });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, RowDuration) { BeginTime = begin, EasingFunction = EaseOut });
        }
    }

    private static IEasingFunction Freeze(CubicEase ease)
    {
        ease.Freeze();
        return ease;
    }
}
