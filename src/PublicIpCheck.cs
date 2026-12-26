using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pconnect;

enum IpStatus { Empty, Checking, Ready, Changed, Unchanged, NoBaseline, Unavailable }

sealed record PublicIp(IPAddress Address, IpStatus Status, string Location = "", string Country = "");

sealed class PublicIpCheck(HttpClient http)
{
    // A socket opened before the VPN switched can still use the old route.
    static readonly HttpClient Client = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero });
    public PublicIpCheck() : this(Client) { }

    CancellationTokenSource pending;
    public PublicIp Result { get; private set; } = new(null, IpStatus.Empty);
    public event Action Changed;

    void Publish(PublicIp result)
    {
        Result = result;
        Changed?.Invoke();
    }

    public void Clear()
    {
        var old = pending;
        pending = null;
        old?.Cancel();
        Publish(new(null, IpStatus.Empty));
    }

    public async Task RefreshAsync(bool connected, IPAddress baseline)
    {
        using var request = new CancellationTokenSource();
        var old = pending;
        pending = request;
        old?.Cancel();
        Publish(new(null, IpStatus.Checking));
        try
        {
            var address = await FindAddressAsync(connected ? baseline : null, request.Token);
            if (pending != request) return;
            if (address == null)
            {
                Publish(new(null, IpStatus.Unavailable));
                return;
            }

            var status = IpStatus.Ready;
            if (connected)
            {
                status = baseline == null ? IpStatus.NoBaseline :
                    address.Equals(baseline) ? IpStatus.Unchanged : IpStatus.Changed;
            }
            var result = new PublicIp(address, status);
            Publish(result);

            // Location is optional. It must never hold up the address or discard it.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var json = await http.GetStringAsync($"https://ipinfo.io/{address}/json", timeout.Token).WaitAsync(timeout.Token);
            var place = JsonSerializer.Deserialize<Location>(json);
            if (pending == request && place?.country is { Length: 2 } country)
            {
                var name = string.IsNullOrWhiteSpace(place.city) ? country : $"{place.city}, {country}";
                Publish(result with { Location = name, Country = country });
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { }
        finally { if (pending == request) pending = null; }
    }

    async Task<IPAddress> FindAddressAsync(IPAddress baseline, CancellationToken cancellation)
    {
        IPAddress address = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (attempt > 0) await Task.Delay(1500, timeout.Token);
                var sample = await GetAddressAsync(timeout.Token);
                if (sample == null) continue;
                address = sample;
                if (!sample.Equals(baseline)) break;
            }
        }
        catch (OperationCanceledException) { }
        return address;
    }

    sealed record Location(string country, string city);

    async Task<IPAddress> GetAddressAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var response = await http.GetStringAsync("https://api.ipify.org", timeout.Token).WaitAsync(timeout.Token);
            var text = response.Trim();
            if (IPAddress.TryParse(text, out var address) &&
                (address.AddressFamily == AddressFamily.InterNetworkV6 || address.ToString() == text))
                return address;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        return null;
    }
}
