using System.Net;
using System.Net.NetworkInformation;
using Pconnect;

static void Check(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    Console.WriteLine("PASS  " + description);
}

ProfileChecks.Run(Check);

var first = new Profile { name = "First", adapter = "tun-A", connect = "on-A", disconnect = "off-A" };
var second = new Profile { name = "Second", adapter = "tun-B", connect = "on-B", disconnect = "off-B" };
var vpn = new SimulatedVpn();
var session = new ConnectionSession(vpn, _ => { });
session.Select(first);
await session.ConnectAsync();
session.Select(second);
Check(!session.Busy && session.Current == first, "Selecting a different profile preserves the active session");
await session.DisconnectAsync();
Check(vpn.LastCommand == "off-A" && session.Current == second && !vpn.HasRecovery,
    "Disconnect uses the original command, restores programs and switches profiles");

vpn.Up = first;
vpn.HasRecovery = true;
session.Select(second, first);
Check(session.Current == first && session.Phase == ConnectionPhase.Connected, "Restart recognizes the previous live adapter");
vpn.ReadFailure = true;
await session.PollAsync();
Check(session.Notice == "adapter_unavailable" && vpn.HasRecovery, "Adapter query failure does not consume recovery data");
vpn.ReadFailure = false;
vpn.Up = null;
vpn.FailRestore = true;
var dropped = await session.PollAsync();
Check(dropped == first && session.Notice == "restore_failed" && session.NeedsRecovery, "Drop retains failed recovery");
var starts = vpn.Starts;
await session.ConnectAsync();
Check(vpn.Starts == starts && session.NeedsRecovery, "New session cannot overwrite a pending recovery file");
vpn.FailRestore = false;
await session.RetryRestoreAsync();
Check(!session.NeedsRecovery && session.Notice == null, "Manual recovery succeeds without a new connection");

vpn.Preparing = true;
var attempt = session.ConnectAsync();
session.Cancel();
await attempt;
Check(vpn.Starts == starts && !vpn.HasRecovery && session.Notice == "connect_cancelled",
    "Cancellation during preparation restores services without launching the VPN");
vpn.Preparing = false;
vpn.Waiting = true;
attempt = session.ConnectAsync();
await session.ConnectAsync();
await session.PollAsync();
session.Cancel();
session.Cancel();
await attempt;
Check(vpn.Starts == starts + 1 && vpn.LastCommand == "off-B" && !vpn.HasRecovery,
    "Cancellation after launch compensates exactly one connect attempt");
vpn.Waiting = false;
vpn.FailPrepare = true;
await session.ConnectAsync();
Check(session.Notice == "prepare_failed" && !vpn.HasRecovery, "Partial preparation failure rolls back");
vpn.FailPrepare = false;
vpn.Timeout = true;
await session.ConnectAsync();
Check(session.Notice == "connect_timeout" && !vpn.HasRecovery, "Adapter timeout restores services");
vpn.Timeout = false;
vpn.DropAtActivation = true;
await session.ConnectAsync();
Check(session.Notice == "tunnel_unverified" && !vpn.HasRecovery, "Drop between activation and confirmation rolls back");
vpn.DropAtActivation = false;
await session.ConnectAsync();
vpn.RefuseDisconnect = true;
await session.DisconnectAsync();
Check(session.Notice == "disconnect_timeout" && session.Phase == ConnectionPhase.Connected && vpn.HasRecovery,
    "An active adapter prevents premature recovery after disconnect timeout");
vpn.RefuseDisconnect = false;

var baseline = IPAddress.Parse("192.0.2.1");
var handler = new SimulatedNetwork();
using var http = new HttpClient(handler);
var ip = new PublicIpCheck(http);
var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
handler.Next = () => pending.Task;
var check = ip.RefreshAsync(true, baseline);
Check(ip.Result.Status == IpStatus.Checking && !session.Busy, "IP check leaves the connected session interactive");
vpn.Up = null;
await session.PollAsync();
Check(!vpn.HasRecovery && session.Notice == "vpn_dropped", "Drop while IP is pending restores services");
handler.Next = () => Task.FromResult("198.51.100.10");
await ip.RefreshAsync(false, null);
pending.SetResult("192.0.2.88");
await check;
Check(ip.Result.Address.ToString() == "198.51.100.10" && ip.Result.Status == IpStatus.Ready,
    "A stale HTTP response cannot overwrite a newer check");
