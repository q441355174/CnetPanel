using System.Security.Cryptography;

namespace CnetPanel.Supervisor.Daemon.Domain;

public interface ISecretProtector
{
    byte[] Protect(string plaintext);

    string Unprotect(byte[] ciphertext);
}

public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const int KeyLength = 32;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private readonly byte[] key;

    public AesGcmSecretProtector(SecretKeyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        key = LoadOrCreateKey(options.KeyPath);
    }

    public byte[] Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var plaintextBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagLength];

        using (var aes = new AesGcm(key, TagLength))
        {
            aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);
        }

        return [.. nonce, .. tag, .. ciphertext];
    }

    public string Unprotect(byte[] ciphertext)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        if (ciphertext.Length < NonceLength + TagLength)
        {
            throw new CryptographicException("The protected secret is malformed.");
        }

        var nonce = ciphertext.AsSpan(0, NonceLength);
        var tag = ciphertext.AsSpan(NonceLength, TagLength);
        var encrypted = ciphertext.AsSpan(NonceLength + TagLength);
        var plaintext = new byte[encrypted.Length];

        using (var aes = new AesGcm(key, TagLength))
        {
            aes.Decrypt(nonce, encrypted, tag, plaintext);
        }

        return System.Text.Encoding.UTF8.GetString(plaintext);
    }

    private static byte[] LoadOrCreateKey(string keyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keyPath))!);

        if (File.Exists(keyPath))
        {
            var existingKey = File.ReadAllBytes(keyPath);
            if (existingKey.Length != KeyLength)
            {
                throw new CryptographicException("The master key has an invalid length.");
            }

            return existingKey;
        }

        var newKey = RandomNumberGenerator.GetBytes(KeyLength);
        using (var stream = new FileStream(keyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(newKey);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return newKey;
    }
}

public sealed record SecretKeyOptions(string KeyPath)
{
    public static SecretKeyOptions ForCurrentPlatform() => new(
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetPanel", "config", "master.key")
            : "/etc/netpanel/secrets/master.key");
}
