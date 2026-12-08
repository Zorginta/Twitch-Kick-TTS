using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TwitchTtsApp;

public static class SecretProtector
{
    public static void Save(AppConfig.AwsSecret secret)
    {
        Directory.CreateDirectory(AppConfig.ConfigDirectory);
        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(secret));
        var protectedBytes = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AppConfig.SecretPath, protectedBytes);
    }

    public static AppConfig.AwsSecret Load()
    {
        if (!File.Exists(AppConfig.SecretPath))
            return new AppConfig.AwsSecret();
        var protectedBytes = File.ReadAllBytes(AppConfig.SecretPath);
        var plain = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
        var secret = JsonSerializer.Deserialize<AppConfig.AwsSecret>(Encoding.UTF8.GetString(plain))
            ?? new AppConfig.AwsSecret();
        var legacyKickKeys = new[]
        {
            "KickClientSecret", "KickAccessToken", "KickRefreshToken",
            "KickChatSubscriptionId", "KickTokenClientId", "KickScopes",
            "KickTokenExpiresAtUnixSeconds"
        };
        if (secret.LegacyProperties is { } legacyProperties &&
            legacyKickKeys.Any(legacyProperties.ContainsKey))
        {
            foreach (var key in legacyKickKeys)
                legacyProperties.Remove(key);
            if (legacyProperties.Count == 0)
                secret.LegacyProperties = null;
            Save(secret);
        }
        return secret;
    }
}
