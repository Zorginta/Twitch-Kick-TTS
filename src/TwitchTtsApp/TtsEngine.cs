using Amazon;
using Amazon.Polly;
using Amazon.Polly.Model;
using System.Security.Cryptography;
using System.Globalization;
using System.Text;

namespace TwitchTtsApp;

public sealed class TtsEngine
{
    private readonly AppConfig config;
    private readonly AppConfig.AwsSecret secret;
    private readonly TtsUsageTracker usageTracker;
    private readonly WindowsSpeechEngine windowsSpeech;
    private readonly CloudTtsService cloudSpeech;

    public TtsEngine(
        AppConfig config,
        AppConfig.AwsSecret secret,
        TtsUsageTracker? usageTracker = null)
    {
        this.config = config;
        this.secret = secret;
        this.usageTracker = usageTracker ?? new TtsUsageTracker();
        windowsSpeech = new WindowsSpeechEngine(config, this.usageTracker);
        cloudSpeech = new CloudTtsService(config, secret, this.usageTracker);
    }

    public event Action<TtsProvider, TtsProvider>? FallbackUsed;

    public async Task<string?> SynthesizeAsync(string text, CancellationToken cancellationToken)
    {
        var primaryProvider = config.Provider;
        try
        {
            return await SynthesizeWithProviderAsync(primaryProvider, text, cancellationToken);
        }
        catch (TtsQuotaExceededException primaryException) when (config.TtsFallbackEnabled)
        {
            var fallbackProviders = (config.TtsFallbackProviders ?? [])
                .Where(provider =>
                    provider != primaryProvider &&
                    CanUseFallbackProvider(provider))
                .Distinct()
                .ToArray();
            var lastQuotaException = primaryException;

            foreach (var fallbackProvider in fallbackProviders)
            {
                try
                {
                    var path = await SynthesizeWithProviderAsync(
                        fallbackProvider, text, cancellationToken);
                    FallbackUsed?.Invoke(primaryProvider, fallbackProvider);
                    return path;
                }
                catch (TtsQuotaExceededException fallbackException)
                {
                    lastQuotaException = fallbackException;
                }
            }

            if (fallbackProviders.Length == 0)
                throw;

            throw new TtsQuotaExceededException(
                GetProviderName(primaryProvider),
                $"También se agotó la cuota de los proveedores de respaldo probados. " +
                $"Último error: {lastQuotaException.Message}");
        }
    }

    private async Task<string?> SynthesizeWithProviderAsync(
        TtsProvider provider,
        string text,
        CancellationToken cancellationToken)
    {
        if (provider == TtsProvider.Windows)
            return await windowsSpeech.SynthesizeAsync(text, cancellationToken);
        if (provider is TtsProvider.FishAudio or TtsProvider.ElevenLabs or TtsProvider.TtsMonster)
            return await cloudSpeech.SynthesizeAsync(provider, text, cancellationToken);
        if (provider == TtsProvider.AmazonPolly)
            return await SynthesizeAmazonPollyAsync(text, cancellationToken);

        throw new ArgumentOutOfRangeException(nameof(provider));
    }

    private async Task<string> SynthesizeAmazonPollyAsync(
        string text,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(secret.AccessKeyId) ||
            string.IsNullOrWhiteSpace(secret.SecretAccessKey))
            throw new InvalidOperationException("Faltan las claves de AWS.");

        var voiceId = NormalizeVoiceId(config.VoiceId);
        var key = $"{config.Engine}:{voiceId}:{text}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        var path = Path.Combine(AppConfig.CacheDirectory, $"{hash}.mp3");
        if (File.Exists(path))
            return path;

        var credentials = new Amazon.Runtime.BasicAWSCredentials(
            secret.AccessKeyId, secret.SecretAccessKey);
        using var polly = new AmazonPollyClient(
            credentials, RegionEndpoint.GetBySystemName(config.AwsRegion));

        SynthesizeSpeechResponse response;
        try
        {
            response = await polly.SynthesizeSpeechAsync(new SynthesizeSpeechRequest
            {
                Text = text,
                VoiceId = voiceId,
                Engine = new Engine(config.Engine.ToLowerInvariant()),
                OutputFormat = OutputFormat.Mp3
            }, cancellationToken);
        }
        catch (Amazon.Runtime.AmazonServiceException ex) when (
            string.Equals(
                ex.ErrorCode, "ServiceQuotaExceededException", StringComparison.OrdinalIgnoreCase))
        {
            throw new TtsQuotaExceededException("Amazon Polly", ex.Message);
        }

