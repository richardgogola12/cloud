using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CloudWin;

/// <summary>
/// Cloud ako jednotka v Prieskumníkovi (napr. G:) cez sieťový disk servera (WebDAV, dav.php) a službu Windows WebClient.
/// Heslo pre sieťový disk si aplikácia vypýta od servera pre toto zariadenie (app.php?action=dav_password) – používateľ nič nezadáva.
/// Jednotka sa pripája pri každom štarte aplikácie (net use /persistent:no), heslo je uložené šifrovane (DPAPI).
/// </summary>
public static class Drive
{
    static Drive() { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); }

    public static string Status { get; private set; } = "";
    public static bool Busy { get; private set; }

    public static bool Connected =>
        Settings.S.DriveEnabled && Settings.S.DriveLetter.Length == 1 && Directory.Exists(Settings.S.DriveLetter + ":\\");

    /// <summary>Voľné písmená jednotiek (od G po Z) + aktuálne písmeno Cloudu.</summary>
    public static List<string> FreeLetters()
    {
        var used = DriveInfo.GetDrives().Select(d => d.Name[..1].ToUpperInvariant()).ToHashSet();
        var list = new List<string>();
        for (char c = 'G'; c <= 'Z'; c++)
        {
            var l = c.ToString();
            if (!used.Contains(l) || l == Settings.S.DriveLetter) list.Add(l);
        }
        return list;
    }

    public static async Task<(bool ok, string msg)> Connect(string letter)
    {
        var acc = Settings.Current;
        if (acc == null) return (false, "Najprv sa prihlás.");
        letter = (letter ?? "").Trim().TrimEnd(':').ToUpperInvariant();
        if (letter.Length != 1 || letter[0] < 'D' || letter[0] > 'Z') letter = FreeLetters().FirstOrDefault() ?? "";
        if (letter == "") return (false, "Nie je voľné žiadne písmeno jednotky.");
        Busy = true;
        try
        {
            var api = new Api(acc.Server, acc.Token);
            var j = await api.DavPassword(AppInfo.DeviceName);
            var url = j.Str("url");
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                Log.Info("Jednotka: server používa http – Windows môže pripojenie odmietnuť (heslo cez nezabezpečené spojenie).");
            if (Settings.S.DriveEnabled && Settings.S.DriveLetter != "" && Settings.S.DriveLetter != letter) await Task.Run(() => Unmap(Settings.S.DriveLetter));
            Settings.S.DriveLetter = letter;
            Settings.S.DriveUrl = url;
            Settings.S.DriveUser = j.Str("user");
            Settings.S.DrivePwEnc = Dpapi.Protect(j.Str("password"));
            Settings.S.DriveAccount = acc.Key;
            Settings.S.DriveEnabled = true;
            Settings.Save();
            var r = await Task.Run(() => Map());
            Status = r.ok ? "" : r.msg;
            return r;
        }
        catch (ApiException ex) when (ex.Message.Contains("Neznáma akcia"))
        {
            Status = "Server Cloud je starší – aktualizuj ho na verziu 2.35.0 alebo novšiu (Administrácia → Aktualizácia).";
            return (false, Status);
        }
        catch (Exception ex) { Status = ex.Message; return (false, ex.Message); }
        finally { Busy = false; }
    }

    /// <summary>Pri štarte aplikácie: jednotku znova pripojiť (po reštarte Windows nie je).</summary>
    public static async Task Reconnect()
    {
        if (!Settings.S.DriveEnabled || Connected || Settings.S.DrivePwEnc == "") return;
        Busy = true;
        try { var r = await Task.Run(() => Map()); Status = r.ok ? "" : r.msg; }
        finally { Busy = false; }
    }

    public static async Task Disconnect()
    {
        var s = Settings.S;
        var letter = s.DriveLetter;
        Busy = true;
        try
        {
            if (letter != "") await Task.Run(() => Unmap(letter));
            var acc = s.Accounts.FirstOrDefault(a => a.Key == s.DriveAccount);
            if (acc != null) { try { await new Api(acc.Server, acc.Token).DavRevoke(AppInfo.DeviceName); } catch { } }
        }
        finally { Busy = false; }
        s.DriveEnabled = false; s.DrivePwEnc = ""; s.DriveUser = ""; s.DriveAccount = "";
        Settings.Save();
        Status = "";
        Log.Info("Jednotka " + letter + ": odpojená");
    }

    private static (bool ok, string msg) Map()
    {
        var s = Settings.S;
        var letter = s.DriveLetter + ":";
        var pw = Dpapi.Unprotect(s.DrivePwEnc);
        Unmap(s.DriveLetter);
        var (code, output) = Net($"use {letter} \"{s.DriveUrl}\" \"{pw}\" /user:\"{s.DriveUser}\" /persistent:no");
        if (code == 0 || Directory.Exists(letter + "\\"))
        {
            SetLabel(s.DriveUrl, "Cloud");
            Log.Info($"Cloud pripojený ako jednotka {letter}");
            return (true, "");
        }
        var msg = Explain(output, s.DriveUrl);
        Log.Error($"Jednotka {letter}: {msg} ({output.Trim()})");
        return (false, msg);
    }

    private static void Unmap(string letter)
    {
        if (string.IsNullOrEmpty(letter)) return;
        Net($"use {letter}: /delete /y");
    }

    private static (int code, string output) Net(string args)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("net.exe", args)
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                StandardErrorEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
            });
            if (p == null) return (-1, "net.exe sa nedá spustiť");
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(90_000)) { try { p.Kill(); } catch { } return (-1, "vypršal čas"); }
            return (p.ExitCode, o.Result + e.Result);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    /// <summary>Zrozumiteľné vysvetlenie chyby z net use (číslo systémovej chyby).</summary>
    private static string Explain(string output, string url)
    {
        var m = Regex.Match(output ?? "", @"\b(5|53|67|85|86|1244|1326|1790|224|2148073478|59|64|1222)\b");
        var http = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        return m.Success ? m.Value switch
        {
            "67" => "Služba Windows WebClient nebeží alebo nie je nainštalovaná. Spusti ju v Službách (WebClient → Automaticky) a skús to znova.",
            "53" => http ? "Windows sa na server cez http nepripojí. Sieťový disk potrebuje https." : "Server sa nenašiel – skontroluj pripojenie a že beží služba WebClient.",
            "85" => "Písmeno jednotky je už obsadené – vyber iné.",
            "86" or "1244" or "1326" or "5" => http ? "Windows neposiela heslo cez nezabezpečené http. Sieťový disk potrebuje https." : "Server odmietol prihlásenie k sieťovému disku.",
            "224" => "Server je dostupný len cez https s platným certifikátom – Windows certifikátu nedôveruje.",
            _ => "Pripojenie zlyhalo (chyba " + m.Value + ").",
        } : "Pripojenie zlyhalo: " + (output ?? "").Trim();
    }

    /// <summary>Názov jednotky v Prieskumníkovi („Cloud“ namiesto adresy servera).</summary>
    private static void SetLabel(string url, string label)
    {
        try
        {
            var u = new Uri(url);
            var https = u.Scheme == "https";
            var host = u.Host + (https ? "@SSL" : "") + (u.IsDefaultPort ? "" : "@" + u.Port);
            var path = string.Join("#", u.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries));
            var key = "##" + host + "#DavWWWRoot" + (path != "" ? "#" + path : "");
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\" + key);
            k.SetValue("_LabelFromReg", label);
        }
        catch { }
    }
}
