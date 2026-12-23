using System.Security.Cryptography;
using System.Text;
using AIMediaNetwork.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace AIMediaNetwork.Infrastructure.Security;

/// <summary>Cifra tokens com AES-GCM. A chave vem do ambiente e nunca é gravada na base de dados.</summary>
public class AesSecretProtector : ISecretProtector
{
    private readonly byte[]? key;

    public AesSecretProtector(IConfiguration configuration)
    {
        var value = configuration["Security:EncryptionKey"];
        if (string.IsNullOrEmpty(value)) return;
        key = Convert.FromBase64String(value);
        if (key.Length != 32) throw new InvalidOperationException("Security:EncryptionKey tem de ter 32 bytes em Base64.");
    }

    public string Protect(string value)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(value);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(Key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Unprotect(string value)
    {
        var data = Convert.FromBase64String(value);
        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(Key, 16);
        aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
        return Encoding.UTF8.GetString(plain);
    }

    private byte[] Key => key ?? throw new InvalidOperationException("Falta a configuração Security:EncryptionKey.");
}

public static class Passwords
{
    private const int Iterations = 210_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, 32);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var iterations)) return false;
        var expected = Convert.FromBase64String(parts[2]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(parts[1]), iterations, HashAlgorithmName.SHA512, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
