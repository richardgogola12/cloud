namespace CloudWin;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run(args);

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("Neočakávaná chyba: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Neočakávaná chyba: " + e.ExceptionObject);
        Settings.Load();

        if (args.Contains("--uninstall")) { Installer.Uninstall(); return 0; }

        using var mutex = new Mutex(true, "CloudWindows-" + Environment.UserName, out bool first);
        if (!first)
        {
            if (!SingleInstance.Send(args.Length > 0 ? args : new[] { "--show" }))
                MessageBox.Show("Cloud už beží (ikona v systémovej lište pri hodinách).", "Cloud");
            return 0;
        }

        // Prvé spustenie stiahnutého .exe: nainštaluje sa do %LOCALAPPDATA%\Programs\Cloud (bez práv administrátora)
        bool portable = Environment.GetEnvironmentVariable("CLOUD_PORTABLE") == "1" || File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));
        if (!Installer.IsInstalled && !portable && !args.Contains("--installed"))
        {
            mutex.ReleaseMutex();
            if (Installer.InstallAndRelaunch(args)) return 0;
        }

        Log.Info("Cloud " + AppInfo.Version + " spustený");
        Application.Run(new TrayApp(args));
        return 0;
    }
}
