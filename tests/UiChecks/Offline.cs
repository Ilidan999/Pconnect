using System;
using System.Net;
using System.IO;
using System.Windows.Media.Imaging;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Collections.Generic;
namespace Pconnect;

// No application startup, registry writes, shell commands, network traffic or VPN operations.
class App : Application { }
sealed class Offline : HttpMessageHandler
{
    internal static readonly HttpClient Client = new(new Offline());
    internal static bool Connected;
    // Reading stays possible while Windows refuses the atomic replacement.
    internal static FileStream LockConfig() => File.Open(ConfigStore.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read);

    internal static Task<long?> Ping(CancellationToken cancellation) => Task.FromResult<long?>(42);
    internal static int Requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        Requests++;
        string value = req.RequestUri.Host == "ipinfo.io" ?
            (Connected ? """{"city":"Berlin","country":"DE"}""" : """{"city":"Moscow","country":"RU"}""") :
            (Connected ? "203.0.113.42" : "192.0.2.12");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(value) });
    }
}
static class Prefs
{
    static Dictionary<string, object> prefs = new();
    public static string FailKey;
    public static bool Get(string name) => prefs.GetValueOrDefault(name) as bool? == true;
    public static void Set(string name, bool value) { if (name == FailKey) throw new Exception("fixture"); prefs[name] = value; }
    public static string GetStr(string name, string def = "") => prefs.GetValueOrDefault(name) as string ?? def;
    public static void SetStr(string name, string value) => prefs[name] = value;
}
static class Ui
{
    public static SolidColorBrush MakeBrush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    public static BitmapImage LoadLogo()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("Pconnect.Assets.Pconnect.png");
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
    public static void PlaySound(bool value) { }
    public static void PlayClick() { }
    public static void ShowToast(string title, string message, string brush) { }
    public static bool ShowConfirm(Window owner, string message, string title = "Pconnect") => true;
    public static string Last;
    public static void ShowMessage(Window owner, string message, string title = "Pconnect", bool warning = false) { Last = message; }
}
static class PowerShell
{
    public static Task RunAsync(string operation, string command, Dictionary<string, string> vars = null, CancellationToken cancel = default) => Task.CompletedTask;
}
static class Autostart
{
    public static bool Enabled, Fail;
    public static Task<bool?> ReadAsync() => Task.FromResult<bool?>(Enabled);
    public static Task SetEnabledAsync(bool enabled) { if (Fail) throw new Exception("fixture"); Enabled = enabled; return Task.CompletedTask; }
}
class WindowsVpn : IVpnOperations
{
    public WindowsVpn(Action hide) { }
    public static bool Recover, Fail, Wait;
    public static string Last;
    public static Profile Up;
    public bool HasRecovery => Recover;
    public bool IsUp(Profile profile) => Up == profile;
    public Task PrepareAsync(Profile profile, CancellationToken token) { Recover = true; return Task.CompletedTask; }
    public Task ConnectAsync(Profile profile, CancellationToken token)
    {
        if (Wait) return Task.Delay(-1, token);
        Up = profile;
        Offline.Connected = true;
        return Task.CompletedTask;
    }
    public Task DisconnectAsync(Profile profile)
    {
        Up = null;
        Last = profile.disconnect;
        Offline.Connected = false;
        return Task.CompletedTask;
    }
    public Task RestoreAsync() { Recover = Fail; return Task.CompletedTask; }
}
