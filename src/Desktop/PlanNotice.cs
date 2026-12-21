using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A short-lived, non-activating window for commands launched with show="hidden".
// No tray icon, WebView, notification registration or resident process.
internal sealed class PlanNotice : Form
{
    [DllImport("user32.dll",SetLastError=true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    private const int NoActivate = 0x08000000, ToolWindow = 0x80;
    private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
    private const string Title = "WTM · 主题方案执行失败";
    private readonly Timer timer = new() { Interval = 3500 };
    private readonly Font heading;
    private readonly string message;
    private readonly int pad, line;

    internal PlanNotice(string message, string? theme = null)
    {
        this.message = message;
        AccessibleName = Title + "。" + message + " 点击关闭";
        Text = Title;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        if (!SystemInformation.HighContrast)
        {
            try
            {
                var palettes = UiPalette.Read();
                var palette = theme != null && palettes.TryGetValue(theme, out var saved) ? saved : palettes[Wtm.Core.Manager.UiThemes[0]];
                BackColor = palette["popup"];
                ForeColor = palette["ink"];
            }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); }
        }
        Font = SystemFonts.MessageBoxFont;
        heading = new Font(Font, FontStyle.Bold);
        Cursor = Cursors.Hand;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = area.Location;
        using var screen = CreateGraphics();
        pad = Math.Max(10, (int)Math.Round(14 * screen.DpiX / 96));
        line = TextRenderer.MeasureText(screen, Title, heading).Height + pad / 2;
        int width = Math.Min(area.Width - 2 * pad, pad * 24);
        int body = TextRenderer.MeasureText(screen, message, Font, new Size(width - 2 * pad, 1000), Flags).Height;
        Size = new Size(width, pad * 2 + line + body);
        Location = new Point(area.Right - Width - pad, area.Bottom - Height - pad);
        timer.Tick += (_, _) => Close();
    }

    // Avoid Form.Show: the first ShowWindow command can be overridden by the
    // launching process. This window is painted directly and has no child controls.
    internal void ShowNotice()
    {
        const uint swpNoActivate = 0x10, swpShowWindow = 0x40;
        if (!SetWindowPos(Handle, new IntPtr(-1), Left, Top, Width, Height, swpNoActivate | swpShowWindow))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        timer.Start();
    }

    protected override void WndProc(ref Message m)
    {
        const int wmMouseActivate = 0x21, maNoActivate = 3, wmLButtonDown = 0x201;
        if (m.Msg == wmMouseActivate) { m.Result = new IntPtr(maNoActivate); return; }
        if (m.Msg == wmLButtonDown) { Close(); return; }
        base.WndProc(ref m);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= NoActivate | ToolWindow;
            return p;
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        ControlPaint.DrawBorder(g, ClientRectangle, SystemColors.ControlDark, ButtonBorderStyle.Solid);
        using var stripe = new SolidBrush(SystemInformation.HighContrast ? ForeColor : Color.FromArgb(179, 105, 51));
        g.FillRectangle(stripe, 0, 0, pad / 3, Height);
        TextRenderer.DrawText(g, Title, heading, new Rectangle(pad, pad, Width - 3 * pad, line), ForeColor, Flags);
        TextRenderer.DrawText(g, "×", heading, new Rectangle(Width - pad * 3, pad, pad * 2, line),
            ForeColor, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, message, Font, new Rectangle(pad, pad + line, Width - 2 * pad, Height - 2 * pad - line), ForeColor, Flags);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); heading?.Dispose(); }
        base.Dispose(disposing);
    }
}
