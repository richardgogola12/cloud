using System.Drawing.Imaging;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CloudWin;

/// <summary>Spoločné prostredie WebView2 (dáta v %LOCALAPPDATA%\Cloud\WebView2).</summary>
public static class Web
{
    public const string Host = "app.cloud";
    private static Task<CoreWebView2Environment> _env;
    public static Task<CoreWebView2Environment> Env => _env ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppInfo.DataDir, "WebView2"),
        new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--disable-features=msSmartScreenProtection" });

    public static bool RuntimeAvailable(out string version)
    {
        try { version = CoreWebView2Environment.GetAvailableBrowserVersionString(); return !string.IsNullOrEmpty(version); }
        catch { version = null; return false; }
    }

    /// <summary>Rozbalí súbory rozhrania (vložené v .exe) do %LOCALAPPDATA%\Cloud\ui\&lt;verzia&gt;.</summary>
    public static string UiDir()
    {
        var dir = Path.Combine(AppInfo.DataDir, "ui", AppInfo.Version);
        var asm = Assembly.GetExecutingAssembly();
        Directory.CreateDirectory(dir);
        foreach (var n in asm.GetManifestResourceNames().Where(n => n.StartsWith("ui/")))
        {
            var target = Path.Combine(dir, n["ui/".Length..]);
            using var s = asm.GetManifestResourceStream(n);
            if (File.Exists(target) && new FileInfo(target).Length == s.Length) continue;
            using var o = File.Create(target);
            s.CopyTo(o);
        }
        return dir;
    }

    public static void Apply(CoreWebView2 core)
    {
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("CLOUD_DEVTOOLS") == "1";
        core.ServerCertificateErrorDetected += (_, e) =>
        {
            try
            {
                var host = new Uri(e.RequestUri).Authority;
                using var c = e.ServerCertificate.ToX509Certificate2();
                if (Trust.IsTrusted(host, Trust.Thumb(c))) e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            }
            catch { }
        };
    }
}

