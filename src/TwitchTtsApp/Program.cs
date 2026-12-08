using System.Text.RegularExpressions;

namespace TwitchTtsApp;

internal sealed class Program
{
    private static readonly Dictionary<string, DateTime> cooldowns = new(StringComparer.OrdinalIgnoreCase);

    private static async Task Main()
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        var config = AppConfig.Load();
        var secret = SecretProtector.Load();
        var engine = new TtsEngine(config, secret);
        var oauth = new TwitchOAuthService(config, secret);
        var queue = new TtsQueue(config, engine);

        async Task HandleMessage(string user, string message) =>
            await HandleChatMessageAsync(config, queue, user, message, cancellation.Token);

        var twitch = new TwitchChatSource(config, secret, oauth, HandleMessage);
        var server = new LocalServer(config, queue, HandleMessage);
        await server.StartAsync(cancellation.Token);
        await twitch.ReconnectAsync(cancellation.Token);

        Console.WriteLine($"Now Playing TTS iniciado en http://127.0.0.1:{config.Port}");
        try
        {
            await Task.Delay(Timeout.Infinite, cancellation.Token);
        }
        catch (OperationCanceledException) { }

        twitch.Stop();
        await server.StopAsync();
    }

    private static async Task HandleChatMessageAsync(
        AppConfig config, TtsQueue queue, string user, string message,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message) ||
            config.IgnoredBots.Any(bot => bot.Equals(user, StringComparison.OrdinalIgnoreCase)))
            return;
        if (string.IsNullOrWhiteSpace(config.Command))
            return;
        if (!message.StartsWith(config.Command, StringComparison.OrdinalIgnoreCase))
            return;
        if (message.Length > config.Command.Length &&
            !char.IsWhiteSpace(message[config.Command.Length]))
            return;
        if (config.BlockedUsers.Any(blocked =>
            blocked.Equals(user, StringComparison.OrdinalIgnoreCase)))
            return;

        var text = message[config.Command.Length..].Trim();
        text = Regex.Replace(text, @"https?://\S+", "", RegexOptions.IgnoreCase).Trim();
        if (text.Length > config.MaxCharacters)
            text = text[..config.MaxCharacters];
        if (text.Length == 0)
            return;
        if (config.BlockedWords.Any(word =>
            !string.IsNullOrWhiteSpace(word) &&
            text.Contains(word, StringComparison.OrdinalIgnoreCase)))
            return;
        if (cooldowns.TryGetValue(user, out var last) &&
            DateTime.UtcNow - last < TimeSpan.FromSeconds(config.CooldownSeconds))
            return;

        cooldowns[user] = DateTime.UtcNow;
        try
        {
            await queue.AddAsync(user, text, cancellationToken);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"No se pudo sintetizar el mensaje: {ex.Message}");
        }
    }
}
