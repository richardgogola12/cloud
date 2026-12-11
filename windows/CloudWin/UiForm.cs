using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CloudWin;

/// <summary>Okno s rozhraním klienta (windows/Ui/app.html?view=…) vo WebView2.</summary>
public class UiForm : Form
{
    protected readonly WebView2 Web = new() { Dock = DockStyle.Fill };
    private readonly List<string> _queue = new();
    private readonly string _query;
    public string View { get; }
    public bool Ready { get; private set; }
    public bool AllowClose { get; set; }
    /// <summary>správa zo stránky (UI vlákno)</summary>
    public event Action<UiForm, JsonElement> PageMessage;

    public UiForm(string view, string title, Size size, string query = "")
    {
        View = view;
        _query = query;
        Text = title;
        Icon = AppInfo.Icon;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = size;
        BackColor = Dark ? Color.FromArgb(31, 31, 31) : Color.White;
        Web.DefaultBackgroundColor = BackColor;
        Controls.Add(Web);
        Load += async (_, _) => await Init();
        Dwm.Apply(this);
    }

    public static bool Dark
    {
        get
        {
            try { return (int)(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) ?? 1) == 0; }
            catch { return false; }
        }
    }

    private async Task Init()
    {
        try
        {
            await Web.EnsureCoreWebView2Async(await CloudWin.Web.Env);
            var core = Web.CoreWebView2;
            CloudWin.Web.Apply(core);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.SetVirtualHostNameToFolderMapping(CloudWin.Web.Host, CloudWin.Web.UiDir(), CoreWebView2HostResourceAccessKind.Deny);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += (_, e) =>
            {
                JsonElement m;
                try { m = JsonDocument.Parse(e.WebMessageAsJson).RootElement.Clone(); } catch { return; }
                if (m.Str("type") == "ready")
                {
                    Ready = true;
                    foreach (var q in _queue) core.PostWebMessageAsJson(q);
                    _queue.Clear();
                }
                try { PageMessage?.Invoke(this, m); } catch (Exception ex) { Log.Error("Rozhranie: " + ex.Message); }
            };
            core.Navigate($"https://{CloudWin.Web.Host}/app.html?view={View}{_query}");
        }
        catch (Exception ex)
        {
            Log.Error("WebView2: " + ex.Message);
            MessageBox.Show(this, "Rozhranie sa nedá zobraziť: " + ex.Message + "\n\nNainštaluj Microsoft Edge WebView2 Runtime (microsoft.com).", "Cloud", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Pošle správu stránke (ak ešte nie je načítaná, počká).</summary>
    public void Post(object msg)
    {
        var json = JsonSerializer.Serialize(msg, Json);
        if (InvokeRequired) { BeginInvoke(() => Post(msg)); return; }
        if (Ready && Web.CoreWebView2 != null) { try { Web.CoreWebView2.PostWebMessageAsJson(json); } catch { } }
        else _queue.Add(json);
    }

    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public Task<string> Eval(string js) => Web.CoreWebView2.ExecuteScriptAsync(js);

    public async Task<byte[]> CapturePng()
    {
        if (Web.CoreWebView2 == null) return null;
        using var ms = new MemoryStream();
        await Web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing && HideOnClose) { e.Cancel = true; Hide(); }
        base.OnFormClosing(e);
    }

    protected virtual bool HideOnClose => false;
}

/// <summary>Panel pri hodinách (ako Disk Google pre počítač): bez rámu, pri systémovej lište, zavrie sa po kliknutí mimo.</summary>
public class PanelForm : UiForm
{
    private long _hiddenAt;

    public PanelForm() : base("panel", "Cloud", new Size(380, 580))
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Deactivate += (_, _) => { if (Visible && !AllowStay) { Hide(); _hiddenAt = AppInfo.Now; } };
    }

    /// <summary>počas modálneho dialógu (napr. výber súborov) panel neskrývať</summary>
    public bool AllowStay { get; set; }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x00020000; /* CS_DROPSHADOW */ return cp; }
    }

    protected override bool HideOnClose => true;

    /// <summary>Kliknutie na ikonu: otvorí / zavrie panel (klik hneď po skrytí cez Deactivate ho len zavrie).</summary>
    public void Toggle()
    {
        if (Visible) { Hide(); return; }
        if (AppInfo.Now - _hiddenAt < 250) return;
        ShowAtTray();
    }

    public void ShowAtTray()
    {
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        var sb = Screen.FromPoint(Cursor.Position).Bounds;
        int m = 12;
        int x = wa.Right - Width - m, y = wa.Bottom - Height - m;
        if (wa.Top > sb.Top) y = wa.Top + m;            // panel úloh hore
        if (wa.Left > sb.Left) x = wa.Left + m;          // panel úloh vľavo
        Location = new Point(x, y);
        Show();
        Native.BringToFront(this);
    }
}

/// <summary>Zaoblené rohy a tmavý titulok vo Windows 11.</summary>
internal static class Dwm
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(Form f)
    {
        f.HandleCreated += (_, _) =>
        {
            try
            {
                int round = 2; DwmSetWindowAttribute(f.Handle, 33, ref round, 4);              // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
                int dark = UiForm.Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch { }
        };
    }
}

public static class Shell
{
    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("Otvorenie " + target + ": " + ex.Message); }
    }

    /// <summary>Ukáže súbor v Prieskumníkovi (alebo otvorí zložku).</summary>
    public static void Reveal(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (File.Exists(path)) { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } }
        else if (Directory.Exists(path)) Open(path);
        else if (Path.GetDirectoryName(path) is { } d && Directory.Exists(d)) Open(d);
    }
}
