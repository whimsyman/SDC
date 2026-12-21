using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace Deckshift.Desktop;

public sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();
    private readonly Gdi.Icon _art;
    private bool _shown;
    public Tray(string name, Action open, Action exit, params (string Name, Action Click)[] actions)
    {
        _art = Gdi.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? Gdi.SystemIcons.Application;
        _icon = new Forms.NotifyIcon { Text = name, Icon = _art, Visible = true, ContextMenuStrip = _menu };
        _icon.MouseClick += (_, args) => { if (args.Button == Forms.MouseButtons.Left) open(); };
        _menu.ShowImageMargin = false;
        _menu.Items.Add("Open " + name, null, (_, _) => open());
        foreach (var (label, click) in actions) _menu.Items.Add(label, null, (_, _) => click());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Exit " + name, null, (_, _) => exit());
    }

    public void Update(string text) => _icon.Text = text.Length > 63 ? text[..62] + "…" : text;
    public void Notify(string title, string detail) => _icon.ShowBalloonTip(3000, title, detail, Forms.ToolTipIcon.Info);
    public void Hidden(string name)
    {
        if (_shown) return;
        _shown = true;
        Notify(name, "Still running in the system tray. Right-click the icon to exit.");
    }
    public void Dispose()
    {
        _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _art.Dispose();
    }
}