handler.Next = () => Task.FromResult("2001:db8::1");
handler.Geo = "bad json";
await ip.RefreshAsync(true, null);
Check(ip.Result.Address.Equals(IPAddress.Parse("2001:db8::1")) && ip.Result.Status == IpStatus.NoBaseline,
    "Unknown baseline and failed geolocation preserve a valid address");
handler.Geo = """{"city":"Example","country":"GB"}""";
var samples = new Queue<string>(["192.0.2.1", "198.51.100.11"]);
handler.Next = () => Task.FromResult(samples.Dequeue());
var locations = handler.Locations;
await ip.RefreshAsync(true, baseline);
Check(ip.Result.Status == IpStatus.Changed && ip.Result.Country == "GB" && handler.Locations == locations + 1,
    "One retry pipeline fetches location only for the final IP");
handler.Next = () => Task.FromResult("192.0.2.1");
await ip.RefreshAsync(true, baseline);
Check(ip.Result.Status == IpStatus.Unchanged && ip.Result.Address.Equals(baseline),
    "Unchanged IP is displayed with its own status");
handler.Next = () => Task.FromResult("not an address");
await ip.RefreshAsync(true, baseline);
Check(ip.Result.Status == IpStatus.Unavailable && ip.Result.Address == null, "Malformed responses do not become IP addresses");
handler.WaitForCancellation = true;
var interrupted = ip.RefreshAsync(true, baseline);
ip.Clear();
await interrupted.WaitAsync(TimeSpan.FromSeconds(1));
Check(ip.Result.Status == IpStatus.Empty, "Stopping a session cancels its pending request and clears the display");
await ip.RefreshAsync(true, baseline).WaitAsync(TimeSpan.FromSeconds(14));
Check(ip.Result.Status == IpStatus.Unavailable, "Unresponsive requests respect the total IP deadline");
await RecoveryChecks.RunAsync();

sealed class SimulatedVpn : IVpnOperations
{
    public Profile Up;
    public bool HasRecovery { get; set; }
    public int Starts;
    public string LastCommand;
    public bool ReadFailure, FailRestore, Preparing, Waiting, FailPrepare, Timeout, DropAtActivation, RefuseDisconnect;

    public bool IsUp(Profile profile) => ReadFailure ? throw new NetworkInformationException() : Up == profile;

    public async Task PrepareAsync(Profile profile, CancellationToken cancellation)
    {
        HasRecovery = true;
        if (FailPrepare) throw new IOException();
        if (Preparing) await Task.Delay(-1, cancellation);
    }

    public async Task ConnectAsync(Profile profile, CancellationToken cancellation)
    {
        Starts++;
        LastCommand = profile.connect;
        if (Waiting) await Task.Delay(-1, cancellation);
        if (Timeout) throw new TimeoutException();
        if (!DropAtActivation) Up = profile;
    }

    public Task DisconnectAsync(Profile profile)
    {
        LastCommand = profile.disconnect;
        if (RefuseDisconnect) throw new TimeoutException();
        Up = null;
        return Task.CompletedTask;
    }

    public Task RestoreAsync()
    {
        if (FailRestore) throw new IOException();
        HasRecovery = false;
        return Task.CompletedTask;
    }
}

sealed class SimulatedNetwork : HttpMessageHandler
{
    public Func<Task<string>> Next;
    public int Locations;
    public string Geo = "{}";
    public bool WaitForCancellation;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        if (WaitForCancellation) await Task.Delay(-1, cancellation);
        bool location = request.RequestUri.Host == "ipinfo.io";
        if (location) Locations++;
        var text = location ? Geo : await Next();
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) };
    }
}
