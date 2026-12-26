using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Pconnect;

public partial class MainWindow : Window
{
    AppConfig config;
    readonly ConnectionSession session;
    readonly PublicIpCheck ip;
    IPAddress baseline;
    Profile current => session.Current;
    ConnectionPhase? displayedPhase;
    Profile displayedProfile;
    CancellationTokenSource connectedWork;
    string backgroundWarning;
    internal event Action DiagnosticsChanged;
    internal string IpHintKey { get; private set; }
    internal bool CheckingIp => ip.Result.Status == IpStatus.Checking;
    internal Profile ActiveProfile => session.Phase == ConnectionPhase.Connected ? current : null;
    internal string DiagnosticAdapter => current?.adapter;
    internal string DiagnosticStatus => session.Notice == "adapter_unavailable" ? "status_unknown" : StatusKey();
    bool settingsOpen;
    bool exiting;
    bool detectingAdapter;
    bool configuringRoute;
    System.Windows.Forms.NotifyIcon tray;
    System.Windows.Forms.ToolStripMenuItem miStatus, miToggle, miOpen, miLang, miExit, miSettings;
    System.Drawing.Icon iconGreen, iconGray;
    DispatcherTimer guard, ticker;
    bool logExpanded = false;
    DateTime? connectedAt = null;
    string lastStatus = "";

    readonly NetworkMetrics metrics = new();
    readonly Func<CancellationToken, Task<long?>> ping;
    long? latency;
    bool sampling;
    int sampleGeneration;
    CancellationTokenSource pingCheck;
    System.Windows.Forms.ToolStripMenuItem miProfiles;
    bool updatingProfiles;
    bool compact, hideIp, noAnimation, manualIp;
    string accent;
    double logHeight = 178;
    bool hotkeyReady;

    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

    void SetConnectionDetail(string key = null)
    {
        ConnectionDetail.Text = key == null ? "" : Lang.T(key);
        Alert.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
    }

    public MainWindow() : this(new PublicIpCheck(), NetworkMetrics.PingAsync) { }

