using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace Pconnect;

enum ConnectionPhase { Idle, Connecting, Cancelling, Connected, Disconnecting, Restoring }

interface IVpnOperations
{
    bool HasRecovery { get; }
    bool IsUp(Profile profile);
    Task PrepareAsync(Profile profile, CancellationToken cancellation);
    Task ConnectAsync(Profile profile, CancellationToken cancellation);
    Task DisconnectAsync(Profile profile);
    Task RestoreAsync();
}

// All transitions run on the window dispatcher. Only an in-flight connection can be cancelled.
sealed class ConnectionSession(IVpnOperations vpn, Action<string> log)
{
    Profile selected;
    Profile active;
    CancellationTokenSource attempt;

    public Profile Current => active ?? selected;
    public ConnectionPhase Phase { get; private set; }
    public bool Busy => Phase is not (ConnectionPhase.Idle or ConnectionPhase.Connected);
    public bool HasRecovery => vpn.HasRecovery;
    public bool NeedsRecovery => Phase == ConnectionPhase.Idle && HasRecovery;
    public string Notice { get; private set; }
    public event Action Changed;

    void SetPhase(ConnectionPhase phase, string notice = null)
    {
        Phase = phase;
        Notice = notice;
        Changed?.Invoke();
    }

    public void Select(Profile profile, Profile previous = null)
    {
        selected = profile;
        // Settings load a new configuration. Retain the original adapter and disconnect
        // command until this session ends, even when the profile was edited or removed.
        if (Phase != ConnectionPhase.Idle)
        {
            Changed?.Invoke();
            return;
        }
        var running = IsUp(previous);
        if (running == false)
        {
            ObserveIdle();
            return;
        }
        active = previous;
        SetPhase(ConnectionPhase.Connected, running == null ? "adapter_unavailable" : null);
    }

    bool? IsUp(Profile profile)
    {
        if (profile == null) return false;
        try { return vpn.IsUp(profile); }
        catch (NetworkInformationException ex)
        {
            if (Notice != "adapter_unavailable") log(ex.Message);
            return null;
        }
    }

    void ObserveIdle(string notice = null)
    {
        var ended = active;
        active = null;
        var up = IsUp(selected);
        if (up == true)
        {
            active = selected;
            if (ended != selected && notice == "vpn_dropped") notice = null;
            SetPhase(ConnectionPhase.Connected, notice);
            return;
        }
        if (up == null) notice = "adapter_unavailable";
        else if (vpn.HasRecovery) notice ??= "restore_pending";
        else if (selected == null) notice ??= "first_profile_hint";
        SetPhase(ConnectionPhase.Idle, notice);
    }

    public async Task<Profile> PollAsync()
    {
        if (Busy || Current == null) return null;
        var up = IsUp(Current);
        if (up == null)
        {
            if (Notice != "adapter_unavailable") SetPhase(Phase, "adapter_unavailable");
            return null;
        }
        if (Phase == ConnectionPhase.Connected && !up.Value)
        {
            var dropped = active;
            await FinishAsync("vpn_dropped");
            return dropped;
        }
        if (Phase == ConnectionPhase.Idle && up.Value)
        {
            active = selected;
            SetPhase(ConnectionPhase.Connected);
        }
        else if (Notice == "adapter_unavailable") SetPhase(Phase, NeedsRecovery ? "restore_pending" : null);
        return null;
    }

    public void Cancel()
    {
        if (Phase != ConnectionPhase.Connecting || attempt == null) return;
        SetPhase(ConnectionPhase.Cancelling);
        attempt.Cancel();
    }

    public async Task ConnectAsync(Profile reconnect = null)
    {
        if (Phase != ConnectionPhase.Idle) return;
        var profile = reconnect ?? selected;
        if (profile == null) return;
        var up = IsUp(profile);
        if (up == true)
        {
            active = profile;
            SetPhase(ConnectionPhase.Connected);
            return;
        }
        if (up == null || HasRecovery)
        {
            SetPhase(Phase, up == null ? "adapter_unavailable" : "restore_pending");
            return;
        }
        if (string.IsNullOrWhiteSpace(profile.connect) || string.IsNullOrWhiteSpace(profile.disconnect))
        {
            SetPhase(Phase, "missing_actions");
            return;
        }

        using var source = new CancellationTokenSource();
        attempt = source;
        active = profile;
        SetPhase(ConnectionPhase.Connecting);
        bool sent = false;
        string failure;
        try
        {
            await vpn.PrepareAsync(profile, source.Token);
            source.Token.ThrowIfCancellationRequested();
            sent = true;
            await vpn.ConnectAsync(profile, source.Token);
            source.Token.ThrowIfCancellationRequested();
            if (IsUp(profile) == true)
            {
                SetPhase(ConnectionPhase.Connected);
                return;
            }
            failure = "tunnel_unverified";
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            failure = "connect_cancelled";
        }
        catch (Exception ex)
        {
            failure = !sent ? "prepare_failed" : ex switch
            {
                TimeoutException => "connect_timeout",
                System.ComponentModel.Win32Exception => "launch_failed",
                _ => "connect_error"
            };
            log(ex.Message);
        }
        finally { attempt = null; }

        // A URI handler can still bring the tunnel up after the user cancels the wait.
        if (sent && (source.IsCancellationRequested || failure == "connect_timeout"))
        {
            if (Phase != ConnectionPhase.Cancelling) SetPhase(ConnectionPhase.Cancelling);
            try { await vpn.DisconnectAsync(profile); }
            catch (Exception ex) { log(ex.Message); }
        }
        await FinishAsync(failure);
    }

    public async Task DisconnectAsync()
    {
        if (Phase != ConnectionPhase.Connected) return;
        if (string.IsNullOrWhiteSpace(active.disconnect) && IsUp(active) != false)
        {
            SetPhase(Phase, "manual_disconnect");
            return;
        }
        SetPhase(ConnectionPhase.Disconnecting);
        try
        {
            if (IsUp(active) != false) await vpn.DisconnectAsync(active);
        }
        catch (Exception ex) { log(ex.Message); }
        await FinishAsync(null);
    }

    public async Task RetryRestoreAsync()
    {
        if (NeedsRecovery) await FinishAsync(null);
    }

    async Task FinishAsync(string notice)
    {
        // A timeout or a temporary failure to enumerate adapters isn't a confirmed
        // disconnect. Keep the profile pinned and its recovery journal intact.
        var up = IsUp(Current);
        if (up != false)
        {
            active ??= selected;
            if (up == null) notice = "adapter_unavailable";
            else if (Phase is ConnectionPhase.Disconnecting or ConnectionPhase.Cancelling) notice = "disconnect_timeout";
            SetPhase(ConnectionPhase.Connected, notice);
            return;
        }
        if (vpn.HasRecovery)
        {
            SetPhase(ConnectionPhase.Restoring);
            try
            {
                await vpn.RestoreAsync();
                if (vpn.HasRecovery) notice = "restore_failed";
            }
            catch (Exception ex)
            {
                log(ex.Message);
                notice = "restore_failed";
            }
        }
        ObserveIdle(notice);
    }
}
