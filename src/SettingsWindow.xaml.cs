using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pconnect;

public partial class SettingsWindow : Window
{
    readonly ProfileDraft draft;
    readonly FrameworkElement[] pages;
    readonly Dictionary<string, (CheckBox control, bool inverted)> switches;
    readonly Dictionary<string, bool> originalPrefs = new();
    readonly DispatcherTimer dirtyTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly string version = typeof(App).Assembly.GetName().Version.ToString(3);
    readonly string originalAccent;
    Profile current;
    MainWindow main;
    bool? originalStartup;
    bool loading, saving, discard, closed;
    string releaseUrl;
    string updateMessage;
    public bool Saved { get; private set; }

    bool English => RbEn.IsChecked == true;
    string T(string key) => Lang.T(key, English);
    string Accent => RbRose.IsChecked == true ? "rose" : RbBlue.IsChecked == true ? "blue" : "violet";
    bool StartupChanged => originalStartup.HasValue && FAutostart.IsChecked != originalStartup;
    bool Changed => StartupChanged || Accent != originalAccent ||
        originalPrefs.Any(p => ReadSwitch(p.Key) != p.Value) || draft.Changed;

    public SettingsWindow(AppConfig source, bool startWithProfiles = false)
    {
        InitializeComponent();
        Appearance.FitToScreen(this);
        Editor.SizeChanged += (s, e) =>
        {
            bool narrow = e.NewSize.Width < 765;
            Sidebar.Width = new GridLength(narrow ? 74 : 207);
            Nav.Tag = narrow ? "narrow" : null;
            BrandLabel.Visibility = VersionText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        };
        draft = new ProfileDraft(source);
        pages = [GeneralPage, ProfilesPage, CompatibilityPage, AutomationPage, AppearancePage, DiagnosticsPage, AboutPage];
        switches = new()
        {
            ["MuteSound"] = (FSound, true),
            ["StartInTray"] = (FStartInTray, false),
            ["KillSwitch"] = (FKillSwitch, false),
            ["OfferBrowserRestart"] = (FOfferBrowserRestart, false),
            ["HideIp"] = (FHideIp, false),
            ["ManualIp"] = (FAutoIp, true),
            ["Compact"] = (FCompact, false),
            ["ReduceMotion"] = (FAnimations, true)
        };
        foreach (var (name, (control, inverted)) in switches)
        {
            originalPrefs[name] = Prefs.Get(name);
            control.IsChecked = originalPrefs[name] ^ inverted;
            control.Checked += MarkChanged;
            control.Unchecked += MarkChanged;
        }
        originalPrefs["Lang"] = Lang.English;
        (Lang.English ? RbEn : RbRu).IsChecked = true;
        switch (Prefs.GetStr("Accent", "violet"))
        {
            case "rose": RbRose.IsChecked = true; break;
            case "blue": RbBlue.IsChecked = true; break;
            default: RbViolet.IsChecked = true; break;
        }
        originalAccent = Accent;
        Brand.Source = AboutLogo.Source = Ui.LoadLogo();
        VersionText.Text = "Pconnect   v" + version;
        DefaultsList.Text = string.Join(", ", Profile.DefaultKeywords);
        updateMessage = string.IsNullOrWhiteSpace(source.updateRepo) ? "no_updates_repo" : "updates_help";
        CheckUpdatesBtn.IsEnabled = updateMessage != "no_updates_repo";
        Appearance.Apply(this, Accent);
        ApplyLanguage();
        Editor.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            if (e.OriginalSource is CheckBox && FSound.IsChecked == true) Ui.PlayClick();
        }));
        foreach (var radio in new[] { RbViolet, RbBlue, RbRose })
            radio.Checked += (s, e) => { Appearance.Apply(this, Accent); ScheduleDirtyCheck(); };
        RbRu.Checked += (s, e) => ApplyLanguage();
        RbEn.Checked += (s, e) => ApplyLanguage();
        FAutostart.Click += MarkChanged;
        Nav.SelectionChanged += (s, e) => { ShowPage(); SectionScroll.ScrollToTop(); };
        ProfileCombo.SelectionChanged += (s, e) =>
        {
            if (!loading && ProfileCombo.SelectedItem is Profile profile) LoadFields(profile);
        };
        BindFields();
        RefreshList(draft.Default);
        Nav.SelectedIndex = startWithProfiles ? 1 : 0;
        AddBtn.Click += (s, e) => AddProfile(false);
        CloneBtn.Click += (s, e) => AddProfile(true);
        DelBtn.Click += (s, e) => DeleteProfile();
        DefaultBtn.Click += (s, e) =>
        {
            if (current == null || current == draft.Default) return;
            draft.MakeDefault(current);
            UpdateDefault();
            ScheduleDirtyCheck();
        };
        DetectBtn.Click += (s, e) => DetectAdapter();
        DetectClientBtn.Click += (s, e) => DetectClientPath();
        BrowseClientBtn.Click += (s, e) =>
        {
            var dialog = new OpenFileDialog { Filter = "Windows apps (*.exe)|*.exe", CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) FClientPath.Text = dialog.FileName;
        };
        CheckProfileBtn.Click += (s, e) => CheckProfile();
        ExportBtn.Click += (s, e) => ExportConfig();
        ImportBtn.Click += (s, e) => ImportConfig();
        EmptyImportBtn.Click += (s, e) => ImportConfig();
        DiagCheckIpBtn.Click += async (s, e) => { if (main != null) await main.CheckIpAsync(); };
        DiagCopyBtn.Click += (s, e) => main?.CopyLog();
        DiagClearBtn.Click += (s, e) => main?.ClearLog();
        CheckUpdatesBtn.Click += async (s, e) => await CheckUpdatesAsync();
        ReleaseBtn.Click += (s, e) => OpenRelease();
        SaveBtn.Click += async (s, e) => await SaveAsync();
        ConfirmSaveBtn.Click += async (s, e) => { ShowPrompt(false); await SaveAsync(); };
        CancelBtn.Click += (s, e) => Discard();
        DiscardBtn.Click += (s, e) => Discard();
        BackBtn.Click += (s, e) => ShowPrompt(false);
        SWClose.Click += (s, e) => Close();
        KeyDown += (s, e) =>
        {
            if (e.Key != Key.Escape || saving || ProfileCombo.IsDropDownOpen) return;
            if (ClosePrompt.Visibility == Visibility.Visible) ShowPrompt(false);
            else Close();
            e.Handled = true;
        };
        dirtyTimer.Tick += (s, e) => { dirtyTimer.Stop(); RefreshDirty(); };
        Loaded += OnLoaded;
        Closing += (s, e) =>
        {
            if (saving) e.Cancel = true;
            else if (!Saved && !discard && Changed)
            {
                e.Cancel = true;
                ShowPrompt(true);
            }
        };
        Closed += (s, e) =>
        {
            closed = true;
            dirtyTimer.Stop();
            if (main == null) return;
            main.DiagnosticsChanged -= RefreshDiagnostics;
            main.LogBox.TextChanged -= RefreshLog;
        };
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        main = Owner as MainWindow;
        if (main != null)
        {
            main.DiagnosticsChanged += RefreshDiagnostics;
            main.LogBox.TextChanged += RefreshLog;
            RefreshDiagnostics();
        }
        var result = await Autostart.ReadAsync();
        if (closed) return;
        originalStartup = result;
        FAutostart.IsChecked = result;
        FAutostart.IsEnabled = result.HasValue;
        if (!result.HasValue) FAutostart.SetResourceReference(TagProperty, "L_autostart_unknown");
    }

    void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    bool ReadSwitch(string name)
    {
        if (name == "Lang") return English;
        var (control, inverted) = switches[name];
        return (control.IsChecked == true) ^ inverted;
    }

    void ApplyLanguage()
    {
        Lang.Apply(Resources, English);
        AboutVersion.Text = T("version") + " " + version;
        UpdateResult.Text = T(updateMessage);
        UpdateDefault();
        RefreshDiagnostics();
        RefreshDirty();
    }

    void MarkChanged(object sender, RoutedEventArgs e) => ScheduleDirtyCheck();

    void ScheduleDirtyCheck()
    {
        dirtyTimer.Stop();
        dirtyTimer.Start();
    }

    void RefreshDirty() => DirtyCaption.Text = saving ? T("saving") : Changed ? T("changes") : "";

    void ShowPrompt(bool visible)
    {
        Editor.IsEnabled = !visible;
        ClosePrompt.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) BackBtn.Focus();
        else SaveBtn.Focus();
    }

    void Discard()
    {
        discard = true;
        Close();
    }
    void ShowPage()
    {
        bool editing = Nav.SelectedIndex is 1 or 2;
        bool empty = editing && current == null;
        ProfileTools.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < pages.Length; i++)
            pages[i].Visibility = i == Nav.SelectedIndex && !empty ? Visibility.Visible : Visibility.Collapsed;
        RefreshDiagnostics();
    }

    void BindFields()
    {
        // Update just the edited value. Switching between pages never rewrites other settings.
        void Bind(TextBox field, Action<Profile, string> change)
        {
            field.TextChanged += (s, e) =>
            {
                if (loading || current == null) return;
                change(current, field.Text);
                ScheduleDirtyCheck();
            };
        }
        void BindOption(CheckBox field, Action<Profile, bool> change)
        {
            void Update(object sender, RoutedEventArgs e)
            {
                if (loading || current == null) return;
                change(current, field.IsChecked == true);
                ScheduleDirtyCheck();
            }
            field.Checked += Update;
            field.Unchecked += Update;
        }
        Bind(FName, (p, value) => { draft.Rename(p, value); UpdateDefault(); });
        Bind(FConnect, (p, value) =>
        {
            p.connect = value;
            ShowDetectClient();
        });
        Bind(FDisconnect, (p, value) => p.disconnect = value);
        Bind(FAdapter, (p, value) => p.adapter = value.Trim());
        Bind(FClientPath, (p, value) => p.clientPath = value.Trim());
        Bind(FServices, (p, value) => p.interferingServices = SplitCsv(value));
        Bind(FProcesses, (p, value) => p.interferingProcesses = SplitCsv(value));
        Bind(FKeywords, (p, value) => p.interferingKeywords = SplitCsv(value));
        BindOption(FFixRouting, (p, value) => p.fixRouting = value);
        BindOption(FDefaults, (p, value) => p.useDefaultKeywords = value);
    }

    static List<string> SplitCsv(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    void RefreshList(Profile selected)
    {
        loading = true;
        ProfileCombo.ItemsSource = draft.Profiles.ToList();
        ProfileCombo.SelectedItem = selected;
        loading = false;
        LoadFields(selected);
        RefreshDirty();
    }

    void LoadFields(Profile profile)
    {
        loading = true;
        current = profile;
        ProfileCombo.IsEnabled = ExportBtn.IsEnabled = profile != null;
        CloneBtn.IsEnabled = profile != null && draft.CanAdd;
        AddBtn.IsEnabled = draft.CanAdd;
        DelBtn.IsEnabled = profile != null && draft.Profiles.Count > 1;
        if (profile != null)
        {
            FName.Text = profile.name;
            FConnect.Text = profile.connect;
            FDisconnect.Text = profile.disconnect;
            FAdapter.Text = profile.adapter;
            FClientPath.Text = profile.clientPath;
            FFixRouting.IsChecked = profile.fixRouting;
            FServices.Text = string.Join(", ", profile.interferingServices);
            FDefaults.IsChecked = profile.useDefaultKeywords;
            FKeywords.Text = string.Join(", ", profile.interferingKeywords);
            FProcesses.Text = string.Join(", ", profile.interferingProcesses);
        }
        loading = false;
        ShowDetectClient();
        UpdateDefault();
        ShowPage();
    }

    void ShowDetectClient() => DetectClientBtn.Visibility =
        FConnect.Text.TrimStart().StartsWith("happ://", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;

    void UpdateDefault()
    {
        bool selected = current == draft.Default;
        DefaultIcon.Text = selected ? "\uE735" : "\uE734";
        DefaultLabel.Text = T(selected ? "default_profile" : "make_default");
        DefaultBtn.IsHitTestVisible = DefaultBtn.Focusable = !selected;
        DefaultBtn.ToolTip = draft.Default?.name;
    }

    void AddProfile(bool copy)
    {
        if (!draft.CanAdd || (copy && current == null)) return;
        var added = draft.Add(T(copy ? "copy_suffix" : "new_profile"), copy ? current : null);
        RefreshList(added);
        Nav.SelectedIndex = 1;
        SectionScroll.ScrollToTop();
        FName.Focus();
        FName.SelectAll();
    }

    void DeleteProfile()
    {
        if (current == null || draft.Profiles.Count < 2) return;
        if (Ui.ShowConfirm(this, string.Format(T("delete_confirm"), current.name), T("profiles")))
            RefreshList(draft.Remove(current));
    }

    void DetectAdapter()
    {
        try
        {
            var name = ConfigStore.DetectAdapterName();
            if (!string.IsNullOrEmpty(name)) { FAdapter.Text = name; return; }
        }
        catch (NetworkInformationException ex) { Debug.WriteLine(ex); }
        Ui.ShowMessage(this, T("adapter_not_found"), warning: true);
    }

    void DetectClientPath()
    {
        var path = ConfigStore.DetectClientPath();
        if (string.IsNullOrEmpty(path)) Ui.ShowMessage(this, T("client_not_found"), warning: true);
        else FClientPath.Text = path;
    }

    void CheckProfile()
    {
        if (current == null) return;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(current.name) || draft.Profiles.Any(p => p != current &&
            string.Equals(current.name, p.name, StringComparison.OrdinalIgnoreCase)))
            errors.Add(T("invalid_profile_name"));
        if (string.IsNullOrWhiteSpace(current.connect) || string.IsNullOrWhiteSpace(current.disconnect))
            errors.Add(T("missing_actions"));
        if (current.clientPath.Length > 0 && !File.Exists(current.clientPath)) errors.Add(T("invalid_client_path"));
        if (current.adapter.Length == 0) errors.Add(T("missing_adapter"));
        else
        {
            try
            {
                if (!NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                    n.Name.Equals(current.adapter, StringComparison.OrdinalIgnoreCase)))
                    errors.Add(T("adapter_check_hint"));
            }
            catch (NetworkInformationException) { errors.Add(T("adapter_unavailable")); }
        }
        Ui.ShowMessage(this, errors.Count == 0 ? T("profile_check_ok") : string.Join(Environment.NewLine, errors),
            warning: errors.Count != 0);
    }

    bool ValidateProfiles()
    {
        var invalid = draft.InvalidName();
        if (invalid == null) return true;
        Nav.SelectedIndex = 1;
        ProfileCombo.SelectedItem = invalid;
        Ui.ShowMessage(this, T("invalid_profile_name"), warning: true);
        FName.Focus();
        FName.SelectAll();
        return false;
    }

    void ExportConfig()
    {
        if (current == null || !ValidateProfiles()) return;
        try
        {
            var dialog = new SaveFileDialog { FileName = "Pconnect-config.json", Filter = "JSON (*.json)|*.json", Title = T("export") };
            if (dialog.ShowDialog(this) != true) return;
            var json = JsonSerializer.Serialize(draft.Config, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dialog.FileName, json);
            Ui.ShowMessage(this, T("exported"));
        }
        catch (Exception ex) { Debug.WriteLine(ex); Ui.ShowMessage(this, T("export_error"), warning: true); }
    }

    void ImportConfig()
    {
        try
        {
            var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json", Title = T("import") };
            if (dialog.ShowDialog(this) != true) return;
            if (new FileInfo(dialog.FileName).Length > 1024 * 1024) throw new InvalidDataException();
            var json = File.ReadAllText(dialog.FileName);
            if (!Ui.ShowConfirm(this, T("confirm_safe_import"), T("import"))) return;
            draft.Import(json);
            RefreshList(draft.Default);
            Nav.SelectedIndex = 1;
            SectionScroll.ScrollToTop();
        }
        catch (Exception ex) { Debug.WriteLine(ex); Ui.ShowMessage(this, T("import_error"), warning: true); }
    }
    async Task SaveAsync()
    {
        if (saving || (draft.Changed && !ValidateProfiles())) return;
        saving = true;
        Editor.IsEnabled = false;
        RefreshDirty();
        var rollback = new Stack<Action>();
        bool startupApplied = false;
        string failure = "save_failed";
        try
        {
            foreach (var (name, original) in originalPrefs)
            {
                var value = ReadSwitch(name);
                if (value == original) continue;
                Prefs.Set(name, value);
                rollback.Push(() => Prefs.Set(name, original));
            }
            if (originalAccent != Accent)
            {
                Prefs.SetStr("Accent", Accent);
                rollback.Push(() => Prefs.SetStr("Accent", originalAccent));
            }
            if (StartupChanged)
            {
                failure = "autostart_failed";
                await Autostart.SetEnabledAsync(FAutostart.IsChecked == true);
                startupApplied = true;
                failure = "save_failed";
            }
            // Replace the JSON file last, after all fallible preference writes.
            if (draft.Changed) ConfigStore.SaveChecked(draft.Config);
            Saved = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (startupApplied)
            {
                try { await Autostart.SetEnabledAsync(originalStartup.Value); }
                catch (Exception error) { Debug.WriteLine(error); failure = "rollback_failed"; }
            }
            while (rollback.TryPop(out var undo))
            {
                try { undo(); }
                catch (Exception error) { Debug.WriteLine(error); failure = "rollback_failed"; }
            }
            Ui.ShowMessage(this, T(failure), warning: true);
        }
        finally
        {
            saving = false;
            Editor.IsEnabled = true;
            RefreshDirty();
        }
        if (Saved) Close();
    }

    void RefreshDiagnostics()
    {
        if (main == null || DiagnosticsPage.Visibility != Visibility.Visible) return;
        DiagStatus.Text = T(main.DiagnosticStatus);
        DiagProfile.Text = main.ActiveProfile?.name ?? "—";
        DiagAdapter.Text = string.IsNullOrWhiteSpace(main.DiagnosticAdapter) ? "—" : main.DiagnosticAdapter;
        DiagIp.Text = main.CheckingIp ? T("checking_ip") : main.IpText.Text;
        DiagHint.Text = main.IpHintKey == null ? "" : T(main.IpHintKey);
        DiagCheckIpBtn.IsEnabled = main.IpBtn.IsEnabled;
        RefreshLog(null, null);
    }

    void RefreshLog(object sender, TextChangedEventArgs e)
    {
        if (main == null || DiagnosticsPage.Visibility != Visibility.Visible) return;
        var document = main.LogBox.Document;
        var text = new TextRange(document.ContentStart, document.ContentEnd).Text.TrimEnd();
        DiagCopyBtn.IsEnabled = DiagClearBtn.IsEnabled = text.Length > 0;
        var display = text.Length == 0 ? T("log_empty") : text;
        if (DiagLog.Text == display) return;
        DiagLog.Text = display;
        DiagLog.ScrollToEnd();
    }

    async Task CheckUpdatesAsync()
    {
        CheckUpdatesBtn.IsEnabled = false;
        ReleaseBtn.Visibility = Visibility.Collapsed;
        UpdateResult.Text = T(updateMessage = "checking_updates");
        var result = await UpdateChecker.CheckAsync(draft.Config.updateRepo, version);
        if (closed) return;
        CheckUpdatesBtn.IsEnabled = true;
        updateMessage = !result.checkedOk ? "check_failed" : result.version == null ? "up_to_date" : "update_available";
        UpdateResult.Text = T(updateMessage);
        if (result.version != null && Uri.TryCreate(result.releaseUrl, UriKind.Absolute, out var uri)
            && uri.Scheme == "https" && uri.Host == "github.com")
        {
            releaseUrl = uri.AbsoluteUri;
            ReleaseBtn.Visibility = Visibility.Visible;
        }
    }

    void OpenRelease()
    {
        if (releaseUrl == null) return;
        try { Process.Start(new ProcessStartInfo(releaseUrl) { UseShellExecute = true }); }
        catch (Exception ex) { Debug.WriteLine(ex); Ui.ShowMessage(this, T("update_error"), warning: true); }
    }
}
