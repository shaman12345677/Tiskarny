using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Tiskarny.Services;

public static class IpRange
{
    public const int MaxHosts = 1024;

    public static bool TryParse(string? text, out IReadOnlyList<IPAddress> hosts, out string error)
    {
        hosts = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Zadejte síť, rozsah nebo adresu.";
            return false;
        }

        var tokens = text.Split([',', ';', '\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = new List<IPAddress>();
        foreach (var token in tokens)
        {
            if (!TryToken(token, out var expanded, out error))
                return false;
            list.AddRange(expanded);
            if (list.Count > MaxHosts)
            {
                error = $"Rozsah má víc než {MaxHosts} adres. Zužte ho, třeba na /24.";
                return false;
            }
        }

        hosts = list.Distinct().ToList();
        if (hosts.Count == 0)
        {
            error = "Rozsah neobsahuje žádnou adresu.";
            return false;
        }

        error = "";
        return true;
    }

    public static IReadOnlyList<string> LocalSubnets()
    {
        var result = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;
                    var bytes = address.Address.GetAddressBytes();
                    if (bytes[0] == 169 && bytes[1] == 254)
                        continue;
                    result.Add($"{bytes[0]}.{bytes[1]}.{bytes[2]}.0/24");
                }
            }
        }
        catch (NetworkInformationException)
        {
            return [];
        }

        return result.Distinct().ToList();
    }

    private static bool TryToken(string token, out List<IPAddress> hosts, out string error)
    {
        if (token.Contains('/'))
            return TryCidr(token, out hosts, out error);
        if (token.Contains('-'))
            return TrySpan(token, out hosts, out error);
        if (!TryIPv4(token, out var single))
        {
            hosts = [];
            error = $"Adresa {token} není platná IPv4 adresa.";
            return false;
        }

        hosts = [FromUInt(single)];
        error = "";
        return true;
    }

    private static bool TryCidr(string token, out List<IPAddress> hosts, out string error)
    {
        hosts = [];
        var parts = token.Split('/');
        if (parts.Length != 2 || !TryIPv4(parts[0], out var ip) || !int.TryParse(parts[1], out var prefix))
        {
            error = $"Síť {token} není platný zápis CIDR, například 192.168.1.0/24.";
            return false;
        }

        if (prefix is < 22 or > 32)
        {
            error = "Podporované jsou sítě /22 až /32. Větší síť rozdělte.";
            return false;
        }

        var hostBits = 32 - prefix;
        var count = hostBits == 0 ? 1u : 1u << hostBits;
        var mask = hostBits == 0 ? uint.MaxValue : uint.MaxValue << hostBits;
        var network = ip & mask;
        var start = prefix <= 30 ? network + 1 : network;
        var end = prefix <= 30 ? network + count - 2 : network + count - 1;
        hosts = Expand(start, end);
        error = "";
        return true;
    }

    private static bool TrySpan(string token, out List<IPAddress> hosts, out string error)
    {
        hosts = [];
        var dash = token.IndexOf('-');
        if (dash <= 0 || dash == token.Length - 1
            || !TryIPv4(token[..dash], out var start)
            || !TryIPv4(token[(dash + 1)..], out var end))
        {
            error = $"Rozsah {token} není platný. Použijte například 192.168.1.10-192.168.1.40.";
            return false;
        }

        if (end < start)
        {
            error = "Konec rozsahu je menší než začátek.";
            return false;
        }

        if ((ulong)end - start + 1 > MaxHosts)
        {
            error = $"Rozsah má víc než {MaxHosts} adres.";
            return false;
        }

        hosts = Expand(start, end);
        error = "";
        return true;
    }

    private static List<IPAddress> Expand(uint start, uint end)
    {
        var hosts = new List<IPAddress>();
        var value = start;
        while (true)
        {
            hosts.Add(FromUInt(value));
            if (value == end)
                break;
            value++;
        }

        return hosts;
    }

    private static bool TryIPv4(string text, out uint value)
    {
        value = 0;
        if (!IPAddress.TryParse(text.Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var bytes = ip.GetAddressBytes();
        value = (uint)((bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3]);
        return true;
    }

    private static IPAddress FromUInt(uint value) =>
        new(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
}

public static class HostCheck
{
    public static bool IsValid(string host)
    {
        if (host.Length is < 1 or > 255)
            return false;
        return host.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '[' or ']');
    }
}
