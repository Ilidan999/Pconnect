using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static Pconnect.Program;

namespace Pconnect;

static class Program
{
    static int passes;
    internal static void Verify(bool test, string label)
    {
        if (!test) throw new Exception("FAIL " + label);
        Console.WriteLine($"PASS {++passes}  {label}");
    }
    static bool screenshots;
    [STAThread]
    public static int Main(string[] args)
    {
        screenshots = args.Contains("--screenshots");
        if (screenshots) Directory.CreateDirectory("dist/ui-qa/out");
        var files = Directory.CreateTempSubdirectory("Pconnect-ui-");
        try
        {
            ConfigStore.AppDataDir = files.FullName;
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var model = new AppConfig
            {
                defaultProfile = "Happ",
                updateRepo = "offline/example",
                profiles = [
                    new Profile { name="Happ", connect="happ://connect", disconnect="happ://disconnect",
                        adapter="happ-xray", clientPath=@"C:\Apps\Happ\Happ.exe", interferingProcesses=["winws","nfqws","tpws"], interferingServices=["zapret"] },
                    new Profile { name="Работа", connect="vpn on", disconnect="vpn off", adapter="tun-b" }
                ]
            };
            ConfigStore.SaveChecked(model);
            var main = new MainWindow(new PublicIpCheck(Offline.Client), Offline.Ping);
            main.RunChecks(model);
            SettingsWindow.RunChecks(model, main);
            main.FinishChecks();
            Console.WriteLine($"ALL {passes} PASSED");
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
        finally { files.Delete(recursive: true); }
    }

    internal static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    internal static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal static void Capture(Window win, string name, int? width = null, int? height = null)
    {
        var root = (FrameworkElement)win.Content;
        double w = width ?? win.Width, h = height ?? win.Height;
        if (double.IsNaN(h)) h = double.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            root.Measure(new Size(w, h));
            root.Arrange(new Rect(0, 0, w, double.IsInfinity(h) ? root.DesiredSize.Height : h));
            root.UpdateLayout();
            Flush();
        }
        if (root.ActualHeight <= 0 || root.ActualWidth <= 0) throw new Exception($"Missing layout: {name}");
        if (!screenshots) return;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(double.IsInfinity(h) ? root.DesiredSize.Height : h), 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.Fill }, null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
        bmp.Render(dv);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create("dist/ui-qa/out/" + name + ".png");
        encoder.Save(file);
        Console.WriteLine($"  {name}  {bmp.PixelWidth}x{bmp.PixelHeight}");
    }
}

