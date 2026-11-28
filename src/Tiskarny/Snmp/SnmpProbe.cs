using System.Net;
using System.Net.Sockets;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using SnmpTimeout = Lextm.SharpSnmpLib.Messaging.TimeoutException;

namespace Tiskarny.Snmp;

public sealed record ProbeResult(bool Responded, int Version, IReadOnlyList<MibBinding> Bindings, string? Failure)
{
    public static ProbeResult Down(string failure) => new(false, 0, [], failure);
}

public sealed record DiscoveredPrinter(string Host, string? Name, string? Model);

public sealed class SnmpProbe
{
    private static readonly string[] Scalars =
    [
        Oids.SysDescr,
        Oids.SysName,
        Oids.HrPrinterStatus + ".1",
        Oids.HrPrinterError + ".1",
        Oids.HrDeviceDescr + ".1",
        Oids.PrinterName + ".1",
        Oids.Serial + ".1",
        Oids.LifeCount + ".1.1",
        Oids.HpTotalPages,
        Oids.HpMonoPages,
        Oids.HpColorPages
    ];

    private static readonly string[] Tables =
    [
        Oids.Supplies,
        Oids.Inputs,
        Oids.Alerts,
        Oids.Console,
        Oids.LifeCount,
        Oids.HrPrinterTable,
        Oids.HrDeviceDescr,
        Oids.PrinterName,
        Oids.Serial
    ];

    public ProbeResult Read(string host, int port, string community, int pinnedVersion, int preferredVersion, int timeoutMs)
    {
        if (!TryEndpoint(host, port, out var endpoint, out var failure))
            return ProbeResult.Down(failure);

        var octet = new OctetString(string.IsNullOrWhiteSpace(community) ? "public" : community.Trim());
        var versions = Versions(pinnedVersion, preferredVersion);
        string? lastFailure = "Tiskárna neodpovídá na SNMP.";
        foreach (var version in versions)
        {
            try
            {
                var probe = Get(version, endpoint, octet, [Oids.SysDescr], timeoutMs);
                if (probe.Count == 0)
                {
                    lastFailure = "SNMP požadavek selhal. Zkontrolujte community a verzi.";
                    continue;
                }

                var map = new Dictionary<string, MibBinding>(StringComparer.Ordinal);
                foreach (var binding in probe)
                    map[binding.Oid] = binding;

                if (version == VersionCode.V2)
                    AddRange(map, Get(version, endpoint, octet, Scalars, timeoutMs));
                else
                {
                    foreach (var oid in Scalars)
                    {
                        try
                        {
                            AddRange(map, Get(version, endpoint, octet, [oid], timeoutMs));
                        }
                        catch (Exception ex) when (IsSnmp(ex))
                        {
                        }
                    }
                }

                foreach (var table in Tables)
                {
                    try
                    {
                        AddRange(map, Walk(version, endpoint, octet, table, timeoutMs));
                    }
                    catch (Exception ex) when (IsSnmp(ex))
                    {
                    }
                }

                return new ProbeResult(true, version == VersionCode.V1 ? 1 : 2, map.Values.ToList(), null);
            }
            catch (Exception ex) when (IsSnmp(ex))
            {
                lastFailure = ex is SnmpTimeout or SocketException or System.TimeoutException
                    ? "Tiskárna neodpovídá na SNMP."
                    : "SNMP požadavek selhal. Zkontrolujte community a verzi.";
            }
        }

        return ProbeResult.Down(lastFailure);
    }

    public DiscoveredPrinter? Identify(string host, int port, string community, int timeoutMs)
    {
        if (!TryEndpoint(host, port, out var endpoint, out _))
            return null;

        try
        {
            var octet = new OctetString(string.IsNullOrWhiteSpace(community) ? "public" : community.Trim());
            var bindings = Get(VersionCode.V2, endpoint, octet,
            [
                Oids.SysDescr,
                Oids.SysName,
                Oids.HrPrinterStatus + ".1",
                Oids.HrDeviceDescr + ".1"
            ], timeoutMs);
            if (bindings.Count == 0)
                return null;

            var byOid = bindings.ToDictionary(b => b.Oid, b => b, StringComparer.Ordinal);
            var description = Text(byOid, Oids.SysDescr);
            var hasStatus = byOid.TryGetValue(Oids.HrPrinterStatus + ".1", out var status) && status.Data is MibData.Int;
            if (!hasStatus && !LooksLikePrinter(description))
                return null;

            var name = Text(byOid, Oids.SysName);
            var model = Text(byOid, Oids.HrDeviceDescr + ".1") ?? description;
            return new DiscoveredPrinter(host, name, model);
        }
        catch (Exception ex) when (IsSnmp(ex))
        {
            return null;
        }
    }

