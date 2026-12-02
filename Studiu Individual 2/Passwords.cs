using System.Security.Cryptography;

namespace Studiu_Individual_2;

internal static class Passwords
{
    private const int Iterations = 600_000;

    public static string Hash(string password)
    {
        Validate(password);
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool Matches(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length == 4 && parts[0] == "pbkdf2-sha256")
            parts = parts[1..];
        else
            parts = stored.Split(':');

        if (parts.Length != 3 || !int.TryParse(parts[0], out int iterations) ||
            iterations is < 10_000 or > 2_000_000)
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            if (salt.Length is < 8 or > 64 || expected.Length is < 16 or > 64)
                return false;

            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(key, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void Validate(string password)
    {
        if (password.Length < 8 || password.Length > 128)
            throw new OperationException("Parola trebuie sa aiba intre 8 si 128 de caractere.");
    }
}

internal sealed class OperationException(string message) : Exception(message);
