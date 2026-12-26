using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Pconnect;

public class Profile : INotifyPropertyChanged
{
    string profileName = "";
    public string name
    {
        get => profileName;
        set
        {
            value ??= "";
            if (value == profileName) return;
            profileName = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(name)));
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;
    public string connect { get; set; } = "";
    public string disconnect { get; set; } = "";
    public string adapter { get; set; } = "";
    public string clientPath { get; set; } = "";
    public bool useDefaultKeywords { get; set; }
    public static readonly string[] DefaultKeywords = {
        "zapret", "winws", "goodbyedpi", "spoofdpi", "byedpi", "nfqws", "tpws",
        "dpi_bypass", "dpi-bypass", "ciadpi", "zaborona", "anticenz", "greentunnel"
    };
    public bool fixRouting { get; set; }
    public List<string> interferingServices { get; set; } = new();
    public List<string> interferingProcesses { get; set; } = new();
    public List<string> interferingKeywords { get; set; } = new();
}

public class AppConfig
{
    public string defaultProfile { get; set; } = "";
    public string updateRepo { get; set; } = "";
    public List<Profile> profiles { get; set; } = new();

    [JsonIgnore]
    public Profile SelectedProfile =>
        profiles.FirstOrDefault(p => p.name == defaultProfile) ?? profiles.FirstOrDefault();
}

