using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Studiu_Individual_2;

internal static class ConnectionSettings
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StudiuIndividual2", "neon.dpapi");

    public static string? Read()
    {
        var configured = Environment.GetEnvironmentVariable("STUDIU2_NEON");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        if (!File.Exists(FilePath))
            return null;

        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public static NpgsqlConnectionStringBuilder Parse(string value)
    {
        return new NpgsqlConnectionStringBuilder(value)
        {
            SslMode = SslMode.VerifyFull,
            ChannelBinding = ChannelBinding.Require,
            IncludeErrorDetail = false,
            LogParameters = false
        };
    }
}
