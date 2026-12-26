using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pconnect;

sealed class WindowsVpn(Action hideClient) : IVpnOperations
{
    public bool HasRecovery =>
        File.Exists(Path.Combine(ConfigStore.AppDataDir, "saved-services.json")) ||
        File.Exists(Path.Combine(ConfigStore.AppDataDir, "saved-processes.json"));

    public bool IsUp(Profile profile) =>
        !string.IsNullOrWhiteSpace(profile.adapter) &&
        NetworkInterface.GetAllNetworkInterfaces().Any(n =>
            n.Name.Equals(profile.adapter.Trim(), StringComparison.OrdinalIgnoreCase) &&
            n.OperationalStatus == OperationalStatus.Up);

    public Task PrepareAsync(Profile profile, CancellationToken cancellation)
    {
        var keywords = profile.interferingKeywords.AsEnumerable();
        if (profile.useDefaultKeywords) keywords = keywords.Concat(Profile.DefaultKeywords);
        var targets = new
        {
            services = profile.interferingServices,
            processes = profile.interferingProcesses,
            keywords = keywords.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToArray()
        };
        if (targets.services.Count + targets.processes.Count + targets.keywords.Length == 0)
            return Task.CompletedTask;
        // Once the journal is being written, let the bounded stop operation finish
        // before cancellation can start the inverse operation.
        cancellation.ThrowIfCancellationRequested();
        return ManageProgramsAsync("stop", JsonSerializer.Serialize(targets));
    }

    public Task RestoreAsync() => ManageProgramsAsync("restore", "");

    static Task ManageProgramsAsync(string mode, string targets)
    {
        using var reader = new StreamReader(typeof(WindowsVpn).Assembly.GetManifestResourceStream("Pconnect.Interference.ps1"));
        return PowerShell.RunAsync(mode == "restore" ? "Восстановление программ" : "Остановка программ",
            reader.ReadToEnd(), new()
            {
                ["PCONNECT_STATE"] = ConfigStore.AppDataDir,
                ["PCONNECT_MODE"] = mode,
                ["PCONNECT_TARGETS"] = targets
            });
    }

    public Task ConnectAsync(Profile profile, CancellationToken cancellation) =>
        SwitchAsync(profile, true, cancellation);

    public Task DisconnectAsync(Profile profile) => SwitchAsync(profile, false, CancellationToken.None);

    async Task SwitchAsync(Profile profile, bool connect, CancellationToken cancellation)
    {
        var command = connect ? profile.connect : profile.disconnect;
        if (string.IsNullOrWhiteSpace(command)) throw new InvalidOperationException(Lang.T("missing_actions"));
        bool detect = connect && string.IsNullOrWhiteSpace(profile.adapter);
        var alreadyUp = detect ? NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        bool uri = command.Contains("://");
        var info = uri ? new ProcessStartInfo(command) { UseShellExecute = true }
            : new ProcessStartInfo("cmd.exe", "/c " + command) { CreateNoWindow = true, UseShellExecute = false };
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(info);
        var elapsed = Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(connect ? 40 : 15);
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (elapsed.Elapsed < TimeSpan.FromSeconds(2.4)) hideClient();
            if (detect)
            {
                var name = ConfigStore.DetectAdapterName(alreadyUp);
                if (!string.IsNullOrEmpty(name))
                {
                    profile.adapter = name;
                    return;
                }
            }
            else if (IsUp(profile) == connect && (connect || elapsed.Elapsed.TotalSeconds >= 1)) return;
            if (!uri && process is { HasExited: true } && process.ExitCode != 0)
                throw new InvalidOperationException($"VPN CLI: {process.ExitCode}");
            if (elapsed.Elapsed >= limit)
                throw new TimeoutException(Lang.T(connect ? "connect_timeout" : "disconnect_timeout"));
            await Task.Delay(elapsed.Elapsed.TotalSeconds < 2.4 ? 150 : 500, cancellation);
        }
    }
}
