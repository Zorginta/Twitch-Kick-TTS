using TwitchLib.Client;
using TwitchLib.Client.Models;

namespace TwitchTtsApp;

public sealed class TwitchChatSource
{
    private readonly AppConfig config;
    private readonly AppConfig.AwsSecret secret;
    private readonly TwitchOAuthService oauth;
    private readonly Func<string, string, Task> messageHandler;
    private readonly SemaphoreSlim reconnectLock = new(1, 1);
    private TwitchClient? client;

    public event Action<string>? StatusChanged;

    public TwitchChatSource(
        AppConfig config,
        AppConfig.AwsSecret secret,
        TwitchOAuthService oauth,
        Func<string, string, Task> messageHandler)
    {
        this.config = config;
        this.secret = secret;
        this.oauth = oauth;
        this.messageHandler = messageHandler;
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        await reconnectLock.WaitAsync(cancellationToken);
        try
        {
            client?.Disconnect();
            client = null;

            if (string.IsNullOrWhiteSpace(config.TwitchChannel))
            {
                StatusChanged?.Invoke("Twitch: configurá el canal");
                return;
            }

            bool hasValidToken;
            try
            {
                hasValidToken = await oauth.EnsureValidTokenAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                StatusChanged?.Invoke($"Twitch: no se pudo validar la sesión ({ex.Message})");
                return;
            }

            if (!hasValidToken)
            {
                StatusChanged?.Invoke("Twitch: conectá tu cuenta");
                return;
            }

            client = new TwitchClient();
            client.OnConnected += (_, _) =>
                StatusChanged?.Invoke($"Twitch: conectado a #{config.TwitchChannel}");
            client.OnDisconnected += (_, _) =>
                StatusChanged?.Invoke("Twitch: desconectado");
            client.OnConnectionError += (_, args) =>
                StatusChanged?.Invoke($"Twitch: error de conexión ({args.Error.Message})");
            client.OnMessageReceived += async (_, args) =>
                await messageHandler(args.ChatMessage.Username, args.ChatMessage.Message);

            client.Initialize(
                new ConnectionCredentials(
                    secret.TwitchUsername,
                    $"oauth:{secret.TwitchAccessToken}"),
                config.TwitchChannel.TrimStart('#'));
            client.Connect();
            StatusChanged?.Invoke($"Twitch: conectando a #{config.TwitchChannel}");
        }
        finally
        {
            reconnectLock.Release();
        }
    }

    public void Stop()
    {
        client?.Disconnect();
        client = null;
    }
}