    internal MainWindow(PublicIpCheck addressCheck, Func<CancellationToken, Task<long?>> ping)
    {
        InitializeComponent();
        ip = addressCheck;
        this.ping = ping;
        session = new ConnectionSession(new WindowsVpn(HideClientWindow), Log);
        session.Changed += OnConnectionChanged;
        ip.Changed += RenderIp;
        Appearance.FitToScreen(this);
        QuickProfile.SelectionChanged += (s, e) =>
        {
            if (!updatingProfiles && QuickProfile.SelectedItem is Profile profile) ChooseProfile(profile);
        };
        FirstProfileBtn.Click += (s, e) => OpenSettings(true);
        ManageBtn.Click += (s, e) => OpenSettings(true);
        CompactBtn.Click += (s, e) =>
        {
            if (SavePreference("Compact", !compact))
            {
                compact = !compact;
                ApplyLayout();
            }
        };
        HideIpBtn.Click += (s, e) =>
        {
            if (SavePreference("HideIp", !hideIp))
            {
                hideIp = !hideIp;
                RenderIp();
            }
        };
        CopyIpBtn.Click += (s, e) =>
        {
            if (ip.Result.Address == null) return;
            try
            {
                Clipboard.SetText(ip.Result.Address.ToString());
                Ui.ShowToast("Pconnect", Lang.T("copied"), "#42C9A8");
            }
            catch (Exception ex) { Log(ex.Message); SetConnectionDetail("copy_failed"); }
        };
        LogGrip.DragDelta += (s, e) =>
        {
            logHeight = Math.Clamp(logHeight + e.VerticalChange, 118, 480);
            LogCard.Height = logHeight;
        };
        RetryRestoreBtn.Click += async (s, e) => await session.RetryRestoreAsync();
        PowerBtn.Click += async (s, e) => await ToggleConnectionAsync();
        HappBtn.Click += (s, e) => OpenClient();
        IpBtn.Click += async (s, e) => await CheckIpAsync();
        LogBtn.Click += (s, e) => ToggleLog();
        ClearLogBtn.Click += (s, e) => ClearLog();
        CopyLogBtn.Click += (s, e) => CopyLog();
        SettingsBtn.Click += (s, e) => OpenSettings();
        MinBtn.Click += (s, e) => Hide();
        CloseBtn.Click += (s, e) => Hide();
        Surface.MouseLeftButtonDown += OnDrag;
        Loaded += OnLoaded;
        Closing += (s, e) =>
        {
            if (!exiting && session.Phase == ConnectionPhase.Connected && session.HasRecovery)
            {
                e.Cancel = true;
                exiting = true;
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    if (Ui.ShowConfirm(this, Lang.T("disconnect_on_exit"), "Pconnect"))
                        await session.DisconnectAsync();
                    else Close();
                }));
                return;
            }
            if (!session.Busy) return;
            e.Cancel = true;
            exiting = true;
            session.Cancel();
        };
        Closed += (s, e) =>
        {
            exiting = true;
            guard?.Stop();
            ticker?.Stop();
            connectedWork?.Cancel();
            pingCheck?.Cancel();
            ip.Clear();
            tray?.ContextMenuStrip?.Dispose();
            tray?.Dispose();
            iconGray?.Dispose();
            iconGreen?.Dispose();
        };
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        config = ConfigStore.Load();
        var chosen = config.SelectedProfile;
        if (chosen != null && chosen.connect.StartsWith("happ://", StringComparison.OrdinalIgnoreCase) &&
            !File.Exists(chosen.clientPath))
        {
            var detected = ConfigStore.DetectClientPath();
            if (!string.IsNullOrEmpty(detected))
            {
                chosen.clientPath = detected;
                ConfigStore.Save(config);
            }
        }

        var logoImg = Ui.LoadLogo();
        if (logoImg != null) Logo.Source = logoImg;

        SetupTray();
        SetupAnim();
        SetupGuard();
        RegisterGlobalHotkey();
        LoadAppearance();
        ApplyLang();
        RefreshProfiles();
        session.Select(chosen, ConfigStore.PreviousSession(config));
        if (current != null) Log("Pconnect готов. Профиль: " + current.name);

        if (!string.IsNullOrWhiteSpace(config.updateRepo))
            _ = CheckUpdatesAsync(config.updateRepo);
    }

    bool SavePreference(string name, bool value)
    {
        try { Prefs.Set(name, value); return true; }
        catch (Exception ex) { Log(ex.Message); SetConnectionDetail("save_failed"); return false; }
    }

    void LoadAppearance()
    {
        hideIp = Prefs.Get("HideIp");
        compact = Prefs.Get("Compact");
        noAnimation = Prefs.Get("ReduceMotion") || !SystemParameters.ClientAreaAnimation;
        accent = Prefs.GetStr("Accent", "violet");
        manualIp = Prefs.Get("ManualIp");
        ApplyLayout();
    }

    void ApplyLayout()
    {
        Waves.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Hero.Margin = compact ? new Thickness(23, 12, 22, 18) : new Thickness(0, 0, 0, 18);
        PowerHost.Width = PowerHost.Height = compact ? 74 : 148;
        Grid.SetColumnSpan(PowerHost, compact ? 1 : 2);
        Grid.SetColumn(StatusBlock, compact ? 1 : 0);
        Grid.SetRow(StatusBlock, compact ? 0 : 1);
        Grid.SetColumnSpan(StatusBlock, compact ? 1 : 2);
        StatusBlock.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        StatusBlock.Margin = compact ? new Thickness(16, 0, 0, 0) : new Thickness(0);
        StatusText.FontSize = compact ? 17 : 21;
        SubText.MaxWidth = compact ? 164 : 280;
        UpdatePowerLabel();
        CompactBtn.Content = compact ? "\uE740" : "\uE73F";
        CompactBtn.ToolTip = Lang.T(compact ? "expand" : "compact");
        Metrics.Visibility = !compact && session.Phase == ConnectionPhase.Connected ? Visibility.Visible : Visibility.Collapsed;
        ResetRates();
        ApplyLogState();
    }

    void ApplyLogState()
    {
        LogCard.Visibility = logExpanded ? Visibility.Visible : Visibility.Collapsed;
        LogCard.Height = logHeight;
        LogChevron.Text = logExpanded ? "\uE70E" : "\uE70D";
        if (logExpanded) LogBox.ScrollToEnd();
    }

    void ToggleLog()
    {
        logExpanded = !logExpanded;
        ApplyLogState();
    }

    void ApplyLang()
    {
        RenderIp();
        LogCaption.Text = LogLabel.Text = Lang.T("log");
        ClearLogBtn.ToolTip = Lang.T("clear_log");
        CopyLogBtn.ToolTip = CtxCopy.Header = Lang.T("copy_log");
        CtxSelectAll.Header = Lang.T("select_all");
        HappLabel.Text = Lang.T("open_vpn");
        IpBtn.ToolTip = Lang.T("check_ip");
        CopyIpBtn.ToolTip = Lang.T("copy_ip");
        CompactBtn.ToolTip = Lang.T(compact ? "expand" : "compact");
        SettingsBtn.ToolTip = Lang.T("settings");
        ManageBtn.ToolTip = Lang.T("manage_profiles");
        FirstProfileBtn.Content = Lang.T("set_up_profile");
        RetryText.Text = Lang.T("restore_short");
        RxLabel.Text = Lang.T("download");
        TxLabel.Text = Lang.T("upload");
        PingLabel.Text = Lang.T("ping");
        PingText.ToolTip = Lang.T("ping_help");
        RenderLatency();
        MinBtn.ToolTip = Lang.T("minimize");
        CloseBtn.ToolTip = Lang.T("close");
        if (tray != null)
        {
            miOpen.Text = Lang.T("open_app");
            miSettings.Text = Lang.T("settings");
            miExit.Text = Lang.T("exit");
            miLang.Checked = Lang.English;
            miProfiles.Text = Lang.T("profiles");
        }
    }

    void RefreshProfiles()
    {
        updatingProfiles = true;
        try
        {
            QuickProfile.ItemsSource = config.profiles;
            QuickProfile.SelectedItem = config.SelectedProfile;
            ManageTools.Visibility = QuickProfile.Visibility = config.profiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FirstProfileBtn.Visibility = config.profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { updatingProfiles = false; }

        if (miProfiles == null) return;
        var oldItems = miProfiles.DropDownItems.Cast<System.Windows.Forms.ToolStripItem>().ToArray();
        miProfiles.DropDownItems.Clear();
        foreach (var item in oldItems) item.Dispose();
        foreach (var profile in config.profiles)
        {
            var item = new System.Windows.Forms.ToolStripMenuItem(profile.name.Replace("&", "&&"))
                { Checked = profile == config.SelectedProfile };
            item.Click += (s, e) => ChooseProfile(profile);
            miProfiles.DropDownItems.Add(item);
        }
        if (config.profiles.Count > 0) miProfiles.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
        miProfiles.DropDownItems.Add(Lang.T("manage_profiles"), null, (s, e) =>
        {
            Show();
            Activate();
            OpenSettings(true);
        });
    }

    void ChooseProfile(Profile profile)
    {
        if (profile == config.SelectedProfile) return;
        var previous = config.defaultProfile;
        if (!session.Busy && !settingsOpen && !exiting)
        {
            try
            {
                config.defaultProfile = profile.name;
                ConfigStore.SaveChecked(config);
            }
            catch (Exception ex)
            {
                config.defaultProfile = previous;
                Log(ex.Message);
                SetConnectionDetail("save_failed");
                RefreshProfiles();
                return;
            }
            session.Select(profile);
        }
        RefreshProfiles();
    }

    async System.Threading.Tasks.Task CheckUpdatesAsync(string repo)
    {
        var ver = typeof(App).Assembly.GetName().Version.ToString(3);
        var res = await UpdateChecker.CheckAsync(repo, ver);
        if (res.version == null || exiting || settingsOpen) return;

        async Task OpenReleaseAsync()
        {
            if (Uri.TryCreate(res.releaseUrl, UriKind.Absolute, out var page) && page.Scheme == "https" &&
                Ui.ShowConfirm(this, Lang.T("release_page"), "Pconnect"))
                await Task.Run(() => Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true }));
        }

        string installer = null;
        try
        {
            if (string.IsNullOrEmpty(res.downloadUrl)) { await OpenReleaseAsync(); return; }
            if (!Ui.ShowConfirm(this, Lang.T("update_available") + ": " + res.version + ". " + Lang.T("update_now"), "Pconnect")) return;
            Ui.ShowToast("Pconnect", Lang.T("downloading_update"), "#8B5CF6");
            installer = await DownloadInstallerAsync(res.downloadUrl);
            if (installer == null) throw new IOException(Lang.T("update_download_failed"));
            using var locked = File.Open(installer, FileMode.Open, FileAccess.Read, FileShare.Read);
            await PowerShell.RunAsync("Authenticode", """
                $app = Get-AuthenticodeSignature -LiteralPath $env:PCONNECT_APP
                $setup = Get-AuthenticodeSignature -LiteralPath $env:PCONNECT_SETUP
                if ($app.Status -ne 'Valid' -or $setup.Status -ne 'Valid' -or
                    $app.SignerCertificate.Thumbprint -ne $setup.SignerCertificate.Thumbprint) { throw 'Publisher verification failed' }
                """, new() { ["PCONNECT_APP"] = Environment.ProcessPath, ["PCONNECT_SETUP"] = installer });
            if (session.Busy || exiting || settingsOpen) throw new InvalidOperationException(Lang.T("busy_update"));
            using var setup = Process.Start(new ProcessStartInfo(installer, "/SILENT /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true })
                ?? throw new IOException(Lang.T("update_error"));
        }
        catch (Exception ex)
        {
            if (installer != null) try { File.Delete(installer); } catch (Exception cleanup) { Log(cleanup.Message); }
            Log(Lang.T("update_error") + " " + ex.Message);
            Ui.ShowMessage(this, Lang.T("update_error"), warning: true);
            if (installer != null) try { await OpenReleaseAsync(); } catch (Exception error) { Log(error.Message); }
            return;
        }
        Application.Current.Shutdown();
    }

    async System.Threading.Tasks.Task<string> DownloadInstallerAsync(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        try
        {
            var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Pconnect-Update-" + Guid.NewGuid().ToString("N") + ".exe");
            Log("Скачивание обновления...");
            using var hc = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            hc.DefaultRequestHeaders.UserAgent.ParseAdd("Pconnect");
            using var stream = await hc.GetStreamAsync(url);
            try
            {
                using var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                await stream.CopyToAsync(output, deadline.Token);
            }
            catch { File.Delete(tmp); throw; }
            Log("Обновление скачано.");
            return tmp;
        }
        catch
        {
            return null;
        }
    }

    // ---------- перетаскивание ----------
    void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        // Only drag on empty space. Popups and text selection have their own mouse capture.
        var node = e.OriginalSource as DependencyObject;
        while (node != null && node != Surface)
        {
            if (node is Control and not ScrollViewer) return;
            node = node is Visual ? VisualTreeHelper.GetParent(node)
                : node is ContentElement content ? ContentOperations.GetParent(content) : null;
        }
        if (node == Surface) DragMove();
    }

    // ---------- трей ----------
    void SetupTray(bool visible = true)
    {
        iconGreen = MakeIcon("#22C55E");
        iconGray = MakeIcon("#6B7280");

        tray = new System.Windows.Forms.NotifyIcon { Icon = iconGray, Text = "Pconnect", Visible = visible };

        miStatus = new System.Windows.Forms.ToolStripMenuItem(Lang.T("disconnected")) { Enabled = false };
        miToggle = new System.Windows.Forms.ToolStripMenuItem(Lang.T("connect"));
        miOpen = new System.Windows.Forms.ToolStripMenuItem(Lang.T("open_app"));
        miSettings = new System.Windows.Forms.ToolStripMenuItem(Lang.T("settings"));
        miLang = new System.Windows.Forms.ToolStripMenuItem("English") { Checked = Lang.English };
        miProfiles = new System.Windows.Forms.ToolStripMenuItem(Lang.T("profiles"));
        miExit = new System.Windows.Forms.ToolStripMenuItem(Lang.T("exit"));

        miToggle.Click += async (s, e) =>
        {
            if (session.NeedsRecovery) await session.RetryRestoreAsync();
            else await ToggleConnectionAsync();
        };
        miOpen.Click += (s, e) => { Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); };
        miSettings.Click += (s, e) => { Show(); Activate(); OpenSettings(); };
        miLang.Click += (s, e) => { if (SavePreference("Lang", !Lang.English)) { ApplyLang(); RefreshProfiles(); UpdateStatus(); } };
        miExit.Click += (s, e) => Close();
        tray.DoubleClick += (s, e) => { Show(); Activate(); };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        if (!SystemParameters.HighContrast)
        {
            menu.Renderer = new TrayRenderer();
            miProfiles.DropDown.Renderer = menu.Renderer;
        }
        menu.Items.Add(miStatus);
        menu.Items.Add(miToggle);
        menu.Items.Add(miProfiles);
        menu.Items.Add(miOpen);
        menu.Items.Add(miSettings);
        menu.Items.Add(miLang);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(miExit);
        tray.ContextMenuStrip = menu;
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    static System.Drawing.Icon MakeIcon(string hex)
    {
        using var bmp = new System.Drawing.Bitmap(16, 16);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var br = new System.Drawing.SolidBrush(System.Drawing.ColorTranslator.FromHtml(hex)))
                g.FillEllipse(br, 1, 1, 14, 14);
        }
        var handle = bmp.GetHicon();
        try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    void SetupAnim()
    {
        ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        ticker.Tick += async (s, e) =>
        {
            UpdateTimer();
            if (sampling || !Metrics.IsVisible || current == null) return;
            sampling = true;
            int generation = sampleGeneration;
            string adapter = current.adapter;
            try
            {
                var counters = await Task.Run(() => NetworkMetrics.Read(adapter));
                if (exiting || generation != sampleGeneration || !Metrics.IsVisible) return;
                var speed = metrics.Sample(counters);
                RxText.Text = speed.HasValue ? NetworkMetrics.FormatRate(speed.Value.down) : "—";
                TxText.Text = speed.HasValue ? NetworkMetrics.FormatRate(speed.Value.up) : "—";
            }
            catch (Exception ex) { Debug.WriteLine(ex); ResetRates(); }
            finally { sampling = false; }
        };
        ticker.Start();
    }

    void ResetRates()
    {
        sampleGeneration++;
        metrics.Reset();
        RxText.Text = TxText.Text = "—";
    }

    void UpdateTimer()
    {
        if (connectedAt != null && session.Phase == ConnectionPhase.Connected)
        {
            var ts = DateTime.UtcNow - connectedAt.Value;
            TimerText.Text = ((int)ts.TotalHours).ToString("D2") + ":" + ts.Minutes.ToString("D2") + ":" + ts.Seconds.ToString("D2");
        }
        else if (TimerText.Text.Length > 0)
        {
            TimerText.Text = "";
        }
    }

    void SetupGuard()
    {
        guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        guard.Tick += async (s, e) => await MonitorAsync();
        guard.Start();
    }

    bool monitoring;
    bool clientWasMissing;

    async Task MonitorAsync()
    {
        if (monitoring || session.Busy || current == null || exiting) return;
        monitoring = true;
        try
        {
            var dropped = await session.PollAsync();
            if (exiting || settingsOpen || !Prefs.Get("KillSwitch")) return;
            if (dropped != null && session.Phase == ConnectionPhase.Idle && !session.NeedsRecovery)
            {
                if (Ui.ShowConfirm(this, Lang.T("reconnect_confirm"), "Pconnect"))
                    await session.ConnectAsync(dropped);
                return;
            }
            if (session.Phase != ConnectionPhase.Connected) return;
            var missing = !ClientRunning();
            if (missing && !clientWasMissing && Ui.ShowConfirm(this, Lang.T("reopen_client"), "Pconnect"))
                OpenClient();
            clientWasMissing = missing;
        }
        finally { monitoring = false; }
    }

    void RegisterGlobalHotkey()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            if (!RegisterHotKey(h, 1, 0x4006, 0x56)) // Ctrl+Shift+V, MOD_NOREPEAT
            {
                Log("Не удалось зарегистрировать горячую клавишу.");
                return;
            }
            var src = HwndSource.FromHwnd(h);
            src.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg == 0x0312 && wParam.ToInt32() == 1)
                {
                    Dispatcher.BeginInvoke(new Action(async () => await ToggleConnectionAsync()));
                }
                return IntPtr.Zero;
            });
            hotkeyReady = true;
            Log("Горячая клавиша Ctrl+Shift+V включена.");
        }
        catch { Log("Не удалось зарегистрировать горячую клавишу."); }
    }

    // ---------- утилиты ----------

    void UpdatePowerLabel()
    {
        bool iconOnly = compact || (session.Busy && session.Phase != ConnectionPhase.Connecting);
        PowerCaption.Visibility = iconOnly ? Visibility.Collapsed : Visibility.Visible;
        RetryText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        PowerGlyph.Margin = iconOnly ? new Thickness(0) : new Thickness(0, 1, 0, 6);
    }

    void AnimatePower()
    {
        var rotation = (RotateTransform)Prog.RenderTransform;
        rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        Prog.Visibility = session.Busy && !noAnimation ? Visibility.Visible : Visibility.Collapsed;
        if (Prog.Visibility == Visibility.Visible)
            rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.05))
                { RepeatBehavior = RepeatBehavior.Forever });
        if (noAnimation)
        {
            StatusBlock.BeginAnimation(OpacityProperty, null);
            PowerHost.RenderTransform = Transform.Identity;
            lastStatus = StatusText.Text;
            return;
        }
        if (lastStatus == StatusText.Text) return;
        lastStatus = StatusText.Text;
        StatusBlock.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(240)));
        PowerHost.RenderTransformOrigin = new Point(.5, .5);
        var scale = new ScaleTransform();
        PowerHost.RenderTransform = scale;
        var lift = new DoubleAnimation(.93, 1, TimeSpan.FromMilliseconds(270))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, lift);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, lift);
    }

    void Log(string msg)
    {
        try
        {
            var line = DateTime.Now.ToString("dd.MM HH:mm:ss") + "  " + msg;
            var para = new Paragraph { Margin = new Thickness(0) };
            para.Inlines.Add(new Run(line) { Foreground = new SolidColorBrush(LogColor(msg)) });
            LogBox.Document.Blocks.Add(para);
            while (LogBox.Document.Blocks.Count > 500)
                LogBox.Document.Blocks.Remove(LogBox.Document.Blocks.FirstBlock);
            LogBox.ScrollToEnd();
            // дублируем журнал в файл для диагностики
            try
            {
                Directory.CreateDirectory(ConfigStore.AppDataDir);
                File.AppendAllText(Path.Combine(ConfigStore.AppDataDir, "journal.log"), line + Environment.NewLine);
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
        catch { }
    }

    internal void ClearLog()
    {
        LogBox.Document.Blocks.Clear();
        try { File.WriteAllText(Path.Combine(ConfigStore.AppDataDir, "journal.log"), ""); }
        catch (Exception ex) { Log(ex.Message); }
    }

    internal void CopyLog()
    {
        try
        {
            var range = new TextRange(LogBox.Document.ContentStart, LogBox.Document.ContentEnd);
            Clipboard.SetText(range.Text);
            Ui.ShowToast("Pconnect", Lang.T("copied"), "#22C55E");
        }
        catch (Exception ex) { Log("Ошибка: " + ex.Message); }
    }

    void CtxCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (LogBox.Selection != null && !LogBox.Selection.IsEmpty)
                LogBox.Copy();
            else
                CopyLog();
        }
        catch (Exception ex) { Log("Ошибка: " + ex.Message); }
    }

    void CtxSelectAll_Click(object sender, RoutedEventArgs e)
    {
        try { LogBox.SelectAll(); } catch { }
    }

    static Color LogColor(string msg)
    {
        var m = (msg ?? "").ToLower();
        if (m.Contains("ошибк") || m.Contains("не удалось") || m.Contains("не найден"))
            return Color.FromRgb(0xFF, 0x6B, 0x6B); // красный — ошибка
        if (m.Contains("обрыв") || m.Contains("разорван") || m.Contains("переподключ"))
            return Color.FromRgb(0xFF, 0xB0, 0x4D); // оранжевый — предупреждение
        if (m.Contains("готов") || m.Contains("поднят") || m.Contains("включена") || m.Contains("отключены")
            || m.Contains("возвращены") || m.Contains("определ") || m.Contains("найден") || m.Contains("перезапущены") || m.Contains("успешно"))
            return Color.FromRgb(0x4A, 0xDE, 0x80); // зелёный — успех
        return Color.FromRgb(0xB8, 0xC0, 0xCC); // серый — обычное
    }

    bool ClientRunning()
    {
        try
        {
            if (current == null || string.IsNullOrEmpty(current.clientPath)) return true;
            var name = Path.GetFileNameWithoutExtension(current.clientPath);
            if (string.IsNullOrEmpty(name)) return true;
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            return processes.Length > 0;
        }
        catch { return true; }
    }

    internal async Task CheckIpAsync()
    {
        if (session.Busy || configuringRoute || ip.Result.Status == IpStatus.Checking) return;
        bool connected = session.Phase == ConnectionPhase.Connected;
        if (connected) _ = MeasurePingAsync();
        await ip.RefreshAsync(connected, baseline);
    }

    async Task MeasurePingAsync()
    {
        pingCheck?.Cancel();
        using var check = new CancellationTokenSource();
        pingCheck = check;
        latency = null;
        RenderLatency();
        try
        {
            var value = await ping(check.Token);
            if (pingCheck == check && !check.IsCancellationRequested) latency = value;
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        finally
        {
            if (pingCheck == check)
            {
                pingCheck = null;
                RenderLatency();
            }
        }
    }

    void RenderLatency() => PingText.Text = pingCheck != null ? "…" :
        latency.HasValue ? latency + " " + Lang.T("ms") : "—";

    void RenderIp()
    {
        var result = ip.Result;
        bool available = result.Address != null;
        IpText.Text = available ? hideIp ? "•••.•••.•••.•••" : result.Address.ToString()
            : result.Status == IpStatus.Checking ? Lang.T("checking_ip") : "—";
        IpText.ToolTip = available && !hideIp ? result.Address.ToString() : null;
        CountryText.Text = string.IsNullOrEmpty(result.Location) ? Lang.T("public_ip")
            : hideIp ? result.Country : result.Location;
        HideIpBtn.ToolTip = Lang.T(hideIp ? "show_ip" : "hide_ip");
        HideIpBtn.Content = hideIp ? "\uE890" : "\uE7B3";
        CopyIpBtn.IsEnabled = available;
        LoadFlag(result.Country);
        Globe.Visibility = FlagBorder.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        string hint = result.Status switch
        {
            IpStatus.Changed => "ip_changed",
            IpStatus.Unchanged => "ip_unchanged",
            IpStatus.NoBaseline => "ip_no_baseline",
            IpStatus.Unavailable => "ip_failed",
            _ => null
        };
        if (configuringRoute) hint = "routing";
        IpHintKey = session.Busy ? null : hint;
        HintText.Visibility = IpHintKey == null ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = IpHintKey == null ? "" : Lang.T(IpHintKey);
        IpBtn.IsEnabled = !session.Busy && !configuringRoute && result.Status != IpStatus.Checking;
        DiagnosticsChanged?.Invoke();
    }

    void LoadFlag(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            FlagBorder.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            code = code.ToLower();
            var asm = typeof(App).Assembly;
            var stream = asm.GetManifestResourceStream("Pconnect.Flags." + code + ".png");
            if (stream == null)
            {
                var name = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("." + code + ".png", StringComparison.OrdinalIgnoreCase));
                stream = name == null ? null : asm.GetManifestResourceStream(name);
            }
            if (stream == null)
            {
                FlagBorder.Visibility = Visibility.Collapsed;
                return;
            }
            using (stream)
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                FlagImg.Source = bmp;
            }
            FlagBorder.Visibility = Visibility.Visible;
        }
        catch
        {
            FlagBorder.Visibility = Visibility.Collapsed;
        }
    }

    async void OpenClient()
    {
        var profile = current;
        if (!File.Exists(profile?.clientPath))
        {
            SetConnectionDetail("invalid_client_path");
            return;
        }
        try
        {
            using var client = Process.Start(new ProcessStartInfo(profile.clientPath) { UseShellExecute = true });
            await Task.Delay(500);
            if (current == profile) ShowClientWindow();
        }
        catch (Exception ex)
        {
            Log(ex.Message);
            SetConnectionDetail("invalid_client_path");
        }
    }

    // применяет действие ко всем окнам процесса VPN-клиента (включая скрытые)
    void ForEachClientWindow(Action<IntPtr> action)
    {
        try
        {
            if (current == null || string.IsNullOrEmpty(current.clientPath)) return;
            var name = Path.GetFileNameWithoutExtension(current.clientPath);
            if (string.IsNullOrEmpty(name)) return;
            var pids = Process.GetProcessesByName(name).Select(p => p.Id).ToHashSet();
            if (pids.Count == 0) return;
            EnumWindows((hWnd, lParam) =>
            {
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pids.Contains((int)pid))
                {
                    var sb = new System.Text.StringBuilder(256);
                    GetWindowText(hWnd, sb, 256);
                    if (sb.Length > 0) action(hWnd); // только окна с заголовком (не служебные)
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
    }

    void HideClientWindow()
    {
        ForEachClientWindow(h => ShowWindow(h, 0)); // SW_HIDE — полностью скрыть
    }

    void ShowClientWindow()
    {
        ForEachClientWindow(h => ShowWindow(h, 5)); // SW_SHOW
    }

    static readonly string[] BrowserNames = { "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "browser", "yandex" };

    static bool BrowsersRunning()
    {
        foreach (var name in BrowserNames)
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) return true;
        }
        return false;
    }

    async Task RestartBrowsersAsync()
    {
        try
        {
            int restarted = 0;
            foreach (var name in BrowserNames)
            {
                var procs = Process.GetProcessesByName(name);
                if (procs.Length == 0) continue;

                var exePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in procs)
                {
                    try { var f = p.MainModule?.FileName; if (!string.IsNullOrEmpty(f)) exePaths.Add(f); } catch { }
                }

                foreach (var p in procs) { try { p.Kill(); } catch { } }
                await Task.Delay(1000); // дать процессу полностью завершиться

                foreach (var exe in exePaths)
                {
                    try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); restarted++; }
                    catch { }
                }
            }
            if (restarted > 0)
                Log("Браузеры перезапущены (" + restarted + ").");
        }
        catch { }
    }

    void OpenSettings(bool profiles = false)
    {
        if (session.Busy || settingsOpen) return;
        settingsOpen = true;
        if (tray != null) miSettings.Enabled = miProfiles.Enabled = miLang.Enabled = miToggle.Enabled = miExit.Enabled = false;
        try
        {
            var sw = new SettingsWindow(config, profiles || current == null) { Owner = this };
            sw.ShowDialog();
            if (sw.Saved)
            {
                bool wasManual = manualIp;
                config = ConfigStore.Load();
                LoadAppearance();
                ApplyLang();
                RefreshProfiles();
                session.Select(config.SelectedProfile);
                if (manualIp && !wasManual)
                {
                    pingCheck?.Cancel();
                    pingCheck = null;
                    latency = null;
                    RenderLatency();
                    ip.Clear();
                }
                else if (wasManual && !manualIp) _ = CheckIpAsync();
            }
        }
        finally
        {
            settingsOpen = false;
            if (tray != null) miLang.Enabled = miExit.Enabled = true;
            UpdateStatus();
        }
    }

    async Task ToggleConnectionAsync()
    {
        if (settingsOpen || exiting) return;
        switch (session.Phase)
        {
            case ConnectionPhase.Connecting:
                session.Cancel();
                break;
            case ConnectionPhase.Connected:
                await session.DisconnectAsync();
                if (!exiting && session.Phase == ConnectionPhase.Idle && session.Notice == null)
                {
                    Ui.PlaySound(false);
                    Ui.ShowToast("Pconnect", Lang.T("disconnected_toast"), "#6B7280");
                }
                break;
            case ConnectionPhase.Idle:
                if (session.NeedsRecovery) { Show(); Activate(); }
                else if (current == null) OpenSettings();
                else await session.ConnectAsync();
                break;
        }
    }

    void OnConnectionChanged()
    {
        var previous = displayedPhase;
        var phase = session.Phase;
        bool switchedAdapter = previous == ConnectionPhase.Connected && phase == ConnectionPhase.Connected &&
            current != displayedProfile;
        displayedPhase = phase;
        displayedProfile = current;
        if (phase != previous || switchedAdapter)
        {
            connectedWork?.Cancel();
            connectedWork = null;
            pingCheck?.Cancel();
            pingCheck = null;
            ResetRates();
            latency = null;
            RenderLatency();
            configuringRoute = false;
            if (phase == ConnectionPhase.Connecting) detectingAdapter = string.IsNullOrWhiteSpace(current.adapter);
            backgroundWarning = null;
            clientWasMissing = false;
            if (phase == ConnectionPhase.Connecting ||
                (phase == ConnectionPhase.Connected && previous == ConnectionPhase.Idle))
                baseline = ip.Result.Address;
            if (switchedAdapter)
            {
                connectedAt = null;
                baseline = null;
            }
            ip.Clear();
            if (phase == ConnectionPhase.Idle)
            {
                baseline = null;
                connectedAt = null;
                if (!session.NeedsRecovery) ConfigStore.ForgetSession();
            }
            if (phase == ConnectionPhase.Connected)
            {
                connectedAt ??= DateTime.UtcNow;
                ConfigStore.RememberSession(current);
            }
            UpdateTimer();
            Log(Lang.T(StatusKey()));
        }
        if (session.Notice != null) Log(Lang.T(session.Notice));
        UpdateStatus();
        if (exiting && !session.Busy)
        {
            if (session.Phase == ConnectionPhase.Idle && !session.NeedsRecovery)
            {
                Dispatcher.BeginInvoke(new Action(Close));
                return;
            }
            // A failed disconnect or partial recovery needs to stay accessible.
            exiting = false;
            Show();
            Activate();
        }
        if ((phase == previous && !switchedAdapter) || session.Busy || exiting) return;
        if (phase == ConnectionPhase.Connected && previous == ConnectionPhase.Connecting && session.Notice == null)
        {
            if (detectingAdapter && config.profiles.Contains(current)) ConfigStore.Save(config);
            _ = AfterConnectedAsync(current);
        }
        else if (!manualIp) _ = CheckIpAsync();
    }

    async Task AfterConnectedAsync(Profile profile)
    {
        using var work = new CancellationTokenSource();
        connectedWork = work;
        var cancellation = work.Token;
        try
        {
            Ui.PlaySound(true);
            Ui.ShowToast("Pconnect", Lang.T("connected_toast"), "#22C55E");
            if (profile.fixRouting)
            {
                configuringRoute = true;
                RenderIp();
                await Task.Delay(1500, cancellation);
                await RunNetworkStepAsync("routing_failed",
                    "Set-NetIPInterface -InterfaceAlias $env:PCONNECT_ADAPTER -AddressFamily IPv4 -IgnoreDefaultRoutes Disabled",
                    new() { ["PCONNECT_ADAPTER"] = profile.adapter }, cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            configuringRoute = false;
            if (!manualIp) _ = CheckIpAsync();
            await RunNetworkStepAsync("dns_failed", "ipconfig /flushdns; exit $LASTEXITCODE", null, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (Prefs.Get("OfferBrowserRestart") && BrowsersRunning() &&
                Ui.ShowConfirm(this, Lang.T("confirm_browser_restart"), "Pconnect") && !cancellation.IsCancellationRequested)
                await RestartBrowsersAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { Log(ex.Message); }
        finally { if (connectedWork == work) connectedWork = null; }
    }

    async Task RunNetworkStepAsync(string warning, string command, Dictionary<string, string> variables,
        CancellationToken cancellation)
    {
        try { await PowerShell.RunAsync(Lang.T(warning), command, variables, cancellation); }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            backgroundWarning ??= warning;
            Log(ex.Message);
            UpdateStatus();
        }
    }

    string StatusKey() => session.Phase switch
    {
        ConnectionPhase.Connecting => "connecting",
        ConnectionPhase.Cancelling => "cancelling",
        ConnectionPhase.Connected => "connected",
        ConnectionPhase.Disconnecting => "disconnecting",
        ConnectionPhase.Restoring => "restoring",
        _ => current == null ? "profile_required" : "disconnected"
    };

    void UpdateStatus()
    {
        var phase = session.Phase;
        bool unknown = session.Notice == "adapter_unavailable";
        bool on = phase == ConnectionPhase.Connected && !unknown;
        var status = Lang.T(unknown ? "status_unknown" : StatusKey());
        bool retry = session.NeedsRecovery;
        Appearance.Apply(this, accent, on, retry);
        bool hasNext = phase == ConnectionPhase.Connected &&
            (current.name != config.SelectedProfile?.name || current.adapter != config.SelectedProfile?.adapter);
        QuickProfile.Tag = Lang.T(hasNext ? "next_profile" : "main_profile");
        QuickProfile.ToolTip = config.SelectedProfile?.name;
        TimerSeparator.Visibility = phase == ConnectionPhase.Connected ? Visibility.Visible : Visibility.Collapsed;
        SubText.Text = phase == ConnectionPhase.Connected ? current.name :
            hotkeyReady && !session.Busy && !retry ? "Ctrl + Shift + V" : "";
        SubText.ToolTip = phase == ConnectionPhase.Connected ? current.name : null;
        StatusText.Text = status;
        Dot.Fill = Ui.MakeBrush(unknown || retry ? "#FFBF71" : on ? "#54E3B2" : session.Busy ? "#B09DFB" : "#9799AF");
        SetConnectionDetail(session.Notice ?? backgroundWarning);
        RetryRestoreBtn.ToolTip = Lang.T("retry_restore");
        RetryRestoreBtn.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        PowerBtn.Visibility = retry ? Visibility.Collapsed : Visibility.Visible;
        SettingsBtn.IsEnabled = QuickProfile.IsEnabled = ManageBtn.IsEnabled = !session.Busy;
        Metrics.Visibility = !compact && on ? Visibility.Visible : Visibility.Collapsed;
        var action = phase switch
        {
            ConnectionPhase.Connecting => Lang.T("cancel_connect"),
            ConnectionPhase.Connected => Lang.T("disconnect"),
            ConnectionPhase.Idle => Lang.T(current == null ? "set_up_profile" : "connect"),
            _ => status
        };
        HappBtn.IsEnabled = current != null && !session.Busy;
        PowerBtn.IsEnabled = !session.Busy || phase == ConnectionPhase.Connecting;
        PowerBtn.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(PowerBtn, action);
        System.Windows.Automation.AutomationProperties.SetName(RetryRestoreBtn, Lang.T("retry_restore"));
        PowerCaption.Text = phase switch
        {
            ConnectionPhase.Connecting => Lang.T("cancel_short"),
            ConnectionPhase.Connected => Lang.T("disconnect_short"),
            ConnectionPhase.Idle => Lang.T(current == null ? "setup_short" : "connect_short"),
            _ => "…"
        };
        PowerGlyph.Data = Geometry.Parse(phase == ConnectionPhase.Connecting
            ? "M10,10 L38,38 M38,10 L10,38"
            : session.Busy ? "M8,24 h1 M23,24 h1 M38,24 h1" : "M24,3 L24,22 M12,9 A20,20 0 1 0 36,9");
        UpdatePowerLabel();
        AnimatePower();
        DiagnosticsChanged?.Invoke();
        if (tray != null)
        {
            tray.Icon = on ? iconGreen : iconGray;
            tray.Text = "Pconnect — " + status;
            miStatus.Text = current == null ? status : current.name.Replace("&", "&&") + " · " + status;
            miToggle.Enabled = !settingsOpen && PowerBtn.IsEnabled;
            miSettings.Enabled = miProfiles.Enabled = !settingsOpen && !session.Busy;
            miToggle.Text = retry ? Lang.T("retry_restore") : action;
        }
    }
}
