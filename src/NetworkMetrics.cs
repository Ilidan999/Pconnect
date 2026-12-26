using System;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace Pconnect;

sealed class NetworkMetrics
{
    internal readonly record struct Counters(string Adapter, long Received, long Sent, long Timestamp);
    Counters? previous;

    public void Reset() => previous = null;

    // Reading the adapter may block. State belongs to the dispatcher, never to the worker.
    internal static Counters? Read(string name)
    {
        try
        {
            var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
            if (adapter == null) return null;
            var stats = adapter.GetIPStatistics();
            return new Counters(adapter.Id, stats.BytesReceived, stats.BytesSent, Stopwatch.GetTimestamp());
        }
        catch (Exception ex) when (ex is NetworkInformationException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal (double down, double up)? Sample(Counters? sample)
    {
        var last = previous;
        previous = sample;
        if (sample is not Counters now || last is not Counters before || now.Adapter != before.Adapter) return null;
        double seconds = Stopwatch.GetElapsedTime(before.Timestamp, now.Timestamp).TotalSeconds;
        long rx = now.Received - before.Received;
        long tx = now.Sent - before.Sent;
        if (seconds <= 0 || seconds >= 5 || rx < 0 || tx < 0) return null;
        return (8d * rx / seconds, 8d * tx / seconds);
    }

    public static string FormatRate(double bits) => bits >= 1_000_000
        ? $"{bits / 1_000_000:0.#} {Lang.T("mbps")}"
        : $"{bits / 1000:0} {Lang.T("kbps")}";

    public static async Task<long?> PingAsync(CancellationToken cancellation)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync("api.ipify.org", TimeSpan.FromSeconds(2), cancellationToken: cancellation);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (Exception ex) when (ex is PingException or OperationCanceledException or System.Net.Sockets.SocketException
            or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
