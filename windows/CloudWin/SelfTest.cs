using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;

namespace CloudWin;

/// <summary>
/// Samotest pre CI: Cloud.exe --selftest --server URL --email E --password P --out výsledok.txt
/// Prejde prihlásenie, zložky, synchronizáciu s oneskorením, mazanie po nahratí, nahrávanie po častiach,
/// upozornenia, plátno vo WebView2 a zachytenie screenshotu zo schránky / zo zložky.
/// </summary>
public static class SelfTest
{
    private static readonly StringBuilder Out = new();
    private static int _fail;

    private static void Ok(bool c, string msg, bool fatal = true)
    {
        var line = (c ? "ok   " : fatal ? "FAIL " : "warn ") + msg;
        Out.AppendLine(line);
        Console.WriteLine(line);
        if (!c && fatal) _fail++;
    }

    private static string Arg(string[] a, string k, string def = "") { var i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : def; }

    public static int Run(string[] args)
    {
        var outFile = Arg(args, "--out", Path.Combine(Path.GetTempPath(), "cloud-selftest.txt"));
        var tmp = Path.Combine(Path.GetTempPath(), "cloud-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        AppInfo.ConfigDir = Path.Combine(tmp, "config");
        AppInfo.DataDir = Path.Combine(tmp, "data");
        Directory.CreateDirectory(AppInfo.DataDir);
        try
        {
            ApplicationConfiguration.Initialize();
            Out.AppendLine($"Cloud {AppInfo.Version} · {AppInfo.UserAgent}");
            Core(args).GetAwaiter().GetResult();
            CanvasAndShots(Arg(args, "--shots"));
            if (Arg(args, "--shots") != "") WindowShots(Arg(args, "--shots"));
        }
        catch (Exception ex) { Ok(false, "výnimka: " + ex); }
        Out.AppendLine(_fail == 0 ? "VÝSLEDOK: OK" : $"VÝSLEDOK: {_fail} chýb");
        File.WriteAllText(outFile, Out.ToString());
        try { Directory.Delete(tmp, true); } catch { }
        return _fail == 0 ? 0 : 1;
    }

    private static async Task Core(string[] args)
    {
        var server = Arg(args, "--server", "http://127.0.0.1:8080");
        var api0 = new Api(server);
        var info = await api0.Info();
        Ok(info.Str("app") == "cloud", "info: " + info.Str("name") + " " + info.Str("version"));
        try { await api0.Login(Arg(args, "--email"), "zle-heslo", ""); Ok(false, "zlé heslo neprihlási"); }
        catch (ApiException ex) { Ok(ex.Code != 0, "zlé heslo neprihlási: " + ex.Message); }
        var login = await api0.Login(Arg(args, "--email"), Arg(args, "--password"), "");
        var token = login.Str("token");
        Ok(token.Length == 64, "prihlásenie (token)");
        var acc = new Account { Server = server, Email = Arg(args, "--email"), Name = login.GetProperty("user").Str("name"), Token = token };
        Settings.AddAccount(acc);
        Ok(Settings.Current?.Token == token, "účet uložený (DPAPI)");
        var json = File.ReadAllText(Path.Combine(AppInfo.ConfigDir, "settings.json"));
        Ok(!json.Contains(token), "token nie je v súbore v čitateľnej podobe");
        var api = Api.ForCurrent();
        var me = await api.Me();
        Ok(me.GetProperty("user").Str("email") == acc.Email, "me");

        var root = await api.Mkdir(0, "WinTest " + DateTime.Now.ToString("HHmmss"));
        var folders = await api.Folders();
        Ok(folders.Any(f => f.Id == root) && folders.Any(f => f.Id == 0), "zložky (vrátane Môj disk)");

        // ---- synchronizácia s oneskorením ----
        var local = Path.Combine(Path.GetTempPath(), "cloud-sync-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(local, "sub"));
        File.WriteAllText(Path.Combine(local, "stary.txt"), "uz tu bol");
        var pair = new SyncPair { Local = local, RemoteId = root, RemotePath = "WinTest", UploadDelay = 3, IncludeExisting = false, Subfolders = true };
        Settings.S.Pairs.Add(pair);
        var eng = new SyncEngine();
        var ct = CancellationToken.None;
        var r = eng.RunPair(api, pair, ct);
        Ok(r.uploaded == 0 && r.pending == 0, "existujúce súbory sa bez voľby nenahrajú");
        File.WriteAllText(Path.Combine(local, "a.txt"), "prvy");
        File.WriteAllText(Path.Combine(local, "sub", "b.txt"), "druhy");
        File.WriteAllText(Path.Combine(local, "~$docasny.docx"), "x");
        r = eng.RunPair(api, pair, ct);
        Ok(r.uploaded == 0 && r.pending == 2 && r.nextDue > AppInfo.Now, $"nové súbory čakajú na oneskorenie ({r.pending})");
        File.Delete(Path.Combine(local, "sub", "b.txt"));
        Thread.Sleep(3300);
        r = eng.RunPair(api, pair, ct);
        Ok(r.uploaded == 1, "po oneskorení nahraný 1 súbor (zmazaný počas čakania sa nenahral)");
        var items = await api.List(root);
        Ok(items.Any(i => i.name == "a.txt") && !items.Any(i => i.name == "stary.txt") && !items.Any(i => i.name.StartsWith("~$")), "a.txt je v Cloude, dočasné súbory nie");
        File.WriteAllText(Path.Combine(local, "a.txt"), "prvy upraveny");
        File.SetLastWriteTimeUtc(Path.Combine(local, "a.txt"), DateTime.UtcNow.AddSeconds(5));
        File.WriteAllText(Path.Combine(local, "sub", "c.txt"), "treti");
        r = eng.RunPair(api, pair, ct);
        Ok(r.uploaded == 0 && r.pending == 2, "zmenený súbor znova čaká");
        Thread.Sleep(3300);
        r = eng.RunPair(api, pair, ct);
        Ok(r.uploaded == 2, "zmena nahraná ako nová verzia + podzložka");
        items = await api.List(root);
        var sub = items.FirstOrDefault(i => i.type == "d" && i.name == "sub");
        Ok(sub.id > 0 && (await api.List(sub.id)).Any(i => i.name == "c.txt"), "podzložka sub/c.txt vytvorená v Cloude");
        var st = SyncEngine.Stats(pair.Id);
        Ok(st.Pending == 0 && st.Errors == 0 && st.Done >= 3, $"stav: hotovo {st.Done}, čaká {st.Pending}, chyby {st.Errors}");

        // ---- mazanie po nahratí ----
        pair.DeleteAfter = true; pair.UploadDelay = 1;
        var d = Path.Combine(local, "zmazat.txt");
        File.WriteAllText(d, "po nahrati do kosa");
        eng.RunPair(api, pair, ct);
        Thread.Sleep(1300);
        r = eng.RunPair(api, pair, ct);
        Ok(r.uploaded == 1 && !File.Exists(d), "po nahratí presunuté do Koša");

        // ---- ručné nahratie po častiach ----
        var big = Path.Combine(local, "velky.bin");
        var data = new byte[5 * 1024 * 1024 + 123];
        new Random(7).NextBytes(data);
        File.WriteAllBytes(big, data);
        long last = 0; int calls = 0;
        var f = await api.UploadFile(big, root, "", null, null, (o, _) => { last = o; calls++; }, ct);
        Ok(f.Long("id") > 0 && last == data.Length && calls >= 2, $"nahratie po častiach ({calls} častí)");
        var f2 = await api.UploadFile(big, root, "", null, null, null, ct);
        Ok(f2.Bool("unchanged"), "rovnaký súbor sa nenahrá znova");
        var png = TestPng(320, 200);
        var up = await api.UploadBytes(png, "plátno-test.png", root);
        Ok(up.Long("id") > 0, "nahratie upraveného screenshotu z pamäte");

        // ---- upozornenia ----
        var n = await api.Notifications(0);
        Ok(n.Long("last") > 0, "upozornenia (posledné ID " + n.Long("last") + ")");

        // ---- neplatný token ----
        try { await new Api(server, new string('0', 64)).Me(); Ok(false, "neplatný token"); }
        catch (ApiException ex) { Ok(ex.Code == 401, "neplatný token → 401"); }

        Ok(Web.CanvasDir() is { } cd && File.Exists(Path.Combine(cd, "canvas.html")) && File.Exists(Path.Combine(cd, "bootstrap-icons.woff2")), "súbory plátna rozbalené z .exe");
        try { Directory.Delete(local, true); } catch { }
    }

    private static byte[] TestPng(int w, int h)
    {
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(219, 234, 254));
            g.FillRectangle(Brushes.White, 20, 20, w - 40, h - 40);
            g.DrawString("Cloud test " + DateTime.Now.Ticks, new Font("Segoe UI", 14), Brushes.Black, 30, 30);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static void CanvasAndShots(string shotsDir)
    {
        if (!Web.RuntimeAvailable(out var ver)) { Ok(false, "WebView2 runtime chýba"); return; }
        Ok(true, "WebView2 " + ver);
        Settings.S.ShotsEnabled = true; Settings.S.ShotsMode = 1; Settings.S.ShotsFolder = false;
        var watcher = new ScreenshotWatcher();
        var form = new CanvasForm(watcher) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) };
        var ready = new TaskCompletionSource<bool>();
        var results = new List<JsonElement>();
        form.PageMessage += m => { if (m.Str("type") == "ready") ready.TrySetResult(true); results.Add(m); };
        var captured = new List<string>();
        watcher.Captured += (p, name) => form.BeginInvoke(() => { captured.Add(name); form.AddImage(p, name); });
        var t = new System.Windows.Forms.Timer { Interval = 300 };
        t.Tick += async (_, _) =>
        {
            t.Stop();
            try
            {
                var w = await Task.WhenAny(ready.Task, Task.Delay(30000));
                Ok(w == ready.Task, "plátno sa načítalo vo WebView2");
                form.AddImage(TestPng(800, 500), "Screenshot CI");
                await Task.Delay(800);
                var s = await State(form);
                Ok(s.Long("shots") == 1 && s.Long("w") == 800, "snímka na plátne: " + s);
                // nakreslíme šípku a obdĺžnik cez ukazovateľ (simulované udalosti v stránke)
                await form.Eval(@"(function(){const c=document.getElementById('cv'),r=c.getBoundingClientRect();
                    function ev(t,x,y){c.dispatchEvent(new PointerEvent(t,{clientX:r.left+r.width*x,clientY:r.top+r.height*y,bubbles:true,pointerId:1,button:0,buttons:1}));}
                    ev('pointerdown',.2,.2);ev('pointermove',.5,.5);ev('pointerup',.5,.5);
                    document.querySelector('[data-tool=rect]').click();ev('pointerdown',.6,.6);ev('pointermove',.8,.8);ev('pointerup',.8,.8);})()");
                s = await State(form);
                Ok(s.Long("objs") == 2, "kreslenie na plátne (" + s.Long("objs") + " objekty)");
                var len = await form.Eval("canvasExport().length");
                Ok(long.TryParse(len, out var l) && l > 5000, "export PNG z plátna");
                // kopírovanie cez hostiteľa → schránka
                results.Clear();
                await form.Eval("document.getElementById('copy').click()");
                await Task.Delay(1500);
                var clip = ScreenshotWatcher.ClipboardPng();
                Ok(clip != null && clip.Length > 1000, "Kopírovať → obrázok v schránke", fatal: false);
                Ok(captured.Count == 0, "vlastné kopírovanie sa nezachytí ako nový screenshot");
                if (shotsDir != "") { Directory.CreateDirectory(shotsDir); var pv = await form.CapturePng(); if (pv != null) await File.WriteAllBytesAsync(Path.Combine(shotsDir, "platno.png"), pv); }
                // zachytenie obrázka zo schránky (režim „každý obrázok“)
                watcher.Apply();
                await Task.Delay(300);
                CanvasForm.SetClipboardPng(TestPng(640, 360));
                await Task.Delay(1500);
                Ok(captured.Count == 1, "obrázok v schránke zachytený", fatal: false);
                // zložka Snímky obrazovky
                var dir = ScreenshotWatcher.ScreenshotsFolder();
                Directory.CreateDirectory(dir);
                Settings.S.ShotsFolder = true; watcher.Apply();
                await Task.Delay(300);
                var before = captured.Count;
                var file = Path.Combine(dir, "Snímka obrazovky CI " + DateTime.Now.Ticks + ".png");
                await Task.Delay(4200); // deduplikácia so schránkou (4 s)
                await File.WriteAllBytesAsync(file, TestPng(500, 300));
                await Task.Delay(2500);
                Ok(captured.Count == before + 1, "nový súbor v zložke Snímky obrazovky zachytený", fatal: false);
                try { File.Delete(file); } catch { }
                s = await State(form);
                Ok(s.Long("shots") >= 2, "plátno má " + s.Long("shots") + " snímky", fatal: false);
            }
            catch (Exception ex) { Ok(false, "plátno: " + ex.Message); }
            finally { form.AllowClose = true; form.Close(); }
        };
        form.Shown += (_, _) => t.Start();
        Application.Run(form);
        watcher.Dispose();
    }

    /// <summary>Snímky okien aplikácie (kontrola rozloženia, príručka).</summary>
    private static void WindowShots(string dir)
    {
        Directory.CreateDirectory(dir);
        var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new Size(1, 1), StartPosition = FormStartPosition.Manual, Location = new Point(-50, -50) };
        var t = new System.Windows.Forms.Timer { Interval = 200 };
        t.Tick += async (_, _) =>
        {
            t.Stop();
            try
            {
                await Snap(new LoginForm("https://cloud.demo.sk", "jana@demo.sk"), dir, "prihlasenie");
                await Snap(new SettingsForm(), dir, "nastavenia");
                await Snap(new PairDialog(null), dir, "pridat-zlozku");
                var tmp = Path.Combine(Path.GetTempPath(), "cloud-shot-" + Guid.NewGuid().ToString("N")[..6]);
                Directory.CreateDirectory(tmp);
                Settings.S.Pairs.Add(new SyncPair { Local = tmp, RemoteId = 0, RemotePath = "Môj disk / Screenshoty", UploadDelay = 10, DeleteAfter = true, Initialized = true });
                await Snap(new SyncForm(new SyncEngine()), dir, "synchronizacia");
                File.WriteAllText(Path.Combine(tmp, "faktura.pdf"), new string('x', 120000));
                File.WriteAllText(Path.Combine(tmp, "fotka.jpg"), new string('x', 2400000));
                await Snap(new UploadForm(new[] { tmp }), dir, "nahrat");
                var main = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), Size = new Size(1280, 800) };
                main.Show();
                await Task.Delay(9000);
                var png = await main.CapturePng();
                if (png != null) await File.WriteAllBytesAsync(Path.Combine(dir, "web.png"), png);
                Ok(png != null && png.Length > 10000, "webové rozhranie v okne aplikácie", fatal: false);
                main.AllowClose = true; main.Close();
            }
            catch (Exception ex) { Ok(false, "snímky okien: " + ex.Message, fatal: false); }
            finally { host.Close(); }
        };
        host.Shown += (_, _) => t.Start();
        Application.Run(host);
    }

    private static async Task Snap(Form f, string dir, string name)
    {
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(10, 10);
        f.Show();
        await Task.Delay(2500);
        using var b = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
        b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
        f.Close();
    }

    private static async Task<JsonElement> State(CanvasForm f)
    {
        var raw = await f.Eval("JSON.stringify(canvasState())");
        return JsonDocument.Parse(JsonDocument.Parse(raw).RootElement.GetString() ?? "{}").RootElement.Clone();
    }
}