public partial class MainWindow
{
    public void RunChecks(AppConfig model)
    {
        Loaded -= OnLoaded;
        config = model;
        Logo.Source = Ui.LoadLogo();
        SetupTray(visible: false);
        hotkeyReady = true;
        LoadAppearance();
        noAnimation = true;
        ApplyLang();
        RefreshProfiles();
        session.Select(config.SelectedProfile);
        Flush();
        Capture(this, "main");
        Verify(Logo.Source != null && PowerCaption.Text == "Подключить", "Brand and localized action");
        Verify(miSettings.Enabled && miSettings.Text == "Настройки", "Settings are available in the tray");
        Verify(QuickProfile.SelectedItem == current && current.name == "Happ" && miProfiles.DropDownItems.Count == 4, "Main and tray profiles");
        Verify(IpText.Text == "192.0.2.12" && FlagBorder.Visibility == Visibility.Visible, "Public IP and embedded flag");
        Click(HideIpBtn);
        Verify(Prefs.Get("HideIp") && IpText.Text.StartsWith("•") && IpText.ToolTip == null, "Screen privacy");
        Click(HideIpBtn);
        Click(PowerBtn);
        Flush();
        Verify(session.Phase == ConnectionPhase.Connected && Metrics.Visibility == Visibility.Visible, "Connect renders metrics");
        Verify(IpText.Text == "203.0.113.42" && PingText.Text.Contains("42"), "New public address and latency");
        connectedAt = DateTime.UtcNow.AddSeconds(-5438);
        UpdateTimer();
        long frequency = System.Diagnostics.Stopwatch.Frequency;
        Verify(metrics.Sample(new("A", 10, 20, 0)) == null, "Traffic display waits for two readings");
        var rate = metrics.Sample(new("A", 3100010, 400020, frequency));
        Verify(rate?.down == 24800000 && rate?.up == 3200000, "Rates use elapsed time and convert bytes to bits");
        RxText.Text = NetworkMetrics.FormatRate(rate.Value.down);
        TxText.Text = NetworkMetrics.FormatRate(rate.Value.up);
        Verify(metrics.Sample(new("B", 4000000, 900000, 2 * frequency)) == null, "Changing adapters resets rates");
        Verify(metrics.Sample(new("B", 1, 1, 3 * frequency)) == null, "Counter reset does not show a negative rate");
        Verify(metrics.Sample(new("B", 5, 5, 18 * frequency)) == null, "Stale samples after sleep are skipped");
        Verify(NetworkMetrics.FormatRate(128000) == "128 Кбит/с", "Localized rates for low traffic");
        miLang.PerformClick();
        Verify(PingText.Text == "42 ms", "Latency units follow language changes");
        miLang.PerformClick();
        Capture(this, "connected");
        var saveName = current.name;
        current.name = new string('Я', 80);
        UpdateStatus();
        IpText.Text = "2001:0db8:14cc:0333:1111:aaaa:abcd:9876";
        Capture(this, "long");
        Click(CompactBtn);
        Capture(this, "longCompact");
        Verify(IpText.ActualHeight > 25 && SubText.ActualWidth <= SubText.MaxWidth, "Long profile and IPv6 fit the compact view");
        Click(CompactBtn);
        current.name = saveName;
        UpdateStatus();
        RenderIp();
        Click(CompactBtn);
        Capture(this, "compact");
        Verify(compact && Metrics.Visibility == Visibility.Collapsed && Prefs.Get("Compact"), "Compact mode hides metrics");
        Click(CompactBtn);
        QuickProfile.SelectedIndex = 1;
        Flush();
        Verify(ConfigStore.Load().defaultProfile == "Работа" && current.name == "Happ" && QuickProfile.Tag.ToString() == Lang.T("next_profile"), "Next profile does not interrupt the active connection");
        Capture(this, "next");
        WindowsVpn.Fail = true;
        Click(PowerBtn);
        Flush();
        Verify(WindowsVpn.Last == "happ://disconnect" && current.name == "Работа" && session.NeedsRecovery && RetryRestoreBtn.Visibility == Visibility.Visible, "Disconnect pinned profile and show failed recovery");
        Capture(this, "recovery");
        WindowsVpn.Fail = false;
        Click(RetryRestoreBtn);
        Verify(!session.NeedsRecovery && PowerBtn.Visibility == Visibility.Visible, "Retry restores power action");
        miProfiles.DropDownItems[0].PerformClick();
        Verify(QuickProfile.SelectedIndex == 0 && config.SelectedProfile.name == "Happ", "Select profile via tray");
        using (Offline.LockConfig()) QuickProfile.SelectedIndex = 1;
        Verify(QuickProfile.SelectedIndex == 0 && current.name == "Happ", "Profile selection rolls back on write failure");
        WindowsVpn.Wait = true;
        Click(PowerBtn);
        Verify(PowerBtn.IsEnabled && !QuickProfile.IsEnabled && !miProfiles.Enabled && !miSettings.Enabled && session.Busy, "Busy UI still supports cancellation");
        noAnimation = false;
        AnimatePower();
        Capture(this, "busy");
        noAnimation = true;
        Click(PowerBtn);
        Flush();
        Verify(!session.Busy && !session.HasRecovery && QuickProfile.IsEnabled, "Cancelled operation releases UI");
        Verify(!StatusBlock.HasAnimatedProperties && PowerHost.RenderTransform.Value.IsIdentity,
            "Disabling motion clears pending status and scale animations");
        WindowsVpn.Wait = false;
        Click(LogBtn);
        Capture(this, "log");
        Click(LogBtn);
        miLang.PerformClick();
        Verify(StatusText.Text == "Disconnected" && miProfiles.Text == "VPN profiles", "Tray language updates the window");
        Capture(this, "english");
        miLang.PerformClick();
        manualIp = true;
        ip.Clear();
        int calls = Offline.Requests;
        Click(PowerBtn);
        Verify(Offline.Requests == calls && IpText.Text == "—", "Manual IP mode skips automatic checks");
        Click(IpBtn);
        Verify(Offline.Requests > calls && IpText.Text == "203.0.113.42", "Manual IP request");
    }
    public void FinishChecks()
    {
        Click(PowerBtn);
        config = new AppConfig();
        RefreshProfiles();
        session.Select(null);
        Capture(this, "onboarding");
        Verify(QuickProfile.Visibility == Visibility.Collapsed && FirstProfileBtn.Visibility == Visibility.Visible, "First profile creation path");
        Close();
    }
}
public partial class SettingsWindow
{
    internal static void RunChecks(AppConfig model, MainWindow owner)
    {
        var s = new SettingsWindow(model);
        s.main = owner;
        s.originalStartup = false;
        s.FAutostart.IsEnabled = true;
        s.FAutostart.IsChecked = false;
        Verify(!s.Changed && s.Nav.SelectedIndex == 0, "General settings initially clean");
        for (int i = 0; i < 7; i++)
        {
            s.Nav.SelectedIndex = i;
            Capture(s, "settings" + i);
            Verify(s.pages.Count(x => x.Visibility == Visibility.Visible) == 1, "Settings section " + i);
        }
        s.Nav.SelectedIndex = 1;
        Capture(s, "narrow", 670, 455);
        Verify(s.Sidebar.ActualWidth < 100 && s.SectionScroll.ScrollableHeight > 0, "Narrow settings leave room for the editor");
        Capture(s, "normal");
        Verify(s.SectionScroll.ScrollableHeight == 0, "Profile fields fit without scrolling");
        s.ProfileCombo.SelectedIndex = 1;
        Verify(!s.Changed && s.draft.Default.name == "Happ", "Editing a different profile does not select it as default");
        s.FName.Text = "Офис";
        s.FConnect.Text = "one";
        s.ProfileCombo.SelectedIndex = 0;
        s.FName.Text = "Дом";
        s.ProfileCombo.SelectedIndex = 1;
        Verify(s.FConnect.Text == "one" && s.draft.Config.defaultProfile == "Дом" && model.defaultProfile == "Happ", "Independent edits and rename in draft");
        Click(s.CloneBtn);
        Verify(s.current.name == "Офис — копия" && s.FConnect.Text == "one" && s.draft.Profiles.Count == 3, "Clone keeps unsaved fields");
        Click(s.DefaultBtn);
        Verify(s.draft.Default == s.current, "Explicit default selection");
        Click(s.DelBtn);
        Verify(s.draft.Profiles.Count == 2 && s.draft.Default == s.current, "Delete default selects a valid fallback");
        Click(s.AddBtn);
        Verify(s.FName.Text == "Новый профиль" && s.FConnect.Text == "" && s.draft.Profiles.Count == 3, "Creation starts with a clean form");
        s.FName.Text = "дом";
        s.SaveAsync().GetAwaiter().GetResult();
        Verify(!s.Saved && Ui.Last == Lang.T("invalid_profile_name"), "Duplicate name blocks save");
        s.FName.Text = "Резерв";
        s.FHideIp.IsChecked = true;
        s.RbBlue.IsChecked = true;
        s.RbEn.IsChecked = true;
        Flush();
        Verify(s.English && s.Title == "Settings" && !Prefs.Get("Lang") && Prefs.GetStr("Accent", "violet") == "violet", "Language and accent preview without persistence");
        Capture(s, "settingsEN");
        s.Close();
        Verify(!s.Saved && s.ClosePrompt.Visibility == Visibility.Visible, "Closing dirty settings prompts before losing edits");
        Capture(s, "prompt");
        Click(s.BackBtn);
        Verify(s.Editor.IsEnabled && s.ClosePrompt.Visibility == Visibility.Collapsed && s.FName.Text == "Резерв", "Back preserves unsaved fields");
        var confirmation = new NoticeWindow(null, Lang.T("delete"), string.Format(Lang.T("delete_confirm"), "Резерв"), true, false);
        Capture(confirmation, "confirm");
        Verify(confirmation.Reject.Visibility == Visibility.Visible && !confirmation.Accept.IsDefault, "Deletion dialog avoids accepting with an accidental Enter");
        confirmation.Close();
        s.RbRu.IsChecked = true;
        s.FAutostart.IsChecked = true;
        Prefs.FailKey = "HideIp";
        s.FSound.IsChecked = false;
        s.SaveAsync().GetAwaiter().GetResult();
        Verify(!s.Saved && !Prefs.Get("MuteSound"), "Preference write error rolls back earlier writes");
        Prefs.FailKey = null;
        Autostart.Fail = true;
        s.SaveAsync().GetAwaiter().GetResult();
        Verify(!s.Saved && !Prefs.Get("HideIp") && Ui.Last == Lang.T("autostart_failed"), "Task failure keeps draft open");
        Autostart.Fail = false;
        using (Offline.LockConfig()) s.SaveAsync().GetAwaiter().GetResult();
        Verify(!s.Saved && !Prefs.Get("HideIp") && !Autostart.Enabled && ConfigStore.Load().defaultProfile == "Happ", "File save error rolls back startup and preferences");
        s.SaveAsync().GetAwaiter().GetResult();
        Verify(s.Saved && Prefs.Get("HideIp") && Prefs.GetStr("Accent") == "blue" && Autostart.Enabled &&
            ConfigStore.Load().profiles.Count == 3 && ConfigStore.Load().defaultProfile == "Офис", "Explicit save persists settings and default");
        var c = new SettingsWindow(ConfigStore.Load(), true);
        c.FName.Text = "Discarded"; c.FHideIp.IsChecked = false;
        c.Discard();
        Verify(!c.Saved && Prefs.Get("HideIp") && ConfigStore.Load().defaultProfile == "Офис", "Cancel leaves previous values unchanged");
        var empty = new SettingsWindow(new AppConfig(), true);
        Capture(empty, "empty");
        Verify(empty.EmptyHint.Visibility == Visibility.Visible && empty.AddBtn.IsEnabled, "No profile settings fallback");
        Click(empty.AddBtn);
        Verify(empty.FName.Text == "Новый профиль" && empty.current == empty.draft.Default && !empty.DelBtn.IsEnabled, "First profile becomes default");
        empty.Discard();
    }
}
