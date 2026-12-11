using System.Security.Cryptography;
using System.Text;

namespace MiniCopilotHub.Services;

/// <summary>
/// AES-256-GCM encryption-at-rest for API keys and service tokens stored in the Vault.
/// Master key is read from COPILOT_VAULT_MASTER_KEY (SHA-256 derived to 32 bytes).
/// Raw secrets are NEVER returned in API GET responses.
/// </summary>
public sealed class VaultCryptoService
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string Prefix = "v1:";
    private readonly byte[] _key;

    public VaultCryptoService(IConfiguration config)
    {
        var master = Environment.GetEnvironmentVariable("COPILOT_VAULT_MASTER_KEY")
            ?? config["CopilotVault:MasterKey"]
            ?? "VinaCore-MiniCopilotHub-Dev-Master-Key-2026";
        _key = SHA256.HashData(Encoding.UTF8.GetBytes(master));
    }

    public string Encrypt(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
        {
            return string.Empty;
        }

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        var combined = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, combined, NonceSize + TagSize, cipher.Length);

        return Prefix + Convert.ToBase64String(combined);
    }

    public string Decrypt(string encryptedPayload)
    {
        if (string.IsNullOrWhiteSpace(encryptedPayload))
        {
            return string.Empty;
        }

        var raw = encryptedPayload.StartsWith(Prefix, StringComparison.Ordinal)
            ? encryptedPayload[Prefix.Length..]
            : encryptedPayload;

        var combined = Convert.FromBase64String(raw);
        if (combined.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Invalid AES-256-GCM vault payload.");
        }

        var nonce = new byte[NonceSize];
        var tag = new byte[TagSize];
        var cipherLen = combined.Length - NonceSize - TagSize;
        var cipher = new byte[cipherLen];
        var plain = new byte[cipherLen];

        Buffer.BlockCopy(combined, 0, nonce, 0, NonceSize);
        Buffer.BlockCopy(combined, NonceSize, tag, 0, TagSize);
        Buffer.BlockCopy(combined, NonceSize + TagSize, cipher, 0, cipherLen);

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);

        return Encoding.UTF8.GetString(plain);
    }

    public static string MaskSecret(string? rawSecret)
    {
        if (string.IsNullOrWhiteSpace(rawSecret))
        {
            return "Chưa cấu hình khóa thật";
        }

        var trimmed = rawSecret.Trim();
        if (trimmed.StartsWith("ENV_BOUND:", StringComparison.OrdinalIgnoreCase))
        {
            return "Chưa cấu hình khóa thật";
        }

        if (trimmed.Length <= 8)
        {
            return new string('*', Math.Max(4, trimmed.Length - 2)) + trimmed[^Math.Min(2, trimmed.Length)..];
        }

        var head = trimmed[..4];
        var tail = trimmed[^4..];
        return $"{head}****{tail}";
    }
}