/// <summary>Plátno na screenshoty: zachytená snímka sa hneď otvorí a dá sa označiť, orezať, rozmazať, skopírovať, uložiť alebo nahrať.</summary>
public class CanvasForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ScreenshotWatcher _watcher;
    private readonly List<(string data, string name)> _pending = new();
    private bool _ready;
    public bool AllowClose { get; set; }
    /// <summary>tlačidlo „Nový výrez“ na plátne</summary>
    public event Action SnipRequested;
    /// <summary>pre samotest – posledný výsledok z plátna</summary>
    public event Action<JsonElement> PageMessage;

    public CanvasForm(ScreenshotWatcher watcher)
    {
        _watcher = watcher;
        Text = "Cloud – plátno";
        Icon = AppInfo.Icon;
        StartPosition = FormStartPosition.CenterScreen;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        Size = new Size(Math.Min(1280, wa.Width * 9 / 10), Math.Min(820, wa.Height * 9 / 10));
        MinimumSize = new Size(640, 420);
        KeyPreview = true;
        Controls.Add(_web);
        Load += async (_, _) => await Init();
        FormClosing += (_, e) => { if (!AllowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
    }

    private async Task Init()
    {
        try
        {
            await _web.EnsureCoreWebView2Async(await Web.Env);
            var core = _web.CoreWebView2;
            Web.Apply(core);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Web.Host, Web.UiDir(), CoreWebView2HostResourceAccessKind.Deny);
            core.WebMessageReceived += OnMessage;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.Navigate("https://" + Web.Host + "/canvas.html");
        }
        catch (Exception ex)
        {
            Log.Error("Plátno: " + ex.Message);
            MessageBox.Show(this, "Plátno sa nedá otvoriť: " + ex.Message + "\n\nNainštaluj Microsoft Edge WebView2 Runtime.", "Cloud", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Pridá snímku na plátno (ak stránka ešte nie je načítaná, počká).</summary>
    public void AddImage(byte[] png, string name)
    {
        var data = "data:image/png;base64," + Convert.ToBase64String(png);
        if (_ready) Send(new { type = "image", data, name });
        else _pending.Add((data, name));
        if (!IsHandleCreated) CreateControl();
    }

    /// <summary>Zobrazí plátno; <paramref name="newest"/> = prepnúť na najnovšiu snímku.</summary>
    public void ShowFront(bool newest = false)
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Native.BringToFront(this);
        // stránka sa v skrytom okne neprekresľuje – po zobrazení ju vyzveme, nech prepočíta veľkosť a prekreslí
        _ = RefreshPage(newest);
    }

    private async Task RefreshPage(bool newest)
    {
        if (_web.CoreWebView2 == null) return;
        await Task.Delay(60);
        Send(new { type = "shown", newest });
        await Task.Delay(300);
        Send(new { type = "shown", newest = false });
    }

    private TaskCompletionSource<string> _pw;
    /// <summary>Heslo k zamknutej zložke – okienko priamo na plátne (null = zrušené).</summary>
    private Task<string> AskPassword(long shotId, string folderName, string err)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(() =>
        {
            _pw?.TrySetResult(null);
            _pw = tcs;
            if (!Visible) ShowFront();
            Send(new { type = "locked", id = shotId, name = folderName, err = err ?? "" });
        });
        return tcs.Task;
    }

    private void Send(object o)
    {
        try { _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(o)); } catch (Exception ex) { Log.Error("Plátno: " + ex.Message); }
    }

    /// <summary>Snímka obsahu WebView2 (PNG) – pre samotest a príručku.</summary>
    public async Task<byte[]> CapturePng()
    {
        if (_web.CoreWebView2 == null) return null;
        using var ms = new MemoryStream();
        await _web.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }

    public Task<string> Eval(string js) => _web.CoreWebView2.ExecuteScriptAsync(js);

    private async void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(e.WebMessageAsJson).RootElement.Clone(); } catch { return; }
        try { PageMessage?.Invoke(m); } catch { }
        var type = m.Str("type");
        var id = m.Long("id");
        try
        {
            switch (type)
            {
                case "ready":
                    _ready = true;
                    foreach (var (d, n) in _pending) Send(new { type = "image", data = d, name = n });
                    _pending.Clear();
                    await SendFolders();
                    break;
                case "snip":
                    SnipRequested?.Invoke();
                    break;
                case "unlockpw":
                    { var p = _pw; _pw = null; p?.TrySetResult(m.Bool("cancel") ? null : m.Str("password")); }
                    break;
                case "folder":
                    Settings.S.ShotsUploadFolder = (int)m.Long("folder");
                    Settings.Save();
                    break;
                case "copy":
                    {
                        var png = Decode(m.Str("data"));
                        _watcher?.IgnoreClipboard();
                        SetClipboardPng(png);
                        Result(id, "copy", true, "Skopírované do schránky");
                        break;
                    }
                case "save":
                    {
                        var png = Decode(m.Str("data"));
                        using var dlg = new SaveFileDialog
                        {
                            FileName = m.Str("name", "screenshot.png"),
                            Filter = "Obrázok PNG (*.png)|*.png|Obrázok JPG (*.jpg)|*.jpg",
                            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                        };
                        if (dlg.ShowDialog(this) != DialogResult.OK) { Result(id, "save", true, null); break; }
                        if (dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || dlg.FileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                        {
                            using var img = Image.FromStream(new MemoryStream(png));
                            using var bmp = new Bitmap(img.Width, img.Height);
                            using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawImage(img, 0, 0, img.Width, img.Height); }
                            bmp.Save(dlg.FileName, ImageFormat.Jpeg);
                        }
                        else await File.WriteAllBytesAsync(dlg.FileName, png);
                        Result(id, "save", true, "Uložené: " + Path.GetFileName(dlg.FileName));
                        break;
                    }
                case "upload":
                    {
                        var api = Api.ForCurrent();
                        if (api == null) { Result(id, "upload", false, "Najprv sa prihlás do Cloudu"); break; }
                        var png = Decode(m.Str("data"));
                        var folder = (int)m.Long("folder");
                        // zamknutá zložka: plátno sa opýta na heslo, po odomknutí sa nahrávanie zopakuje
                        var f = await Task.Run(() => api.WithUnlock(() => api.UploadBytes(png, m.Str("name", "screenshot.png"), folder), (fid, fname, err) => AskPassword(id, fname, err)));
                        Log.Info("Plátno: nahraté " + m.Str("name"));
                        Activity.Add(new Activity.Item { Name = m.Str("name"), Folder = FolderPath(folder), FolderId = folder, Kind = "shot", Size = png.Length });
                        Result(id, "upload", true, f.Bool("versioned") ? "Nahraté ako nová verzia" : "Nahraté do Cloudu");
                        break;
                    }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Plátno (" + type + "): " + ex.Message);
            Result(id, type, false, ex.Message);
        }
    }

    /// <summary>cesta zložky podľa posledného zoznamu (pre aktivitu)</summary>
    public static Func<int, string> FolderPath = id => id == 0 ? "Môj disk" : "Cloud";

    private void Result(long id, string op, bool ok, string msg) => Send(new { type = "result", id, op, ok, msg });

    public async Task SendFolders()
    {
        var api = Api.ForCurrent();
        if (api == null) { Send(new { type = "folders", list = Array.Empty<object>(), selected = 0 }); return; }
        try
        {
            var list = await Task.Run(() => api.Folders());
            var sel = Settings.S.ShotsUploadFolder;
            if (!list.Any(f => f.Id == sel)) sel = 0;
            Send(new { type = "folders", list = list.Select(f => new { id = f.Id, path = f.Path }), selected = sel });
        }
        catch (Exception ex) { Log.Error("Zoznam zložiek: " + ex.Message); }
    }

    private static byte[] Decode(string dataUrl)
    {
        var i = dataUrl.IndexOf(',');
        return Convert.FromBase64String(i >= 0 ? dataUrl[(i + 1)..] : dataUrl);
    }

    /// <summary>Do schránky dáme PNG (priehľadnosť) aj bitmapu (staršie programy).</summary>
    public static void SetClipboardPng(byte[] png)
    {
        using var img = Image.FromStream(new MemoryStream(png));
        var bmp = new Bitmap(img);
        var d = new DataObject();
        d.SetData("PNG", false, new MemoryStream(png));
        d.SetData(DataFormats.Bitmap, true, bmp);
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetDataObject(d, true, 5, 100); return; }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(100); }
        }
        throw new IOException("Schránku má otvorenú iný program");
    }
}
