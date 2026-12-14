using System.Windows;

namespace Snapseek.App.Services;

/// <summary>The application icon (Assets/app.ico, generated from assets/logo.svg) for the tray.</summary>
internal static class AppIcon
{
    public static System.Drawing.Icon Load()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resource is not null)
            {
                using var stream = resource.Stream;
                // Ask for the small size so the tray gets the hand-tuned 16/20/24 px images.
                return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
            }
        }
        catch (IOException)
        {
            // Not embedded (early builds): fall through to the stock icon.
        }

        return System.Drawing.SystemIcons.Application;
    }
}
