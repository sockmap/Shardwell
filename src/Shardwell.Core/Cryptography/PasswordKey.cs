using System.Security.Cryptography;
using System.Text;

namespace Shardwell.Core.Cryptography;

internal static class PasswordKey
{
    public const string Algorithm = "PBKDF2-HMAC-SHA512";
    public const int DefaultIterations = 600_000;
    public const int MinimumIterations = 210_000;
    public const int MaximumIterations = 20_000_000;
    public const int SaltSize = 32;
    public const int MinimumPasswordLength = 8;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static byte[] Wrap(string password, ReadOnlySpan<byte> salt, int iterations, ReadOnlySpan<byte> dataKey, ReadOnlySpan<byte> associatedData)
    {
        var passwordKey = Derive(password, salt, iterations);
        try
        {
            using var aes = new AesGcm(passwordKey, TagSize);
            var wrapped = new byte[dataKey.Length + TagSize];
            aes.Encrypt(new byte[NonceSize], dataKey, wrapped.AsSpan(0, dataKey.Length), wrapped.AsSpan(dataKey.Length), associatedData);
            return wrapped;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordKey);
        }
    }

    public static byte[] Unwrap(string password, ReadOnlySpan<byte> salt, int iterations, ReadOnlySpan<byte> wrapped, ReadOnlySpan<byte> associatedData)
    {
        var passwordKey = Derive(password, salt, iterations);
        try
        {
            using var aes = new AesGcm(passwordKey, TagSize);
            var dataKey = new byte[wrapped.Length - TagSize];
            aes.Decrypt(new byte[NonceSize], wrapped[..dataKey.Length], wrapped[dataKey.Length..], dataKey, associatedData);
            return dataKey;
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new WrongPasswordException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordKey);
        }
    }

    public static void RequireAcceptable(string password)
    {
        if (password.Length < MinimumPasswordLength)
        {
            throw new ShardwellException($"Choose a password with at least {MinimumPasswordLength} characters.");
        }
    }

    private static byte[] Derive(string password, ReadOnlySpan<byte> salt, int iterations)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA512, DataKeys.KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }
}
