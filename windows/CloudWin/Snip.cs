using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CloudWin;

/// <summary>Globálna klávesová skratka (RegisterHotKey) pre výrez obrazovky.</summary>
public sealed class Hotkey : NativeWindow, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mod, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int WM_HOTKEY = 0x0312, ID = 0xC10D;
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
    private bool _on;
    public event Action Pressed;
    /// <summary>skratka, ktorá sa nepodarila zaregistrovať (používa ju iný program), inak null</summary>
    public string Error { get; private set; }

    /// <summary>Ponúkané skratky (text v nastaveniach = to, čo vidí používateľ).</summary>
    public static readonly string[] Options = { "Ctrl+Shift+X", "Ctrl+Alt+X", "Ctrl+Shift+Q", "Ctrl+Alt+S", "PrtScn", "" };

    public Hotkey() => CreateHandle(new CreateParams { Caption = "Cloud hotkey" });

    public void Apply(string combo)
    {
        if (_on) { UnregisterHotKey(Handle, ID); _on = false; }
        Error = null;
        if (string.IsNullOrWhiteSpace(combo)) return;
        uint mod = MOD_NOREPEAT, vk = 0;
        foreach (var part in combo.Split('+'))
        {
            switch (part.Trim().ToLowerInvariant())
            {
                case "ctrl": mod |= MOD_CONTROL; break;
                case "shift": mod |= MOD_SHIFT; break;
                case "alt": mod |= MOD_ALT; break;
                case "win": mod |= MOD_WIN; break;
                case "prtscn": vk = 0x2C; break;
                default: if (part.Trim().Length == 1) vk = char.ToUpperInvariant(part.Trim()[0]); break;
            }
        }
        if (vk == 0) return;
        _on = RegisterHotKey(Handle, ID, mod, vk);
        if (!_on)
        {
            Error = combo;
            Log.Error($"Skratku {combo} používa iný program (alebo Windows) – vyber inú v Predvoľbách → Screenshoty.");
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam == ID) { try { Pressed?.Invoke(); } catch (Exception ex) { Log.Error("Skratka: " + ex.Message); } }
        base.WndProc(ref m);
    }

    public void Dispose() { if (_on) UnregisterHotKey(Handle, ID); _on = false; DestroyHandle(); }
}

/// <summary>
/// Výrez obrazovky: odfotí všetky monitory, na každom zobrazí stmavený obraz a používateľ myšou vyberie oblasť.
/// Klik bez ťahania = celý monitor, Esc alebo pravé tlačidlo = zrušiť. Výsledok ide rovno na plátno.
/// </summary>
public static class Snip
{
    private static bool _active;
    public static bool Active => _active;
    private static List<SnipForm> _open = new();

    /// <summary>Samotest: ako keby používateľ vybral oblasť <paramref name="r"/> na prvom monitore.</summary>
    internal static bool TestSelect(Rectangle r)
    {
        var f = _open.FirstOrDefault(x => !x.IsDisposed);
        if (f == null) return false;
        f.Pick(r);
        return true;
    }

    public static void Start(Action<byte[]> done)
    {
        if (_active) return;
        _active = true;
        var forms = new List<SnipForm>();
        void finish(Bitmap result)
        {
            if (!_active) return;
            _active = false;
            foreach (var f in forms) { if (!f.IsDisposed) f.Close(); }
            if (result == null) { done(null); return; }
            using (result)
            using (var ms = new MemoryStream())
            {
                result.Save(ms, ImageFormat.Png);
                done(ms.ToArray());
            }
        }
        try
        {
            foreach (var sc in Screen.AllScreens)
            {
                var b = sc.Bounds;
                var bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size, CopyPixelOperation.SourceCopy);
                forms.Add(new SnipForm(b, bmp, finish));
            }
            _open = forms;
            foreach (var f in forms) f.Show();
            forms.FirstOrDefault(f => f.Bounds.Contains(Cursor.Position))?.Activate();
        }
        catch (Exception ex)
        {
            Log.Error("Výrez obrazovky: " + ex.Message);
            finish(null);
        }
    }

    private sealed class SnipForm : Form
    {
        private readonly Bitmap _shot;
        private readonly Action<Bitmap> _done;
        private Point _start, _end;
        private bool _drag;
        private static readonly Font HintFont = new("Segoe UI", 10f);

        public SnipForm(Rectangle bounds, Bitmap shot, Action<Bitmap> done)
        {
            _shot = shot; _done = done;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = bounds;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) _done(null); };
            MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) { _done(null); return; }
                if (e.Button != MouseButtons.Left) return;
                _drag = true; _start = _end = e.Location; Invalidate();
            };
            MouseMove += (_, e) => { if (_drag) { _end = e.Location; Invalidate(); } else Invalidate(new Rectangle(e.X - 200, e.Y - 60, 400, 120)); };
            MouseUp += (_, e) =>
            {
                if (!_drag || e.Button != MouseButtons.Left) return;
                _drag = false; _end = e.Location;
                var r = Sel();
                // klik bez ťahania = celý monitor
                if (r.Width < 4 || r.Height < 4) r = new Rectangle(Point.Empty, _shot.Size);
                _done(_shot.Clone(r, PixelFormat.Format32bppArgb));
            };
            FormClosed += (_, _) => _shot.Dispose();
        }

        internal void Pick(Rectangle r)
        {
            r.Intersect(new Rectangle(Point.Empty, _shot.Size));
            _done(_shot.Clone(r, PixelFormat.Format32bppArgb));
        }

        private Rectangle Sel()
        {
            var r = Rectangle.FromLTRB(Math.Min(_start.X, _end.X), Math.Min(_start.Y, _end.Y), Math.Max(_start.X, _end.X), Math.Max(_start.Y, _end.Y));
            r.Intersect(new Rectangle(Point.Empty, _shot.Size));
            return r;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.DrawImageUnscaled(_shot, 0, 0);
            using var dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0));
            var r = _drag ? Sel() : Rectangle.Empty;
            if (r.Width > 0 && r.Height > 0)
            {
                using var reg = new Region(ClientRectangle);
                reg.Exclude(r);
                g.FillRegion(dim, reg);
                using var pen = new Pen(Color.FromArgb(26, 115, 232), 2);
                g.DrawRectangle(pen, r);
                var txt = $"{r.Width} × {r.Height}";
                var sz = g.MeasureString(txt, HintFont);
                var lp = new PointF(r.Left, r.Bottom + 6 + sz.Height > Height ? r.Top - sz.Height - 8 : r.Bottom + 6);
                using var bg = new SolidBrush(Color.FromArgb(200, 32, 33, 36));
                g.FillRectangle(bg, lp.X, lp.Y, sz.Width + 10, sz.Height + 4);
                g.DrawString(txt, HintFont, Brushes.White, lp.X + 5, lp.Y + 2);
            }
            else
            {
                g.FillRectangle(dim, ClientRectangle);
                var p = PointToClient(Cursor.Position);
                if (ClientRectangle.Contains(p))
                {
                    const string hint = "Vyber oblasť ťahaním myšou · klik = celá obrazovka · Esc = zrušiť";
                    var sz = g.MeasureString(hint, HintFont);
                    using var bg = new SolidBrush(Color.FromArgb(220, 32, 33, 36));
                    var x = Math.Min(p.X + 16, Width - sz.Width - 16); var y = Math.Min(p.Y + 20, Height - sz.Height - 12);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillRectangle(bg, x - 8, y - 4, sz.Width + 16, sz.Height + 8);
                    g.DrawString(hint, HintFont, Brushes.White, x, y);
                }
            }
        }
    }
}
