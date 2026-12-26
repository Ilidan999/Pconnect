using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Pconnect;

public partial class App : Application
{
    Mutex instanceMutex;
    EventWaitHandle showRequested;
    RegisteredWaitHandle showListener;
    MainWindow main;
    bool pendingShow;

    void ShowExistingWindow()
    {
        if (main == null) { pendingShow = true; return; }
        main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        foreach (Window dialog in main.OwnedWindows)
            if (dialog.IsVisible) { dialog.Activate(); return; }
        main.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        showListener?.Unregister(null);
        showRequested?.Dispose();
        instanceMutex?.Dispose();
        base.OnExit(e);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // разрешаем только один экземпляр приложения
        showRequested = new EventWaitHandle(false, EventResetMode.AutoReset, "Pconnect_ShowWindow");
        instanceMutex = new Mutex(false, "Pconnect_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            showRequested.Set();
            Shutdown();
            return;
        }

        showListener = ThreadPool.RegisterWaitForSingleObject(showRequested,
            (_, _) => Dispatcher.BeginInvoke(new Action(ShowExistingWindow)), null, Timeout.Infinite, false);
        base.OnStartup(e);
        bool isAutostart = e.Args.Contains("--autostart");
        main = new MainWindow();
        MainWindow = main;
        main.Show();
        if (Prefs.Get("StartInTray") && isAutostart && !pendingShow) main.Hide();
    }
}
