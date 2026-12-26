using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Generators;
using SchoolAttendance.Application.Ports;

namespace SchoolAttendance.Infrastructure.Security;

public sealed partial class ScryptPasswordHasher : IPasswordHasher
{
    // Parámetros por defecto de Node.js crypto.scrypt (N=16384, r=8, p=1, dkLen=64).
    private const int Cost = 16384;
    private const int BlockSize = 8;
    private const int Parallelization = 1;
    private const int KeyLength = 64;

    public string Hash(string password)
    {
        var saltBytes = RandomNumberGenerator.GetBytes(16);
        var saltHex = Convert.ToHexString(saltBytes).ToLowerInvariant();
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var saltStringBytes = Encoding.UTF8.GetBytes(saltHex);
        try
        {
            var derived = SCrypt.Generate(passwordBytes, saltStringBytes, Cost, BlockSize, Parallelization, KeyLength);
            try
            {
                return $"scrypt${saltHex}${Convert.ToHexString(derived).ToLowerInvariant()}";
            }
            finally
            {
                CryptographicOperations.ZeroMemory(derived);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    public bool Verify(string password, string encodedHash)
    {
        var parts = encodedHash.Split('$');
        if (parts.Length != 3 || parts[0] != "scrypt" || string.IsNullOrEmpty(parts[1]) || !Hex128Regex().IsMatch(parts[2]))
        {
            return false;
        }

        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var saltStringBytes = Encoding.UTF8.GetBytes(parts[1]);
        var expected = Convert.FromHexString(parts[2]);
        try
        {
            var actual = SCrypt.Generate(passwordBytes, saltStringBytes, Cost, BlockSize, Parallelization, KeyLength);
            try
            {
                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(actual);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(expected);
        }
    }

    [GeneratedRegex(@"^[a-f0-9]{128}$")]
    private static partial Regex Hex128Regex();
}

public sealed partial class AesGcmCryptoService(string encryptionKeyHex, string signingKeyHex) : ICryptoService
{
    private readonly byte[] _encryptionKey = Convert.FromHexString(encryptionKeyHex);
    private readonly byte[] _signingKey = Convert.FromHexString(signingKeyHex);

    public string Encrypt(string plainText)
    {
        var iv = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var cipherBytes = new byte[plainBytes.Length];
        try
        {
            using var aes = new AesGcm(_encryptionKey, 16);
            aes.Encrypt(iv, plainBytes, cipherBytes, tag);
            return $"{Convert.ToBase64String(iv)}.{Convert.ToBase64String(tag)}.{Convert.ToBase64String(cipherBytes)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public string Decrypt(string cipherText)
    {
        var parts = cipherText.Split('.');
        if (parts.Length != 3)
        {
            throw new CryptographicException("Formato de cifrado inválido.");
        }

        var iv = Convert.FromBase64String(parts[0]);
        var tag = Convert.FromBase64String(parts[1]);
        var data = Convert.FromBase64String(parts[2]);
        var clear = new byte[data.Length];
        try
        {
            using var aes = new AesGcm(_encryptionKey, 16);
            aes.Decrypt(iv, data, tag, clear);
            return Encoding.UTF8.GetString(clear);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    public string Sha256Hex(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public string SignAssertion(string deviceId, string employeeId, string captureId, string capturedAt, string mode)
    {
        var payload = Encoding.UTF8.GetBytes(string.Join('\n', deviceId, employeeId, captureId, capturedAt, mode));
        try
        {
            return Convert.ToHexString(HMACSHA256.HashData(_signingKey, payload)).ToLowerInvariant();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    public bool VerifyAssertion(string deviceId, string employeeId, string captureId, string capturedAt, string mode, string signature, DateTime nowUtc)
    {
        if (!DateTimeOffset.TryParse(capturedAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
        {
            return false;
        }

        var ageMs = (nowUtc - parsed.UtcDateTime).TotalMilliseconds;
        if (!double.IsFinite(ageMs) || ageMs < -5000 || ageMs > 60000 || !Hex64LowerRegex().IsMatch(signature))
        {
            return false;
        }

        var expected = SignAssertion(deviceId, employeeId, captureId, capturedAt, mode);
        return ConstantTimeEquals(expected, signature);
    }

    public bool ConstantTimeEquals(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        try
        {
            return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(x);
            CryptographicOperations.ZeroMemory(y);
        }
    }

    [GeneratedRegex(@"^[a-f0-9]{64}$")]
    private static partial Regex Hex64LowerRegex();
}
