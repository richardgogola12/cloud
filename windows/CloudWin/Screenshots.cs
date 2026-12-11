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

    public ScreenshotWatcher()
    {
        _proc = HookProc;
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
            if (vk == Native.VK_SNAPSHOT) _lastKey = AppInfo.Now;
            else if (vk == Native.VK_S && Down(Native.VK_SHIFT) && (Down(Native.VK_LWIN) || Down(Native.VK_RWIN))) _lastKey = AppInfo.Now;
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_CLIPBOARDUPDATE) { try { OnClipboard(); } catch (Exception ex) { Log.Error("Schránka: " + ex.Message); } }
        base.WndProc(ref m);
    }

    private void OnClipboard()
    {
        if (!Settings.S.ShotsEnabled) return;
        var png = ClipboardPng();
        if (png == null) return;
        // Schránka hlási zmenu aj vtedy, keď v nej ostal starý obrázok (napr. Win+Shift+S pri spustení výstrižku
        // alebo iný program pridá text) – vtedy by sa otvoril predošlý screenshot. Rovnaký obrázok preto preskočíme.
        var hash = Hash(png);
        if (hash == _clipHash) return;
        _clipHash = hash;
        if (AppInfo.Now < _ignoreUntil) return; // obrázok, ktorý skopírovala sama aplikácia (Kopírovať z plátna)
        bool shot = Settings.S.ShotsMode == 1 || AppInfo.Now - _lastKey < 120_000 || FromSnipApp();
        if (!shot) return;
        _lastKey = 0;
        Emit(png, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"));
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
    public static byte[] ClipboardPng()
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null) return null;
                if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream ms) return ms.ToArray();
                if (!data.GetDataPresent(DataFormats.Bitmap) && !data.GetDataPresent(DataFormats.Dib)) return null;
                using var img = Clipboard.GetImage();
                if (img == null) return null;
                using var o = new MemoryStream();
                img.Save(o, ImageFormat.Png);
                return o.ToArray();
            }
            catch (ExternalException) { Thread.Sleep(60); } // schránku má práve otvorenú iný program
        }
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
        try { Native.RemoveClipboardFormatListener(Handle); } catch { }
        if (_hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        _folder?.Dispose();
        DestroyHandle();
    }
}
