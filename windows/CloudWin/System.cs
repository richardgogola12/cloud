using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CloudWin;

/// <summary>
/// Inštalácia bez administrátora: kópia do %LOCALAPPDATA%\Programs\Cloud, odkazy v ponuke Štart a „Odoslať do“,
/// spúšťanie po prihlásení a položka v „Aplikácie a funkcie“ (odinštalovanie).
/// </summary>
public static class Installer
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CloudWindows";
    public static string InstalledExe => Path.Combine(AppInfo.InstallDir, "Cloud.exe");
    public static string Exe => Environment.ProcessPath ?? InstalledExe;
    public static bool IsInstalled => string.Equals(Path.GetFullPath(Exe), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Skopíruje sa do inštalačnej zložky a spustí odtiaľ. Vráti true, ak sa má aktuálny proces ukončiť.</summary>
    public static bool InstallAndRelaunch(string[] args)
    {
        try
        {
            Directory.CreateDirectory(AppInfo.InstallDir);
            File.Copy(Exe, InstalledExe, true);
            Integrate();
            Process.Start(new ProcessStartInfo(InstalledExe, string.Join(" ", args.Select(Quote)) + " --installed") { UseShellExecute = false });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Inštalácia: " + ex.Message);
            MessageBox.Show("Inštalácia sa nepodarila: " + ex.Message + "\nCloud sa spustí z aktuálneho umiestnenia.", "Cloud", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    public static string Quote(string a) => a.Contains(' ') || a.Contains('"') ? "\"" + a.Replace("\"", "\\\"") + "\"" : a;

    /// <summary>Odkazy a registre podľa nastavení (volá sa pri štarte aj po zmene nastavení).</summary>
    public static void Integrate()
    {
        try
        {
            var exe = Exe;
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Shortcut(Path.Combine(programs, "Cloud.lnk"), exe, "", "Cloud – súbory, synchronizácia a screenshoty");
            Shortcut(Path.Combine(programs, "Cloud – plátno.lnk"), exe, "--canvas", "Plátno na screenshoty");
            var sendTo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "Cloud.lnk");
            if (Settings.S.SendTo) Shortcut(sendTo, exe, "--upload", "Nahrať do Cloudu");
            else if (File.Exists(sendTo)) File.Delete(sendTo);
            SetAutostart(Settings.S.Autostart);
            RegisterProtocol(exe);
            using var u = Registry.CurrentUser.CreateSubKey(UninstallKey);
            u.SetValue("DisplayName", "Cloud");
            u.SetValue("DisplayVersion", AppInfo.Version);
            u.SetValue("Publisher", "Cloud");
            u.SetValue("DisplayIcon", exe);
            u.SetValue("InstallLocation", Path.GetDirectoryName(exe) ?? "");
            u.SetValue("UninstallString", Quote(exe) + " --uninstall");
            u.SetValue("NoModify", 1, RegistryValueKind.DWord);
            u.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            u.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
        }
        catch (Exception ex) { Log.Error("Integrácia so systémom: " + ex.Message); }
    }

    /// <summary>Odkazy cloudwin://… (návrat zo spoločného prihlásenia v prehliadači) otvoria túto aplikáciu.</summary>
    public static void RegisterProtocol(string exe)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\cloudwin");
            k.SetValue("", "URL:Cloud");
            k.SetValue("URL Protocol", "");
            using var c = k.CreateSubKey(@"shell\open\command");
            c.SetValue("", Quote(exe) + " \"%1\"");
        }
        catch (Exception ex) { Log.Error("Registrácia cloudwin://: " + ex.Message); }
    }

    public static void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue("Cloud", Quote(Exe) + " --minimized");
        else if (k.GetValue("Cloud") != null) k.DeleteValue("Cloud");
    }

    public static void Uninstall()
    {
        if (MessageBox.Show("Odinštalovať Cloud z tohto počítača?\nSúbory v Cloude ani v synchronizovaných zložkách sa nezmažú.", "Cloud", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            SetAutostart(false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\cloudwin", false);
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            foreach (var f in new[] { Path.Combine(programs, "Cloud.lnk"), Path.Combine(programs, "Cloud – plátno.lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "Cloud.lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Cloud.lnk") })
                try { File.Delete(f); } catch { }
            var keep = MessageBox.Show("Ponechať nastavenia a prihlásenie (pre prípadnú opätovnú inštaláciu)?", "Cloud", MessageBoxButtons.YesNo) == DialogResult.Yes;
            if (!keep) { try { Directory.Delete(AppInfo.ConfigDir, true); } catch { } try { Directory.Delete(AppInfo.DataDir, true); } catch { } }
            // exe nemôže zmazať samo seba – urobí to príkazový riadok po ukončení
            var dir = Path.GetDirectoryName(Exe);
            var cmd = Path.Combine(Path.GetTempPath(), "cloud-uninstall.cmd");
            File.WriteAllText(cmd, $"@echo off\r\nchcp 65001 >nul\r\nping 127.0.0.1 -n 3 >nul\r\nrmdir /s /q \"{dir}\"\r\ndel \"%~f0\"\r\n", new UTF8Encoding(false));
            if (IsInstalled) Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true });
            MessageBox.Show("Cloud bol odinštalovaný.", "Cloud");
        }
        catch (Exception ex) { MessageBox.Show("Odinštalovanie zlyhalo: " + ex.Message, "Cloud"); }
    }

    public static void Shortcut(string lnk, string target, string args, string desc)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            dynamic shell = Activator.CreateInstance(t);
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = target;
            sc.Arguments = args;
            sc.Description = desc;
            sc.IconLocation = target + ",0";
            sc.WorkingDirectory = Path.GetDirectoryName(target);
            sc.Save();
        }
        catch (Exception ex) { Log.Error("Odkaz " + Path.GetFileName(lnk) + ": " + ex.Message); }
    }
}

