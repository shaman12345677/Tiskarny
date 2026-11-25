using System.Collections.Concurrent;
using Tiskarny.Snmp;

namespace Tiskarny.Services;

public sealed class NetworkScanner(SnmpProbe probe)
{
    public async Task<IReadOnlyList<DiscoveredPrinter>> ScanAsync(
        IReadOnlyList<System.Net.IPAddress> hosts,
        int port,
        string community,
        int timeoutMs,
        CancellationToken ct)
    {
        var found = new ConcurrentBag<DiscoveredPrinter>();
        await Parallel.ForEachAsync(hosts, new ParallelOptions
        {
            MaxDegreeOfParallelism = 40,
            CancellationToken = ct
        }, (address, token) =>
        {
            token.ThrowIfCancellationRequested();
            var hit = probe.Identify(address.ToString(), port, community, timeoutMs);
            if (hit is not null)
                found.Add(hit);
            return ValueTask.CompletedTask;
        });

        return found
            .OrderBy(item => item.Host, StringComparer.Ordinal)
            .ToList();
    }
}
