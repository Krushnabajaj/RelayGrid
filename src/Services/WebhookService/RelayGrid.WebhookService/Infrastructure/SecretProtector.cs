using System.Security.Cryptography;
using System.Text;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// Encrypts endpoint signing secrets at rest with AES-256-GCM. Unlike API keys these secrets must be readable to
/// sign webhooks, so they are encrypted rather than hashed (ADR-0006). The endpoint id is bound in as associated
/// data, so a ciphertext copied onto another endpoint row does not decrypt.
/// </summary>
public sealed class SecretProtector
{
    public const string ConfigKey = "Secrets:EncryptionKey";
    public const string EnvironmentKey = "RG_SECRETS_KEY";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public SecretProtector(string keyMaterial)
    {
        if (string.IsNullOrWhiteSpace(keyMaterial) || keyMaterial.Length < 32)
        {
            throw new InvalidOperationException(
                $"{ConfigKey} (or {EnvironmentKey}) must be at least 32 characters. Run `bash scripts/setup/init-env.sh --add-missing` to add one to .env.");
        }

        _key = SHA256.HashData(Encoding.UTF8.GetBytes(keyMaterial));
    }

    public static SecretProtector FromConfiguration(IConfiguration configuration) =>
        new(configuration[ConfigKey] ?? configuration[EnvironmentKey] ?? string.Empty);

    public byte[] Protect(string secret, Guid boundTo)
    {
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var output = new byte[NonceSize + plaintext.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintext, output.AsSpan(NonceSize, plaintext.Length), output.AsSpan(NonceSize + plaintext.Length), boundTo.ToByteArray());
        return output;
    }

    public string Unprotect(byte[] protectedSecret, Guid boundTo)
    {
        ArgumentNullException.ThrowIfNull(protectedSecret);
        var cipherLength = protectedSecret.Length - NonceSize - TagSize;
        var plaintext = new byte[cipherLength];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(
            protectedSecret.AsSpan(0, NonceSize),
            protectedSecret.AsSpan(NonceSize, cipherLength),
            protectedSecret.AsSpan(NonceSize + cipherLength),
            plaintext,
            boundTo.ToByteArray());
        return Encoding.UTF8.GetString(plaintext);
    }
}