/// <summary>Jedna spustená inštancia: ďalšie spustenie (napr. „Odoslať do“) pošle argumenty bežiacej aplikácii.</summary>
public static class SingleInstance
{
    private static string PipeName => "CloudWindows-" + Environment.UserName;

    public static bool Send(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            c.Connect(3000);
            var b = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(args));
            c.Write(b, 0, b.Length);
            return true;
        }
        catch { return false; }
    }

    public static void Listen(Action<string[]> onArgs)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte);
                    s.WaitForConnection();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    var args = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(ms.ToArray())) ?? Array.Empty<string>();
                    onArgs(args);
                }
                catch (Exception ex) { Log.Error("Pipe: " + ex.Message); Thread.Sleep(1000); }
            }
        }) { IsBackground = true, Name = "Cloud pipe" };
        t.Start();
    }
}

/// <summary>Aktualizácia z GitHub Releases (tagy windows-vX.Y.Z, súbor cloud-windows-X.Y.Z.exe).</summary>
public static class Updater
{
    public record Release(Version Version, string Name, string Url, string Notes, long Size);
    private static readonly Regex Tag = new(@"^windows-v(\d+\.\d+\.\d+)$");
    private static readonly Regex Asset = new(@"^cloud-windows-[\d.]+\.exe$");

    public static async Task<Release> Latest()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{AppInfo.UpdateRepo}/releases?per_page=100");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await Api.Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) throw new IOException("GitHub odpovedal " + (int)resp.StatusCode);
        var arr = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement;
        Release best = null;
        foreach (var r in arr.EnumerateArray())
        {
            if (r.Bool("draft") || r.Bool("prerelease")) continue;
            var m = Tag.Match(r.Str("tag_name"));
            if (!m.Success || !r.TryGetProperty("assets", out var assets)) continue;
            var v = Version.Parse(m.Groups[1].Value);
            foreach (var a in assets.EnumerateArray())
            {
                if (!Asset.IsMatch(a.Str("name"))) continue;
                if (best == null || v > best.Version) best = new Release(v, m.Groups[1].Value, a.Str("browser_download_url"), r.Str("body"), a.Long("size"));
            }
        }
        return best;
    }

    public static bool IsNewer(Release r) => r != null && Version.TryParse(AppInfo.Version, out var cur) && r.Version > cur;

    /// <summary>Stiahne novú verziu, nahradí .exe po ukončení aplikácie a spustí ju znova.</summary>
    public static async Task Install(Release r, IProgress<int> progress = null)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"cloud-windows-{r.Name}.exe");
        using (var resp = await Api.Http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? r.Size;
            await using var s = await resp.Content.ReadAsStreamAsync();
            await using var o = File.Create(tmp);
            var buf = new byte[1 << 16]; long done = 0; int n;
            while ((n = await s.ReadAsync(buf)) > 0) { await o.WriteAsync(buf.AsMemory(0, n)); done += n; if (total > 0) progress?.Report((int)(done * 100 / total)); }
        }
        if (r.Size > 0 && new FileInfo(tmp).Length != r.Size) throw new IOException("Stiahnutý súbor je neúplný");
        var exe = Installer.Exe;
        var pid = Environment.ProcessId;
        var cmd = Path.Combine(Path.GetTempPath(), "cloud-update.cmd");
        File.WriteAllText(cmd,
            "@echo off\r\n" +
            "chcp 65001 >nul\r\n" +
            ":wait\r\n" +
            "ping 127.0.0.1 -n 2 >nul\r\n" +
            $"tasklist /fi \"PID eq {pid}\" | find \"{pid}\" >nul && goto wait\r\n" +
            $"move /y \"{tmp}\" \"{exe}\" >nul\r\n" +
            $"start \"\" \"{exe}\" --updated\r\n" +
            "del \"%~f0\"\r\n", new UTF8Encoding(false));
        Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true });
        Log.Info("Aktualizácia na verziu " + r.Name);
    }
}
