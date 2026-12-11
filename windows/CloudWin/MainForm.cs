using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CloudWin;

/// <summary>Hlavné okno: webové rozhranie Cloudu prihlásené tokenom aplikácie (ako WebView v Android aplikácii).</summary>
public class MainForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Label _msg = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Font = new Font("Segoe UI", 11f) };
    private string _accountKey;
    private int _reloginTries;
    private bool _locked;
    private string _pendingLink;
    private DateTime _hiddenAt = DateTime.MaxValue;
    public bool AllowClose { get; set; }
    /// <summary>true = používateľ sa vo webe odhlásil, false = prihlásenie vypršalo</summary>
    public event Action<bool> LoginRequired;
    /// <summary>odkaz cloudapp://… z webu (sync, canvas, settings, update, upload-folder)</summary>
    public event Action<string> AppLink;

    public MainForm()
    {
        Text = "Cloud";
        Icon = AppInfo.Icon;
        StartPosition = FormStartPosition.CenterScreen;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1366, 820);
        Size = new Size(Math.Min(1400, wa.Width * 9 / 10), Math.Min(900, wa.Height * 9 / 10));
        MinimumSize = new Size(420, 400);
        Controls.Add(_web);
        Controls.Add(_msg);
        Load += async (_, _) => await Init();
        FormClosing += (_, e) =>
        {
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing && Settings.S.CloseToTray) { e.Cancel = true; Hide(); _hiddenAt = DateTime.Now; }
        };
        VisibleChanged += async (_, _) =>
        {
            if (Visible && Settings.S.Lock && (DateTime.Now - _hiddenAt).TotalMinutes >= Settings.S.LockMinutes) await Unlock();
            if (Visible) _hiddenAt = DateTime.MaxValue;
        };
    }

    private async Task Init()
    {
        if (!Web.RuntimeAvailable(out _))
        {
            ShowMsg("Chýba Microsoft Edge WebView2 Runtime.\nStiahni ho z microsoft.com (Evergreen Runtime) a spusti Cloud znova.");
            return;
        }
        try
        {
            await _web.EnsureCoreWebView2Async(await Web.Env);
            var core = _web.CoreWebView2;
            Web.Apply(core);
            core.NewWindowRequested += OnNewWindow;
            core.NavigationStarting += OnNavigating;
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    ShowMsg("Server je nedostupný (" + e.WebErrorStatus + ").\nSkontroluj pripojenie – stránka sa načíta znova po kliknutí sem.");
                else HideMsg();
            };
            core.DocumentTitleChanged += (_, _) => Text = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "Cloud" : core.DocumentTitle;
            core.DownloadStarting += (_, e) =>
            {
                // súbory sa ukladajú do Stiahnuté; ak už existuje, Windows pridá (1)
                e.ResultFilePath = UniquePath(Path.Combine(DownloadsFolder(), Path.GetFileName(e.ResultFilePath)));
            };
            _msg.Click += async (_, _) =>
            {
                if (_locked) { if (await Unlock()) OpenAccount(force: true); }
                else { HideMsg(); OpenAccount(force: true); }
            };
            if (Settings.S.Lock && !await Unlock()) return;
            var link = _pendingLink; _pendingLink = null;
            OpenAccount(force: true, to: link != null && !link.StartsWith("http") ? link.TrimStart('/') : "index.php");
        }
        catch (Exception ex)
        {
            Log.Error("WebView2: " + ex.Message);
            ShowMsg("Webové rozhranie sa nedá spustiť: " + ex.Message);
        }
    }

    /// <summary>Prihlási webové rozhranie aktuálnym účtom (token → session) a otvorí <paramref name="to"/>.</summary>
    public void OpenAccount(bool force = false, string to = "index.php")
    {
        var acc = Settings.Current;
        if (acc == null || _web.CoreWebView2 == null) return;
        if (!force && _accountKey == acc.Key) return;
        _accountKey = acc.Key;
        _reloginTries = 0;
        var api = new Api(acc.Server, acc.Token);
        var req = _web.CoreWebView2.Environment.CreateWebResourceRequest(api.WebLoginUrl(to), "GET", null, "X-Cloud-Token: " + acc.Token);
        _web.CoreWebView2.NavigateWithWebResourceRequest(req);
    }

    /// <summary>Otvorí odkaz z upozornenia (napr. „index.php#f/12“).</summary>
    public void OpenLink(string link)
    {
        var acc = Settings.Current;
        if (acc == null || string.IsNullOrEmpty(link)) return;
        if (_web.CoreWebView2 == null) { _pendingLink = link; return; }
        var url = link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? link : acc.Server + "/" + link.TrimStart('/');
        _web.CoreWebView2.Navigate(url);
    }

    private void OnNavigating(object sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri.StartsWith("cloudapp://", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            AppLink?.Invoke(e.Uri["cloudapp://".Length..].Split('?')[0].Trim('/'));
            return;
        }
        var acc = Settings.Current;
        if (acc == null || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var u)) return;
        if (!SameServer(u, acc.Server))
        {
            if (u.Scheme is "http" or "https" or "mailto") { e.Cancel = true; OpenExternal(e.Uri); }
            return;
        }
        // web nás odhlásil (vypršala session) – prihlásime ho znova tokenom; ak ani to nepomôže, token je neplatný
        if (u.AbsolutePath.EndsWith("/login.php", StringComparison.OrdinalIgnoreCase) && !e.Uri.Contains("logout"))
        {
            e.Cancel = true;
            if (_reloginTries++ < 1)
            {
                var api = new Api(acc.Server, acc.Token);
                var req = _web.CoreWebView2.Environment.CreateWebResourceRequest(api.WebLoginUrl(), "GET", null, "X-Cloud-Token: " + acc.Token);
                _web.CoreWebView2.NavigateWithWebResourceRequest(req);
            }
            else
            {
                ShowMsg("Prihlásenie vypršalo – prihlás sa znova.");
                LoginRequired?.Invoke(false);
            }
        }
        else if (u.AbsolutePath.EndsWith("/logout.php", StringComparison.OrdinalIgnoreCase))
        {
            // odhlásenie vo webe = odhlásenie účtu v aplikácii
            e.Cancel = true;
            LoginRequired?.Invoke(true);
        }
        else if (!u.AbsolutePath.EndsWith("/app.php", StringComparison.OrdinalIgnoreCase)) _reloginTries = 0;
    }

    private void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var acc = Settings.Current;
        if (acc != null && Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && SameServer(u, acc.Server))
        {
            // okno z toho istého servera (náhľad, tlač, zdieľanie) – v samostatnom okne so spoločnou session
            var def = e.GetDeferral();
            var w = new PopupForm();
            w.Show(this);
            w.Attach(e, def);
            return;
        }
        e.Handled = true;
        if (!string.IsNullOrEmpty(e.Uri) && !e.Uri.StartsWith("about:")) OpenExternal(e.Uri);
    }

    private static bool SameServer(Uri u, string server) =>
        Uri.TryCreate(server, UriKind.Absolute, out var s) && string.Equals(u.Authority, s.Authority, StringComparison.OrdinalIgnoreCase);

    public static void OpenExternal(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Snímka obsahu WebView2 (PNG) – pre samotest a príručku.</summary>
    public async Task<byte[]> CapturePng()
    {
        if (_web.CoreWebView2 == null) return null;
        using var ms = new MemoryStream();
        await _web.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }

    private void ShowMsg(string text) { _msg.Text = text; _msg.Visible = true; _msg.BringToFront(); }
    private void HideMsg() { if (!_locked) _msg.Visible = false; }

    /// <summary>Zámok aplikácie cez Windows Hello (PIN, odtlačok, tvár).</summary>
    private async Task<bool> Unlock()
    {
        _locked = true;
        _web.Visible = false;
        ShowMsg("Cloud je zamknutý.\nKlikni sem a over sa cez Windows Hello.");
        bool ok = await Hello.Verify(this, "Odomknúť Cloud");
        _locked = !ok;
        if (ok) { _web.Visible = true; HideMsg(); }
        return ok;
    }

    public static string DownloadsFolder() => Native.KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path); var n = Path.GetFileNameWithoutExtension(path); var ext = Path.GetExtension(path);
        for (int i = 1; ; i++) { var p = Path.Combine(dir, $"{n} ({i}){ext}"); if (!File.Exists(p)) return p; }
    }
}

