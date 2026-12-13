using System.Security.Cryptography;
using System.Text;

namespace Tiskarny.Security;

/// <summary>
/// AES-256-GCM schránka pro citlivé hodnoty (SMTP heslo, APNs .p8, SNMP community).
/// <list type="bullet">
/// <item><c>tiskarny.s2.</c> — klíč odvozený ze stroje; pro tajemství v DB na jednom serveru.</item>
/// <item><c>tiskarny.s1.</c> — distribuční obfuskace v binárce (release <c>apns.sealed</c>);
///   dešifruje se na libovolném PC. Není náhrada za secret vault — plaintext .p8 do gitu nepatří.</item>
/// </list>
/// </summary>
public static class SecretBox
{
    public const string PrefixV1 = "tiskarny.s1.";
    public const string PrefixV2 = "tiskarny.s2.";
    public const string Prefix = PrefixV2;

    // Distribuční materiál s1 (v binárce) — pro release apns.sealed + migraci starých DB.
    private static readonly byte[] PartA =
    [
        0xA3, 0x19, 0x5E, 0xC2, 0x77, 0x0B, 0xD4, 0x91,
        0x3F, 0x68, 0xE1, 0x2C, 0x94, 0x57, 0x0A, 0xBD
    ];

    private static readonly byte[] PartB =
    [
        0x5C, 0xE6, 0x21, 0x8F, 0x14, 0xA9, 0x73, 0x40,
        0xD8, 0x05, 0xBE, 0x6A, 0xF1, 0x3C, 0x87, 0x29
    ];

    private static readonly byte[] PartC =
    [
        0x11, 0xC8, 0x46, 0x9D, 0x2A, 0xF5, 0x60, 0x83,
        0xE7, 0x1B, 0x4F, 0xA0, 0x75, 0xD2, 0x08, 0x6E
    ];

    private static readonly byte[] AadV1 = Encoding.UTF8.GetBytes("tiskarny-apns-appstore-v1");
    private static readonly byte[] AadV2 = Encoding.UTF8.GetBytes("tiskarny-secretbox-v2");

    public static bool IsSealed(string? value) =>
        !string.IsNullOrEmpty(value)
        && (value.StartsWith(PrefixV2, StringComparison.Ordinal)
            || value.StartsWith(PrefixV1, StringComparison.Ordinal));

    public static bool IsLegacySealed(string? value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith(PrefixV1, StringComparison.Ordinal);

    public static string Seal(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        return SealWith(plaintext, DeriveMachineKey(), AadV2, PrefixV2);
    }

    /// <summary>
    /// Schránka pro soubory v release balíčku (stejný klíč na všech instalacích).
    /// Používej jen v CI ze secretů — výsledek necommituj do gitu.
    /// </summary>
    public static string SealDistributable(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        return SealWith(plaintext, DeriveLegacyKey(), AadV1, PrefixV1);
    }

    public static string Unseal(string sealedValue)
    {
        if (string.IsNullOrEmpty(sealedValue))
            throw new CryptographicException("Hodnota není zašifrovaná schránka.");

        if (sealedValue.StartsWith(PrefixV2, StringComparison.Ordinal))
            return UnsealWith(sealedValue, PrefixV2, DeriveMachineKey(), AadV2);

        if (sealedValue.StartsWith(PrefixV1, StringComparison.Ordinal))
            return UnsealWith(sealedValue, PrefixV1, DeriveLegacyKey(), AadV1);

        throw new CryptographicException("Hodnota není zašifrovaná schránka.");
    }

    public static bool TryUnseal(string? sealedValue, out string plaintext)
    {
        plaintext = "";
        if (!IsSealed(sealedValue))
            return false;
        try
        {
            plaintext = Unseal(sealedValue!);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pokud je hodnota s1, přešifruje na s2. Jinak vrátí beze změny.</summary>
    public static string MigrateToCurrent(string sealedValue)
    {
        if (!IsLegacySealed(sealedValue))
            return sealedValue;
        if (!TryUnseal(sealedValue, out var plain) || plain.Length == 0)
            return sealedValue;
        try
        {
            return Seal(plain);
        }
        finally
        {
            // plaintext zůstává v managed stringu — nelze spolehlivě vynulovat.
        }
    }

    private static string SealWith(string plaintext, byte[] key, byte[] aad, string prefix)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plain, cipher, tag, aad);

        var packed = new byte[nonce.Length + cipher.Length + tag.Length];
        Buffer.BlockCopy(nonce, 0, packed, 0, nonce.Length);
        Buffer.BlockCopy(cipher, 0, packed, nonce.Length, cipher.Length);
        Buffer.BlockCopy(tag, 0, packed, nonce.Length + cipher.Length, tag.Length);
        CryptographicOperations.ZeroMemory(plain);
        CryptographicOperations.ZeroMemory(key);
        return prefix + Convert.ToBase64String(packed);
    }

    private static string UnsealWith(string sealedValue, string prefix, byte[] key, byte[] aad)
    {
        var packed = Convert.FromBase64String(sealedValue[prefix.Length..]);
        if (packed.Length < 12 + 16 + 1)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new CryptographicException("Poškozená schránka.");
        }

        var nonce = packed.AsSpan(0, 12);
        var tag = packed.AsSpan(packed.Length - 16, 16);
        var cipher = packed.AsSpan(12, packed.Length - 12 - 16);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain, aad);
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] DeriveLegacyKey()
    {
        var key = new byte[32];
        for (var i = 0; i < 16; i++)
        {
            key[i] = (byte)(PartA[i] ^ PartB[i] ^ 0x5A);
            key[16 + i] = (byte)(PartB[i] ^ PartC[i] ^ 0xA5);
        }

        var mix = SHA256.HashData(Encoding.UTF8.GetBytes("cz.samek.tiskarny|apns|2026"));
        for (var i = 0; i < 32; i++)
            key[i] ^= mix[i];
        return key;
    }

    private static byte[] DeriveMachineKey()
    {
        var machine = ReadMachineId();
        var material = Encoding.UTF8.GetBytes("tiskarny|secretbox|v2|" + machine);
        return SHA256.HashData(material);
    }

    private static string ReadMachineId()
    {
        try
        {
            foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
            {
                if (!File.Exists(path))
                    continue;
                var id = File.ReadAllText(path).Trim();
                if (id.Length > 0)
                    return id;
            }

            // Windows / obecný fallback: stabilní cesta dat + jméno stroje (ne z gitu).
            var dataRoot = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (string.IsNullOrWhiteSpace(dataRoot))
                dataRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return dataRoot + "|" + Environment.MachineName;
        }
        catch (Exception)
        {
            return Environment.MachineName + "|" + Environment.UserName;
        }
    }
}