public static class ConfigStore
{
    public static string AppDir => AppContext.BaseDirectory;
    // Настройки хранятся в профиле пользователя (%AppData%), а не рядом с exe:
    // это работает и в Program Files, и для каждого пользователя отдельно.
    public static string AppDataDir { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pconnect");
    public static string ConfigPath => Path.Combine(AppDataDir, "config.json");
    static string SessionPath => Path.Combine(AppDataDir, "active-adapter.json");

    // Keep only the identity of the last tunnel. Commands always come from the user's profiles.
    sealed record AdapterIdentity(string Name, string Adapter);

    public static Profile PreviousSession(AppConfig config)
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            var last = JsonSerializer.Deserialize<AdapterIdentity>(File.ReadAllText(SessionPath));
            if (string.IsNullOrWhiteSpace(last?.Adapter)) return null;
            return config.profiles.FirstOrDefault(p => p.name == last.Name &&
                string.Equals(p.adapter, last.Adapter, StringComparison.OrdinalIgnoreCase))
                ?? new Profile { name = last.Name, adapter = last.Adapter };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void RememberSession(Profile profile)
    {
        try { WriteJson(SessionPath, new AdapterIdentity(profile.name, profile.adapter)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex); }
    }

    public static void ForgetSession()
    {
        try { File.Delete(SessionPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex); }
    }

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var txt = File.ReadAllText(ConfigPath);
                return ReadLocalConfig(txt);
            }
        }
        catch { }

        // Запасной вариант: config.json рядом с exe (первый запуск после установки)
        try
        {
            var legacy = Path.Combine(AppDir, "config.json");
            if (File.Exists(legacy))
            {
                var txt = File.ReadAllText(legacy);
                return ReadLocalConfig(txt);
            }
        }
        catch { }

        return new AppConfig();
    }

    static AppConfig ReadLocalConfig(string text)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(text) ?? new AppConfig();
        config.profiles ??= new();
        config.profiles.RemoveAll(p => p == null);
        foreach (var profile in config.profiles)
        {
            profile.clientPath ??= "";
            profile.connect ??= "";
            profile.disconnect ??= "";
            profile.adapter = profile.adapter?.Trim() ?? "";
            profile.interferingServices ??= new();
            profile.interferingProcesses ??= new();
            profile.interferingKeywords ??= new();
        }
        return config;
    }

    public static void Save(AppConfig cfg)
    {
        try { SaveChecked(cfg); }
        catch { }
    }

    public static void SaveChecked(AppConfig cfg) => WriteJson(ConfigPath, cfg);

    static void WriteJson<T>(string path, T data)
    {
        Directory.CreateDirectory(AppDataDir);
        var opt = new JsonSerializerOptions { WriteIndented = true };
        var temp = Path.Combine(AppDataDir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(data, opt));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Imported files supply metadata, never local executable paths, shell commands,
    // service/process names, routing changes or the update feed.
    public static AppConfig ReadPortableProfiles(string json, string localUpdateRepo)
    {
        var input = JsonSerializer.Deserialize<AppConfig>(json);
        if (input?.profiles == null || input.profiles.Count == 0 || input.profiles.Count > 100)
            throw new InvalidDataException();
        var output = new AppConfig { updateRepo = localUpdateRepo ?? "" };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in input.profiles)
        {
            var name = source?.name?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl) || !names.Add(name))
                throw new InvalidDataException();
            var known = source.connect == "happ://connect" && source.disconnect == "happ://disconnect";
            var adapter = source.adapter?.Trim() ?? "";
            if (adapter.Length > 128 || adapter.Any(char.IsControl)) throw new InvalidDataException();
            output.profiles.Add(new Profile {
                name = name, adapter = adapter,
                connect = known ? "happ://connect" : "",
                disconnect = known ? "happ://disconnect" : ""
            });
        }
        output.defaultProfile = output.profiles.FirstOrDefault(p =>
            string.Equals(p.name, input.defaultProfile?.Trim(), StringComparison.OrdinalIgnoreCase))?.name
            ?? output.profiles[0].name;
        return output;
    }

    // Автоподбор пути к VPN-клиенту: по обработчику протокола happ:// в реестре,
    // затем по запущенному процессу Happ.
    public static string DetectClientPath()
    {
        try
        {
            var cmd = Registry.GetValue(@"HKEY_CLASSES_ROOT\happ\shell\open\command", "", null) as string;
            if (!string.IsNullOrEmpty(cmd))
            {
                var path = ExtractExePath(cmd);
                if (File.Exists(path)) return path;
            }
        }
        catch { }

        try
        {
            foreach (var p in Process.GetProcessesByName("Happ"))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                }
                catch { }
            }
        }
        catch { }

        return "";
    }

    static string ExtractExePath(string command)
    {
        command = (command ?? "").Trim();
        if (command.StartsWith("\""))
        {
            int end = command.IndexOf('"', 1);
            return end > 1 ? command.Substring(1, end - 1) : command;
        }
        var parts = command.Split(new[] { ' ' }, 2);
        return parts[0];
    }

    // Автоподбор имени VPN-адаптера: по названию (happ/xray/wireguard/...) или по типу Tunnel,
    // исключая системные интерфейсы Windows (Teredo, 6to4, IP-HTTPS, isatap, Microsoft...).
    public static string DetectAdapterName(ISet<string> previouslyUp = null)
    {
        var specific = new[] { "happ", "xray", "wireguard", "openvpn", "wintun", "tap-windows", "nordlynx", "vpn" };
        var exclude = new[]
        {
            "microsoft", "teredo", "6to4", "isatap", "ip-https", "pseudo-interface",
            "platform interface", "loopback", "bluetooth", "wi-fi", "directaccess", "debug"
        };
        var all = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => previouslyUp == null || (n.OperationalStatus == OperationalStatus.Up && !previouslyUp.Contains(n.Id)))
            .Where(n => !exclude.Any(x => n.Name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0))
            .ToList();

        // 1) по имени конкретного VPN-адаптера
        var named = all.Where(n => specific.Any(k => n.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        // 2) иначе — по типу Tunnel (уже без системных интерфейсов)
        var tunnel = all.Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Tunnel).ToList();
        var cands = named.Count > 0 ? named : tunnel;
        if (cands.Count == 0) return "";
        if (previouslyUp != null && cands.Count != 1) return "";

        var up = cands.FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up) ?? cands[0];
        return up.Name;
    }
}
