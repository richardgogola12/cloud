using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CloudWin;

internal static class Native
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    public const int VK_SNAPSHOT = 0x2C, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_SHIFT = 0x10, VK_S = 0x53;
    public const int SW_RESTORE = 9;

    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("shell32.dll")] public static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    public static readonly Guid FOLDERID_Screenshots = new("b7bede81-df94-4682-a7d8-57a52620b86f");

    public static string KnownFolder(Guid id)
    {
        try
        {
            if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) == 0)
            {
                var s = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                return s;
            }
        }
        catch { }
        return null;
    }

    /// <summary>Prenesie okno do popredia (Windows inak iba bliká na paneli úloh).</summary>
    public static void BringToFront(Form f)
    {
        if (!f.Visible) f.Show();
        if (f.WindowState == FormWindowState.Minimized) ShowWindow(f.Handle, SW_RESTORE);
        var top = f.TopMost;
        f.TopMost = true;
        f.Activate();
        SetForegroundWindow(f.Handle);
        f.TopMost = top;
    }
}

/// <summary>
/// Zachytáva screenshoty: obrázok v schránke po PrtScn / Win+Shift+S / z nástroja na výstrižky
/// a nové súbory v zložke Obrázky\Snímky obrazovky (Win+PrtScn). Výsledok pošle ako PNG.
/// </summary>
public sealed class ScreenshotWatcher : NativeWindow, IDisposable
{
    private static readonly string[] SnipApps = { "screenclippinghost", "snippingtool", "sharex", "greenshot", "lightshot", "flameshot", "screensketch", "snagit32", "snagiteditor", "picpick" };
    private readonly Native.LowLevelKeyboardProc _proc;
    private IntPtr _hook;
    private FileSystemWatcher _folder;
    private long _lastKey, _lastShot, _ignoreUntil;
    private string _lastHash;
    /// <summary>odtlačok obrázka, ktorý je (bol) v schránke – rovnaký obrázok sa nezachytí znova</summary>
    private string _clipHash;

    /// <summary>PNG bajty a návrh názvu.</summary>
    public event Action<byte[], string> Captured;

