using Snapseek.App.Resources;
using Forms = System.Windows.Forms;

namespace Snapseek.App.Services;

/// <summary>Notification-area icon with the app menu (System.Windows.Forms.NotifyIcon, see DECISIONS.md D2).</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(System.Drawing.Icon icon, Action open, Action settings, Action rebuild, Action openLogs, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem(Strings.TrayOpen, null, (_, _) => open());
        openItem.Font = new System.Drawing.Font(openItem.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add(openItem);
        menu.Items.Add(new Forms.ToolStripMenuItem(Strings.TraySettings, null, (_, _) => settings()));
        menu.Items.Add(new Forms.ToolStripMenuItem(Strings.TrayRebuild, null, (_, _) => rebuild()));
        menu.Items.Add(new Forms.ToolStripMenuItem(Strings.TrayOpenLogs, null, (_, _) => openLogs()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem(Strings.TrayExit, null, (_, _) => exit()));

        _icon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "Snapseek",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                open();
            }
        };
    }

    public void SetToolTip(string text)
    {
        // NotifyIcon.Text is limited to 127 characters.
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    public void ShowNotification(string title, string text, bool warning = false)
    {
        _icon.ShowBalloonTip(5000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
