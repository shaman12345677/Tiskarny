using System.Security.Cryptography;
using System.Text;

namespace Tiskarny.Security;

/// <summary>
/// AES-256-GCM schránka pro citlivé hodnoty (APNs, SMTP heslo).
/// Master klíč je v binárce záměrně rozložený — chrání před náhodným únikem
/// plaintextu z gitu/ZIP/DB, ne před cíleným reverse engineeringem.
/// </summary>
public static class SecretBox
{
    public const string Prefix = "tiskarny.s1.";

    // Rozložený materiál — XOR do 32 B AES klíče.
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

    private static readonly byte[] Aad = Encoding.UTF8.GetBytes("tiskarny-apns-appstore-v1");

    public static bool IsSealed(string? value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Seal(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(DeriveKey(), tag.Length);
        aes.Encrypt(nonce, plain, cipher, tag, Aad);

        var packed = new byte[nonce.Length + cipher.Length + tag.Length];
        Buffer.BlockCopy(nonce, 0, packed, 0, nonce.Length);
        Buffer.BlockCopy(cipher, 0, packed, nonce.Length, cipher.Length);
        Buffer.BlockCopy(tag, 0, packed, nonce.Length + cipher.Length, tag.Length);
        CryptographicOperations.ZeroMemory(plain);
        return Prefix + Convert.ToBase64String(packed);
    }

    public static string Unseal(string sealedValue)
    {
        if (!IsSealed(sealedValue))
            throw new CryptographicException("Hodnota není zašifrovaná schránka.");

        var packed = Convert.FromBase64String(sealedValue[Prefix.Length..]);
        if (packed.Length < 12 + 16 + 1)
            throw new CryptographicException("Poškozená schránka.");

        var nonce = packed.AsSpan(0, 12);
        var tag = packed.AsSpan(packed.Length - 16, 16);
        var cipher = packed.AsSpan(12, packed.Length - 12 - 16);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(DeriveKey(), 16);
        aes.Decrypt(nonce, cipher, tag, plain, Aad);
        var text = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return text;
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

    private static byte[] DeriveKey()
    {
        var key = new byte[32];
        for (var i = 0; i < 16; i++)
        {
            key[i] = (byte)(PartA[i] ^ PartB[i] ^ 0x5A);
            key[16 + i] = (byte)(PartB[i] ^ PartC[i] ^ 0xA5);
        }

        // Domíchání konstanty produktu (AAD není součást klíče AES, ale material derivation).
        var mix = SHA256.HashData(Encoding.UTF8.GetBytes("cz.samek.tiskarny|apns|2026"));
        for (var i = 0; i < 32; i++)
            key[i] ^= mix[i];
        return key;
    }
}