/// <summary>Okno pre window.open z webu (zdieľa prostredie a prihlásenie s hlavným oknom).</summary>
public class PopupForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };

    public PopupForm()
    {
        Icon = AppInfo.Icon;
        Text = "Cloud";
        Size = new Size(1100, 800);
        StartPosition = FormStartPosition.CenterParent;
        Controls.Add(_web);
    }

    public async void Attach(CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Deferral def)
    {
        try
        {
            await _web.EnsureCoreWebView2Async(await Web.Env);
            Web.Apply(_web.CoreWebView2);
            _web.CoreWebView2.DocumentTitleChanged += (_, _) => Text = _web.CoreWebView2.DocumentTitle;
            _web.CoreWebView2.WindowCloseRequested += (_, _) => Close();
            e.NewWindow = _web.CoreWebView2;
            e.Handled = true;
        }
        catch (Exception ex) { Log.Error("Nové okno: " + ex.Message); Close(); }
        finally { def.Complete(); }
    }
}

/// <summary>Overenie cez Windows Hello (UserConsentVerifier).</summary>
public static class Hello
{
    public static async Task<bool> Available()
    {
        try { return await Windows.Security.Credentials.UI.UserConsentVerifier.CheckAvailabilityAsync() == Windows.Security.Credentials.UI.UserConsentVerifierAvailability.Available; }
        catch { return false; }
    }

    public static async Task<bool> Verify(Form owner, string message)
    {
        if (!await Available()) return true; // bez Windows Hello zámok nevynucujeme (inak by sa nedalo odomknúť)
        try
        {
            owner.Activate();
            var r = await Windows.Security.Credentials.UI.UserConsentVerifier.RequestVerificationAsync(message);
            return r == Windows.Security.Credentials.UI.UserConsentVerificationResult.Verified;
        }
        catch (Exception ex) { Log.Error("Windows Hello: " + ex.Message); return false; }
    }
}
