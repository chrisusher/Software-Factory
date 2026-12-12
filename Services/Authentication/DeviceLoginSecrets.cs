using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Services.Authentication;

public static class DeviceLoginSecrets
{
    public static string CreateUserCode() => RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);

    public static string CreateSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static string HashSecret(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static string DeriveToken(string secret)
    {
        var key = Convert.FromHexString(secret);

        return Convert.ToHexString(HMACSHA256.HashData(key, "AI-Factory device login token v1"u8));
    }

    public static bool Matches(string value, string expectedHash)
    {
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(value));

        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(expectedHash));
    }
}
