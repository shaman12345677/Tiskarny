using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;

namespace Tiskarny.Services;

public sealed class ApiTokenService(AppDb db)
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(180);

    public async Task<(string PlainToken, ApiToken Row)> CreateAsync(string? label, CancellationToken ct)
    {
        var plain = "tk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var row = new ApiToken
        {
            Id = Guid.NewGuid(),
            TokenHash = Hash(plain),
            Label = string.IsNullOrWhiteSpace(label) ? "iOS" : label.Trim(),
            CreatedUtc = DateTime.UtcNow,
            ExpiresUtc = DateTime.UtcNow.Add(DefaultLifetime)
        };
        db.ApiTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return (plain, row);
    }

    public async Task<ApiToken?> FindValidAsync(string? plainToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(plainToken))
            return null;
        var hash = Hash(plainToken.Trim());
        var row = await db.ApiTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (row is null || row.ExpiresUtc <= DateTime.UtcNow)
            return null;
        row.LastUsedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return row;
    }

    public async Task<bool> RevokeAsync(string? plainToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(plainToken))
            return false;
        var hash = Hash(plainToken.Trim());
        var row = await db.ApiTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (row is null)
            return false;
        db.ApiTokens.Remove(row);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public static string Hash(string plainToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(plainToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