    // Po PrtScn / Win+Shift+S a po každej zmene schránky ju chvíľu kontrolujeme aj opakovane: nástroj na výstrižky
    // vloží obrázok až po výbere oblasti a schránku môže mať pri prvej správe ešte otvorenú (čítanie by zlyhalo).
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 350 };
    private long _pollUntil;
    private uint _seenSeq;

    public ScreenshotWatcher()
    {
        _proc = HookProc;
        _poll.Tick += (_, _) =>
        {
            if (AppInfo.Now > _pollUntil) { _poll.Stop(); return; }
            if (Native.GetClipboardSequenceNumber() != _seenSeq || _readFailed) Check("kontrola");
        };
        CreateHandle(new CreateParams { Caption = "Cloud screenshot watcher", Parent = new IntPtr(-3) /* HWND_MESSAGE */ });
    }

    public void Apply()
    {
        var on = Settings.S.ShotsEnabled;
        if (on)
        {
            // obrázok, ktorý už v schránke je, nie je nový screenshot
            if (_clipHash == null) { try { var cur = ClipboardPng(); _clipHash = cur != null ? Hash(cur) : ""; } catch { _clipHash = ""; } }
            Native.AddClipboardFormatListener(Handle);
            if (_hook == IntPtr.Zero) _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        }
        else
        {
            Native.RemoveClipboardFormatListener(Handle);
            if (_hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        }
        _folder?.Dispose(); _folder = null;
        if (on && Settings.S.ShotsFolder)
        {
            var dir = ScreenshotsFolder();
            try { if (dir != null) Directory.CreateDirectory(dir); } catch { }
            if (dir != null && Directory.Exists(dir))
            {
                _folder = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
                _folder.Created += OnFile;
                _folder.Renamed += (s, e) => OnFile(s, e);
                _folder.EnableRaisingEvents = true;
            }
        }
    }

    public static string ScreenshotsFolder() =>
        Native.KnownFolder(Native.FOLDERID_Screenshots) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    /// <summary>Ignorovať zmeny schránky, ktoré spravila sama aplikácia (Kopírovať z plátna).</summary>
    public void IgnoreClipboard(int ms = 1500) => _ignoreUntil = AppInfo.Now + ms;

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == Native.WM_KEYDOWN || wParam == Native.WM_SYSKEYDOWN))
        {
            int vk = Marshal.ReadInt32(lParam);
            if (vk == Native.VK_SNAPSHOT || (vk == Native.VK_S && Down(Native.VK_SHIFT) && (Down(Native.VK_LWIN) || Down(Native.VK_RWIN))))
            {
                _lastKey = AppInfo.Now;
                Watch(90_000);
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_CLIPBOARDUPDATE) { Watch(6000); Check("zmena schránky"); }
        base.WndProc(ref m);
    }

    /// <summary>Kontrolovať schránku ešte <paramref name="ms"/> milisekúnd.</summary>
    public void Watch(int ms)
    {
        _pollUntil = Math.Max(_pollUntil, AppInfo.Now + ms);
        if (!_poll.Enabled) _poll.Start();
    }

    /// <summary>Pre samotest: ako keby používateľ stlačil PrtScn.</summary>
    public void SimulateKey() { _lastKey = AppInfo.Now; Watch(90_000); }

    private bool _readFailed;
    private string _skipLogged;

    private void Check(string why)
    {
        try
        {
            if (!Settings.S.ShotsEnabled) return;
            var seq = Native.GetClipboardSequenceNumber();
            var png = ClipboardPng(out var busy);
            _readFailed = busy;
            if (busy) return; // schránku má otvorenú iný program – skúsime pri ďalšej kontrole
            _seenSeq = seq;
            if (png == null) return;
            // Schránka hlási zmenu aj vtedy, keď v nej ostal starý obrázok (napr. Win+Shift+S pri spustení výstrižku
            // alebo iný program pridá text) – vtedy by sa otvoril predošlý screenshot. Rovnaký obrázok preto preskočíme.
            var hash = Hash(png);
            if (hash == _clipHash) return;
            if (AppInfo.Now < _ignoreUntil) { _clipHash = hash; return; } // obrázok, ktorý skopírovala sama aplikácia
            var snip = FromSnipApp();
            bool shot = Settings.S.ShotsMode == 1 || AppInfo.Now - _lastKey < 120_000 || snip;
            if (!shot)
            {
                if (_skipLogged != hash) Log.Info("Obrázok v schránke nie je screenshot (nebolo stlačené PrtScn ani Win+Shift+S) – v Predvoľbách môžeš zapnúť „Každý obrázok v schránke“.");
                _skipLogged = hash;
                _clipHash = hash;
                return;
            }
            _clipHash = hash;
            _lastKey = 0;
            _pollUntil = 0;
            Log.Info($"Screenshot zo schránky ({why}{(snip ? ", nástroj na výstrižky" : "")})");
            Emit(png, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"));
        }
        catch (Exception ex) { Log.Error("Schránka: " + ex.Message); }
    }

    private static string Hash(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(b));

    private static bool FromSnipApp()
    {
        try
        {
            var owner = Native.GetClipboardOwner();
            if (owner == IntPtr.Zero) return false;
            Native.GetWindowThreadProcessId(owner, out var pid);
            var name = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
            return SnipApps.Any(name.Contains);
        }
        catch { return false; }
    }

    /// <summary>Obrázok zo schránky ako PNG (formát PNG zachová priehľadnosť, inak bitmapa).</summary>
    public static byte[] ClipboardPng() => ClipboardPng(out _);

    public static byte[] ClipboardPng(out bool busy)
    {
        busy = false;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null) return null;
                if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream ms && ms.Length > 0) return ms.ToArray();
                if (!data.GetDataPresent(DataFormats.Bitmap) && !data.GetDataPresent(DataFormats.Dib)) return null;
                using var img = Clipboard.GetImage();
                if (img == null) { busy = true; return null; } // ohlásený, ale ešte nevložený obrázok
                using var o = new MemoryStream();
                img.Save(o, ImageFormat.Png);
                return o.ToArray();
            }
            catch (ExternalException) { Thread.Sleep(30); } // schránku má práve otvorenú iný program
        }
        busy = true;
        return null;
    }

    private void OnFile(object sender, FileSystemEventArgs e)
    {
        var ext = Path.GetExtension(e.FullPath).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg")) return;
        Task.Run(async () =>
        {
            // Win11 nástroj na výstrižky ukladá súbor aj do schránky – rovnakú snímku neotvárame dvakrát
            await Task.Delay(800);
            if (AppInfo.Now - _lastShot < 4000) return;
            byte[] bytes = null;
            for (int i = 0; i < 20 && bytes == null; i++)
            {
                try { bytes = await File.ReadAllBytesAsync(e.FullPath); }
                catch (IOException) { await Task.Delay(250); }
                catch { return; }
            }
            if (bytes == null || bytes.Length == 0) return;
            if (ext != ".png")
            {
                using var img = Image.FromStream(new MemoryStream(bytes));
                using var o = new MemoryStream();
                img.Save(o, ImageFormat.Png);
                bytes = o.ToArray();
            }
            Log.Info("Screenshot zo zložky: " + Path.GetFileName(e.FullPath));
            Emit(bytes, Path.GetFileNameWithoutExtension(e.FullPath));
        });
    }

    private void Emit(byte[] png, string name)
    {
        var hash = Hash(png);
        if (hash == _lastHash && AppInfo.Now - _lastShot < 10_000) return;
        _lastHash = hash;
        _lastShot = AppInfo.Now;
        try { Captured?.Invoke(png, name); } catch (Exception ex) { Log.Error("Screenshot: " + ex.Message); }
    }

    public void Dispose()
    {
        _poll.Stop(); _poll.Dispose();
        try { Native.RemoveClipboardFormatListener(Handle); } catch { }
        if (_hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        _folder?.Dispose();
        DestroyHandle();
    }
}
