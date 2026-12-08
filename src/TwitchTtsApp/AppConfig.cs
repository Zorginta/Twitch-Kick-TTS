using System.Text.Json;
using System.Text.Json.Serialization;

namespace TwitchTtsApp;

public enum TtsProvider
{
    AmazonPolly = 0,
    Windows = 1,
    FishAudio = 2,
    ElevenLabs = 3,
    TtsMonster = 4
}

public sealed class AppConfig
{
    public const string DefaultTwitchClientId = "w66gccyvurgqlfpjsd2hjmdrivcawj";

    public enum RewardCooldownMode
    {
        None,
        PerUser,
        Global
    }

    public string TwitchChannel { get; set; } = "";
    public string TwitchClientId { get; set; } = DefaultTwitchClientId;
    public bool TwitchChannelPointsEnabled { get; set; }
    public string TwitchTtsRewardId { get; set; } = "";
    public string TwitchTtsRewardTitle { get; set; } = "TTS";
    public int TwitchTtsRewardCost { get; set; } = 100;
    public RewardCooldownMode TwitchTtsRewardCooldownMode { get; set; }
    public int TwitchTtsRewardCooldownSeconds { get; set; } = 60;
    public string Command { get; set; } = "!tts";
    public int CooldownSeconds { get; set; } = 20;
    public int MaxCharacters { get; set; } = 200;
    public int CharacterLimitPerMonth { get; set; } = 100000;
    public TtsProvider Provider { get; set; } = TtsProvider.AmazonPolly;
    public string AwsRegion { get; set; } = "us-east-1";
    public string VoiceId { get; set; } = "Mia";
    public string Engine { get; set; } = "standard";
    public string WindowsVoiceName { get; set; } = "";
    public string FishAudioVoiceId { get; set; } = "";
    public string FishAudioModel { get; set; } = "s3-pro-free";
    public decimal FishAudioSpeed { get; set; } = 1m;
    public string ElevenLabsVoiceId { get; set; } = "";
    public string ElevenLabsModelId { get; set; } = "eleven_multilingual_v2";
    public decimal ElevenLabsStability { get; set; } = 0.5m;
    public decimal ElevenLabsSimilarity { get; set; } = 0.75m;
    public decimal ElevenLabsStyle { get; set; }
    public decimal ElevenLabsSpeed { get; set; } = 1m;
    public bool ElevenLabsSpeakerBoost { get; set; } = true;
    public string TtsMonsterVoiceId { get; set; } = "";
    public bool TtsFallbackEnabled { get; set; }
    public List<TtsProvider> TtsFallbackProviders { get; set; } = [];
    public int VolumePercent { get; set; } = 80;
    public int AudioOutputDeviceNumber { get; set; } = -1;
    public string AudioOutputDeviceName { get; set; } = "";
    public int WindowWidth { get; set; } = 980;
    public int WindowHeight { get; set; } = 720;
    public bool UseDarkTheme { get; set; }
    public Dictionary<string, long> ProviderMonthlyCharacterLimits { get; set; } = new();
    public bool LocalPlayback { get; set; } = true;
    public bool ObsSource { get; set; } = true;
    public int Port { get; set; } = 5781;
    public List<string> BlockedWords { get; set; } = [];
    public List<string> BlockedUsers { get; set; } = [];
    public List<string> IgnoredBots { get; set; } = ["nightbot", "streamelements"];

    public sealed class AwsSecret
    {
        public string AccessKeyId { get; set; } = "";
        public string SecretAccessKey { get; set; } = "";
        public string TwitchAccessToken { get; set; } = "";
        public string TwitchRefreshToken { get; set; } = "";
        public string TwitchUsername { get; set; } = "";
        public string KickRelayToken { get; set; } = "";
        public string KickRelayChannelId { get; set; } = "";
        public string KickRelayUsername { get; set; } = "";
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? LegacyProperties { get; set; }
        public string FishAudioApiKey { get; set; } = "";
        public string ElevenLabsApiKey { get; set; } = "";
        public string TtsMonsterApiKey { get; set; } = "";
    }

    public static string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TTS");
    public static string ConfigPath => Path.Combine(ConfigDirectory, "config.json");
    public static string SecretPath => Path.Combine(ConfigDirectory, "aws.protected");
    public static string CacheDirectory => Path.Combine(ConfigDirectory, "cache");
    public static string UsagePath => Path.Combine(ConfigDirectory, "usage.json");

    public static AppConfig Load()
    {
        MigrateLegacyData();
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(CacheDirectory);
        if (!File.Exists(ConfigPath))
            return new AppConfig();
        var config = JsonSerializer.Deserialize<AppConfig>(
            File.ReadAllText(ConfigPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new AppConfig();
        if (string.IsNullOrWhiteSpace(config.TwitchClientId))
            config.TwitchClientId = DefaultTwitchClientId;
        // Fish Audio reemplazó s2.1-pro-free por s3-pro-free.
        if (string.Equals(config.FishAudioModel, "s2.1-pro-free", StringComparison.OrdinalIgnoreCase))
            config.FishAudioModel = "s3-pro-free";
        return config;
    }

    public void Save()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this,
            new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void MigrateLegacyData()
    {
        var applicationData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var legacyDirectory = Path.Combine(applicationData, "NowPlayingTTS");
        if (!Directory.Exists(legacyDirectory))
            return;

        Directory.CreateDirectory(ConfigDirectory);

        foreach (var fileName in new[] { "config.json", "aws.protected" })
        {
            var oldPath = Path.Combine(legacyDirectory, fileName);
            var newPath = Path.Combine(ConfigDirectory, fileName);
            if (File.Exists(oldPath) && !File.Exists(newPath))
                File.Copy(oldPath, newPath);
        }
    }
}