    private static IEnumerable<VersionCode> Versions(int pinned, int preferred)
    {
        if (pinned is 1)
            return [VersionCode.V1];
        if (pinned is 2)
            return [VersionCode.V2];
        return preferred == 1
            ? [VersionCode.V1, VersionCode.V2]
            : [VersionCode.V2, VersionCode.V1];
    }

    private static List<MibBinding> Get(VersionCode version, IPEndPoint endpoint, OctetString community, IReadOnlyList<string> oids, int timeoutMs)
    {
        var request = oids.Select(oid => new Variable(new ObjectIdentifier(oid))).ToList();
        var response = Messenger.Get(version, endpoint, community, request, Math.Max(200, timeoutMs));
        return response.Select(Convert).Where(item => item is not null).Cast<MibBinding>().ToList();
    }

    private static List<MibBinding> Walk(VersionCode version, IPEndPoint endpoint, OctetString community, string table, int timeoutMs)
    {
        var list = new List<Variable>();
        var oid = new ObjectIdentifier(table);
        var timeout = Math.Max(200, timeoutMs);
        if (version == VersionCode.V2)
        {
            Messenger.BulkWalk(VersionCode.V2, endpoint, community, OctetString.Empty, oid, list, timeout, 10,
                WalkMode.WithinSubtree, null!, null!);
        }
        else
        {
            Messenger.Walk(VersionCode.V1, endpoint, community, oid, list, timeout, WalkMode.WithinSubtree);
        }

        return list.Select(Convert).Where(item => item is not null).Cast<MibBinding>().ToList();
    }

    private static MibBinding? Convert(Variable variable)
    {
        var oid = variable.Id.ToString().Trim().Trim('.');
        MibData? data = variable.Data switch
        {
            Integer32 integer => new MibData.Int(integer.ToInt32()),
            Gauge32 gauge => new MibData.Int(gauge.ToUInt32()),
            Counter32 counter => new MibData.Int(counter.ToUInt32()),
            Counter64 counter => new MibData.Int(unchecked((long)counter.ToUInt64())),
            TimeTicks ticks => new MibData.Int(ticks.ToUInt32()),
            OctetString text => new MibData.Raw(text.GetRaw()),
            _ => null
        };
        return data is null ? null : new MibBinding(oid, data);
    }

    private static void AddRange(Dictionary<string, MibBinding> map, IEnumerable<MibBinding> bindings)
    {
        foreach (var binding in bindings)
            map[binding.Oid] = binding;
    }

    private static bool TryEndpoint(string host, int port, out IPEndPoint endpoint, out string failure)
    {
        endpoint = new IPEndPoint(IPAddress.None, port);
        failure = "";
        var trimmed = host.Trim().Trim('[', ']');
        try
        {
            if (IPAddress.TryParse(trimmed, out var address))
            {
                endpoint = new IPEndPoint(address, port);
                return true;
            }

            var resolved = Dns.GetHostAddresses(trimmed);
            var chosen = resolved.FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork) ?? resolved.FirstOrDefault();
            if (chosen is null)
            {
                failure = "Adresu tiskárny se nepodařilo přeložit.";
                return false;
            }

            endpoint = new IPEndPoint(chosen, port);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            failure = "Adresu tiskárny se nepodařilo přeložit.";
            return false;
        }
    }

    private static string? Text(IReadOnlyDictionary<string, MibBinding> byOid, string oid)
    {
        if (!byOid.TryGetValue(oid, out var binding))
            return null;
        var text = binding.Data switch
        {
            MibData.Text value => value.Value,
            MibData.Raw raw => PrinterText.Decode(raw.Value),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static bool LooksLikePrinter(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return false;
        var text = description.ToLowerInvariant();
        string[] keys =
        [
            "printer", "laserjet", "mfp", "copier", "kyocera", "ecosys", "taskalfa", "canon", "imagerunner",
            "brother", "epson", "xerox", "phaser", "versalink", "ricoh", "lexmark", "konica", "bizhub",
            "sharp", "oki", "samsung", "develop", "toshiba", "hp ", "hewlett", "dell", "pantum", "zebra",
            "sindoh", "utax", "olivetti"
        ];
        return keys.Any(text.Contains);
    }

    private static bool IsSnmp(Exception ex) =>
        ex is SnmpTimeout or System.TimeoutException or SocketException or ErrorException or OperationException or SnmpException or IOException;
}
