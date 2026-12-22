using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ICTC.WifiConnect;

internal sealed record VaultEntry(string Ssid, string Password, string Note, DateTime SavedAtUtc);

internal static class WifiVault
{
    private static readonly byte[] Magic = { (byte)'I', (byte)'C', (byte)'T', (byte)'V', 1 };
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 600_000;

    internal static byte[] Encrypt(IReadOnlyList<VaultEntry> entries, string masterPassword)
    {
        if (string.IsNullOrEmpty(masterPassword) || masterPassword.Length < 8)
            throw new ArgumentException("Mật khẩu chủ phải từ 8 ký tự trở lên.");

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(masterPassword),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(entries);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[TagSize];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Magic);

            byte[] output = new byte[Magic.Length + SaltSize + NonceSize + TagSize + ciphertext.Length];
            int offset = 0;
            Buffer.BlockCopy(Magic, 0, output, offset, Magic.Length); offset += Magic.Length;
            Buffer.BlockCopy(salt, 0, output, offset, SaltSize); offset += SaltSize;
            Buffer.BlockCopy(nonce, 0, output, offset, NonceSize); offset += NonceSize;
            Buffer.BlockCopy(tag, 0, output, offset, TagSize); offset += TagSize;
            Buffer.BlockCopy(ciphertext, 0, output, offset, ciphertext.Length);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    internal static List<VaultEntry> Decrypt(byte[] blob, string masterPassword)
    {
        if (string.IsNullOrEmpty(masterPassword))
            throw new ArgumentException("Hãy nhập mật khẩu chủ.");

        int headerLen = Magic.Length + SaltSize + NonceSize + TagSize;
        if (blob is null || blob.Length < headerLen)
            throw new InvalidDataException("Tệp kho Wi-Fi không hợp lệ hoặc bị hỏng.");

        for (int i = 0; i < Magic.Length; i++)
            if (blob[i] != Magic[i])
                throw new InvalidDataException("Định dạng tệp .ictcvault không hợp lệ.");

        int offset = Magic.Length;
        byte[] salt = blob[offset..(offset + SaltSize)]; offset += SaltSize;
        byte[] nonce = blob[offset..(offset + NonceSize)]; offset += NonceSize;
        byte[] tag = blob[offset..(offset + TagSize)]; offset += TagSize;
        byte[] ciphertext = blob[offset..];

        byte[] key = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(masterPassword),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        byte[] plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Magic);
            return JsonSerializer.Deserialize<List<VaultEntry>>(plaintext) ?? new List<VaultEntry>();
        }
        catch (CryptographicException)
        {
            throw new UnauthorizedAccessException("Mật khẩu chủ không đúng hoặc tệp đã bị thay đổi.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
