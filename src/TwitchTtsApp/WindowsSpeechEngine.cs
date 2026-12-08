using System.Speech.Synthesis;
using System.Security.Cryptography;
using System.Text;

namespace TwitchTtsApp;

public sealed class WindowsSpeechEngine
{
    private readonly AppConfig config;
    private readonly TtsUsageTracker usageTracker;

    public WindowsSpeechEngine(AppConfig config, TtsUsageTracker usageTracker)
    {
        this.config = config;
        this.usageTracker = usageTracker;
    }

    public IReadOnlyList<string> GetSpanishVoiceNames()
    {
        using var synthesizer = new SpeechSynthesizer();
        return synthesizer.GetInstalledVoices()
            .Where(voice => voice.Enabled)
            .Select(voice => voice.VoiceInfo)
            .Where(info =>
                info is not null &&
                info.Culture?.Name.StartsWith("es-", StringComparison.OrdinalIgnoreCase) == true &&
                !string.IsNullOrWhiteSpace(info.Name))
            .Select(info => info!.Name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<string> SynthesizeAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.WindowsVoiceName))
            throw new InvalidOperationException("Elegí una voz española instalada en Windows.");

        var key = $"windows:{config.WindowsVoiceName}:{text}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        var path = Path.Combine(AppConfig.CacheDirectory, $"{hash}.wav");
        if (File.Exists(path))
            return path;

        var temporaryPath = path + ".tmp";
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var synthesizer = new SpeechSynthesizer();
            synthesizer.SelectVoice(config.WindowsVoiceName);
            synthesizer.SetOutputToWaveFile(temporaryPath);
            using var cancellationRegistration =
                cancellationToken.Register(synthesizer.SpeakAsyncCancelAll);
            synthesizer.Speak(text);
            cancellationToken.ThrowIfCancellationRequested();
            synthesizer.SetOutputToNull();
        }, cancellationToken);

        File.Move(temporaryPath, path, overwrite: true);
        usageTracker.Record("Windows local", text);
        return path;
    }
}
