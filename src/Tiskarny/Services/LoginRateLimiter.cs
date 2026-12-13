using System.Collections.Concurrent;
using System.Net;

namespace Tiskarny.Services;

/// <summary>Jednoduchý in-memory limit pokusů o přihlášení (web + API).</summary>
public sealed class LoginRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int MaxAttempts = 8;

    private readonly ConcurrentDictionary<string, AttemptWindow> attempts = new(StringComparer.Ordinal);

    public bool IsBlocked(HttpContext http) =>
        IsBlocked(ClientKey(http));

    public bool IsBlocked(string clientKey)
    {
        Prune();
        if (!attempts.TryGetValue(clientKey, out var window))
            return false;
        return window.Count >= MaxAttempts && DateTime.UtcNow - window.StartedUtc < Window;
    }

    public void RegisterFailure(HttpContext http) => RegisterFailure(ClientKey(http));

    public void RegisterFailure(string clientKey)
    {
        Prune();
        attempts.AddOrUpdate(
            clientKey,
            _ => new AttemptWindow(DateTime.UtcNow, 1),
            (_, existing) =>
            {
                if (DateTime.UtcNow - existing.StartedUtc >= Window)
                    return new AttemptWindow(DateTime.UtcNow, 1);
                return existing with { Count = existing.Count + 1 };
            });
    }

    public void RegisterSuccess(HttpContext http) => RegisterSuccess(ClientKey(http));

    public void RegisterSuccess(string clientKey) => attempts.TryRemove(clientKey, out _);

    public static string ClientKey(HttpContext http)
    {
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null)
            return "unknown";
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        return ip.ToString();
    }

    private void Prune()
    {
        var cutoff = DateTime.UtcNow - Window;
        foreach (var pair in attempts)
        {
            if (pair.Value.StartedUtc < cutoff)
                attempts.TryRemove(pair.Key, out _);
        }
    }

    private sealed record AttemptWindow(DateTime StartedUtc, int Count);
}

public static class LocalRequest
{
    public static bool IsLoopback(HttpContext http)
    {
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null)
            return false;
        if (IPAddress.IsLoopback(ip))
            return true;
        // Za reverse proxy bez ForwardedHeaders bereme jen přímý loopback.
        return false;
    }
}
