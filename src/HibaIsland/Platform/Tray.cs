using System.Drawing;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace HibaIsland.Platform;

internal sealed class Tray : IDisposable
{
    private readonly Forms.ContextMenuStrip _menu = new();
    private readonly Forms.NotifyIcon _icon;
    private readonly Icon _art;
    private readonly Forms.ToolStripItem _visibility;

    public Tray(Action toggle, Action hide, IslandEvents events, Action exit, PowerTimer power)
    {
        _menu.Items.Add("Развернуть / свернуть", null, (_, _) => toggle());
        _menu.Items.Add("Показать демособытие", null, (_, _) => events.Post(Notice.Example));
        _menu.Items.Add("Настройки и блоки…", null, (_, _) => events.Edit());
        var cancel = _menu.Items.Add("Отменить таймер питания", null, (_, _) => power.Cancel());
        _menu.Opening += (_, _) =>
        {
            cancel.Visible = power.Scheduled != null;
            if (power.Scheduled != null)
                cancel.Text = $"Отменить таймер · {power.Scheduled.Title} через {Math.Ceiling(power.Remaining.TotalMinutes)} мин";
        };
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _visibility = _menu.Items.Add("Скрыть панель", null, (_, _) => hide());
        _menu.Items.Add("Выход", null, (_, _) => exit());
        _art = CreateIcon();
        _icon = new Forms.NotifyIcon { Icon = _art, Text = "HIBA Island  •  V0.2.1 Notch Mode", ContextMenuStrip = _menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) hide(); };
    }

    public void SetHidden(bool hidden) => _visibility.Text = hidden ? "Показать панель" : "Скрыть панель";

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    private static Icon CreateIcon()
    {
        using var image = new Bitmap(64, 64);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(System.Drawing.Color.FromArgb(24, 42, 59));
        g.FillEllipse(bg, 0, 0, 64, 64);
        using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(149, 238, 199), 5);
        pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
        int[] heights = [4, 12, 19, 9, 5];
        for (int i = 0; i < heights.Length; i++)
            g.DrawLine(pen, 12 + i * 10, 32 - heights[i], 12 + i * 10, 32 + heights[i]);
        var handle = image.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _art.Dispose();
    }
}