        usageTracker.Record("Amazon Polly", text);

        await using var destination = File.Create(path);
        await response.AudioStream.CopyToAsync(destination, cancellationToken);
        await destination.FlushAsync(cancellationToken);
        return path;
    }

    private bool CanUseFallbackProvider(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.AmazonPolly =>
                !string.IsNullOrWhiteSpace(secret.AccessKeyId) &&
                !string.IsNullOrWhiteSpace(secret.SecretAccessKey) &&
                !string.IsNullOrWhiteSpace(config.VoiceId) &&
                !string.IsNullOrWhiteSpace(config.AwsRegion) &&
                !string.IsNullOrWhiteSpace(config.Engine),
            TtsProvider.Windows =>
                !string.IsNullOrWhiteSpace(config.WindowsVoiceName) &&
                windowsSpeech.GetSpanishVoiceNames().Contains(
                    config.WindowsVoiceName, StringComparer.OrdinalIgnoreCase),
            TtsProvider.FishAudio =>
                !string.IsNullOrWhiteSpace(secret.FishAudioApiKey) &&
                !string.IsNullOrWhiteSpace(config.FishAudioVoiceId),
            TtsProvider.ElevenLabs =>
                !string.IsNullOrWhiteSpace(secret.ElevenLabsApiKey) &&
                !string.IsNullOrWhiteSpace(config.ElevenLabsVoiceId),
            TtsProvider.TtsMonster =>
                !string.IsNullOrWhiteSpace(secret.TtsMonsterApiKey) &&
                !string.IsNullOrWhiteSpace(config.TtsMonsterVoiceId),
            _ => false
        };

    private static string GetProviderName(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => "Fish Audio",
            TtsProvider.ElevenLabs => "ElevenLabs",
            TtsProvider.TtsMonster => "TTS.Monster",
            TtsProvider.AmazonPolly => "Amazon Polly",
            TtsProvider.Windows => "Windows",
            _ => provider.ToString()
        };

    public IReadOnlyList<string> GetSpanishWindowsVoices() =>
        windowsSpeech.GetSpanishVoiceNames();

    public Task<IReadOnlyList<CloudTtsVoiceOption>> GetCloudVoicesAsync(
        TtsProvider provider,
        CancellationToken cancellationToken) =>
        cloudSpeech.GetVoicesAsync(provider, cancellationToken);

    public Task<IReadOnlyList<CloudTtsModelOption>> GetCloudModelsAsync(
        TtsProvider provider,
        CancellationToken cancellationToken) =>
        cloudSpeech.GetModelsAsync(provider, cancellationToken);

    public Task<TtsAccountBalance> GetCloudAccountBalanceAsync(
        TtsProvider provider,
        CancellationToken cancellationToken) =>
        cloudSpeech.GetAccountBalanceAsync(provider, cancellationToken);

    public async Task<IReadOnlyList<PollyVoiceOption>> GetSpanishVoicesAsync(
        CancellationToken cancellationToken)
    {
        var credentials = new Amazon.Runtime.BasicAWSCredentials(
            secret.AccessKeyId, secret.SecretAccessKey);
        using var polly = new AmazonPollyClient(
            credentials, RegionEndpoint.GetBySystemName(config.AwsRegion));
        var response = await polly.DescribeVoicesAsync(
            new DescribeVoicesRequest(),
            cancellationToken);
        return response.Voices
            .Where(v => v.LanguageCode.Value.StartsWith("es-", StringComparison.OrdinalIgnoreCase))
            .Select(v => new PollyVoiceOption(
                v.Id.ToString(),
                v.Name,
                v.LanguageName,
                v.LanguageCode.Value,
                v.SupportedEngines.ToArray()))
            .OrderBy(v => v.LanguageCode)
            .ThenBy(v => v.Name)
            .ToList();
    }

    private static string NormalizeVoiceId(string voiceId)
    {
        var normalized = voiceId.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        }
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    public sealed record PollyVoiceOption(
        string Id,
        string Name,
        string LanguageName,
        string LanguageCode,
        string[] SupportedEngines)
    {
        public string DisplayName =>
            $"{Name} — {LanguageName} ({LanguageCode}) — {string.Join(", ", SupportedEngines)}";
    }
}
