using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;

namespace TwitchTtsApp;

public sealed record TwitchRewardRedemption(
    string BroadcasterId,
    string Id,
    string RewardId,
    string User,
    string UserInput);

public sealed record TwitchTtsReward(string Id, string Title, int Cost);

public sealed record TwitchTtsRewardCooldown(bool IsGlobalEnabled, int GlobalCooldownSeconds);

public sealed class TwitchEventSubSource
{
    private const string EventSubUrl = "wss://eventsub.wss.twitch.tv/ws";
    private const string SubscriptionType = "channel.channel_points_custom_reward_redemption.add";
    private static readonly HttpClient Http = new();
    private readonly AppConfig config;
    private readonly AppConfig.AwsSecret secret;
    private readonly TwitchOAuthService oauth;
    private readonly Func<TwitchRewardRedemption, Task> redemptionHandler;
    private readonly SemaphoreSlim lifecycleLock = new(1, 1);
    private readonly object notificationLock = new();
    private readonly HashSet<string> notificationIds = new(StringComparer.Ordinal);
    private readonly Queue<string> notificationOrder = new();
    private CancellationTokenSource? runCancellation;
    private Task? runTask;

    public event Action<string>? StatusChanged;

    public TwitchEventSubSource(
        AppConfig config,
        AppConfig.AwsSecret secret,
        TwitchOAuthService oauth,
        Func<TwitchRewardRedemption, Task> redemptionHandler)
    {
        this.config = config;
        this.secret = secret;
        this.oauth = oauth;
        this.redemptionHandler = redemptionHandler;
    }

    public async Task<TwitchTtsReward> CreateTtsRewardAsync(
        string title,
        int cost,
        AppConfig.RewardCooldownMode cooldownMode,
        int cooldownSeconds,
        CancellationToken cancellationToken)
    {
        if (!config.TwitchChannelPointsEnabled)
            throw new InvalidOperationException("Activá primero la recompensa TTS en la pestaña Twitch.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 45)
            throw new ArgumentException("El título debe tener entre 1 y 45 caracteres.", nameof(title));
        if (cost is < 1 or > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(cost), "El costo debe estar entre 1 y 1.000.000.000 puntos.");
        if (!Enum.IsDefined(cooldownMode))
            throw new ArgumentOutOfRangeException(nameof(cooldownMode));
        if (cooldownMode != AppConfig.RewardCooldownMode.None &&
            cooldownSeconds is < 1 or > 3600)
            throw new ArgumentOutOfRangeException(
                nameof(cooldownSeconds), "El cooldown debe estar entre 1 y 3600 segundos.");
        if (!await oauth.EnsureValidTokenAsync(
                cancellationToken, requireRedemptionManagement: true))
            throw new InvalidOperationException("Vinculá primero tu cuenta de Twitch.");

        var broadcasterId = await GetBroadcasterIdAsync(cancellationToken);
        var existingReward = await FindManageableRewardAsync(
            broadcasterId, title.Trim(), cancellationToken);
        if (existingReward is not null)
        {
            if (!existingReward.IsUserInputRequired)
                throw new InvalidOperationException(
                    $"La recompensa \"{title.Trim()}\" ya existe, pero no pide texto al espectador.");
            await UpdateRewardCooldownAsync(
                broadcasterId, existingReward.Id, cooldownMode, cooldownSeconds, cancellationToken);
            return new TwitchTtsReward(
                existingReward.Id, existingReward.Title, existingReward.Cost);
        }

        var uri = $"https://api.twitch.tv/helix/channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}";
        using var request = CreateHelixRequest(HttpMethod.Post, uri);
        request.Content = JsonContent.Create(new
        {
            title = title.Trim(),
            cost,
            prompt = "Escribí el mensaje que querés que lea el TTS.",
            is_user_input_required = true,
            should_redemptions_skip_request_queue = false,
            is_global_cooldown_enabled = cooldownMode == AppConfig.RewardCooldownMode.Global,
            global_cooldown_seconds = cooldownMode == AppConfig.RewardCooldownMode.Global
                ? cooldownSeconds
                : 0
        });

        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.BadRequest &&
                body.Contains("unique", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Ya existe una recompensa llamada \"{title.Trim()}\". Renombrá o eliminá la anterior en Twitch y volvé a intentarlo.");
            throw CreateApiException(response.StatusCode, body);
        }

        using var document = JsonDocument.Parse(body);
        var reward = document.RootElement.GetProperty("data")[0];
        return new TwitchTtsReward(
            reward.GetProperty("id").GetString() ?? throw new JsonException("Twitch no devolvió el ID de la recompensa."),
            reward.GetProperty("title").GetString() ?? title.Trim(),
            reward.GetProperty("cost").GetInt32());
    }

    public async Task UpdateRewardCooldownAsync(
        string rewardId,
        AppConfig.RewardCooldownMode cooldownMode,
        int cooldownSeconds,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(cooldownMode))
            throw new ArgumentOutOfRangeException(nameof(cooldownMode));
        if (cooldownMode != AppConfig.RewardCooldownMode.None &&
            cooldownSeconds is < 1 or > 3600)
            throw new ArgumentOutOfRangeException(
                nameof(cooldownSeconds), "El cooldown debe estar entre 1 y 3600 segundos.");
        if (!await oauth.EnsureValidTokenAsync(
                cancellationToken, requireRedemptionManagement: true))
            throw new InvalidOperationException("Vinculá primero tu cuenta de Twitch.");

        var broadcasterId = await GetBroadcasterIdAsync(cancellationToken);
        await UpdateRewardCooldownAsync(
            broadcasterId, rewardId, cooldownMode, cooldownSeconds, cancellationToken);
    }

    public async Task<TwitchTtsRewardCooldown> GetTtsRewardCooldownAsync(
        string rewardId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rewardId))
            throw new ArgumentException("El ID de la recompensa es obligatorio.", nameof(rewardId));
        if (!await oauth.EnsureValidTokenAsync(
                cancellationToken, requireRedemptionManagement: true))
            throw new InvalidOperationException("Vinculá primero tu cuenta de Twitch.");

        var broadcasterId = await GetBroadcasterIdAsync(cancellationToken);
        var uri = "https://api.twitch.tv/helix/channel_points/custom_rewards" +
                  $"?broadcaster_id={Uri.EscapeDataString(broadcasterId)}" +
                  $"&id={Uri.EscapeDataString(rewardId)}";
        using var request = CreateHelixRequest(HttpMethod.Get, uri);
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw CreateApiException(response.StatusCode, body);

        using var document = JsonDocument.Parse(body);
        var rewards = document.RootElement.GetProperty("data");
        if (rewards.GetArrayLength() == 0)
            throw new InvalidOperationException("Twitch no encontró la recompensa TTS configurada.");

        var reward = rewards[0];
        return new TwitchTtsRewardCooldown(
            reward.GetProperty("is_global_cooldown_enabled").GetBoolean(),
            reward.GetProperty("global_cooldown_seconds").GetInt32());
    }

    public async Task SetRedemptionStatusAsync(
        TwitchRewardRedemption redemption,
        string status,
        CancellationToken cancellationToken)
    {
        if (status is not ("FULFILLED" or "CANCELED"))
            throw new ArgumentOutOfRangeException(nameof(status));
        if (!await oauth.EnsureValidTokenAsync(
                cancellationToken, requireRedemptionManagement: true))
            throw new InvalidOperationException("La sesión de Twitch no está conectada.");

        var uri = "https://api.twitch.tv/helix/channel_points/custom_rewards/redemptions" +
                  $"?broadcaster_id={Uri.EscapeDataString(redemption.BroadcasterId)}" +
                  $"&reward_id={Uri.EscapeDataString(redemption.RewardId)}" +
                  $"&id={Uri.EscapeDataString(redemption.Id)}";
        using var request = CreateHelixRequest(HttpMethod.Patch, uri);
        request.Content = JsonContent.Create(new { status });
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw CreateApiException(response.StatusCode, body);
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        await lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync();

            if (!config.TwitchChannelPointsEnabled)
            {
                StatusChanged?.Invoke("Canjes TTS: desactivados");
                return;
            }
            if (string.IsNullOrWhiteSpace(config.TwitchTtsRewardId))
            {
                StatusChanged?.Invoke("Canjes TTS: creá la recompensa desde la pestaña Twitch");
                return;
            }

            bool hasValidToken;
            try
            {
                hasValidToken = await oauth.EnsureValidTokenAsync(
                    cancellationToken, requireRedemptionManagement: true);
            }
            catch (HttpRequestException ex)
            {
                StatusChanged?.Invoke($"Canjes TTS: no se pudo validar la sesión ({ex.Message})");
                return;
            }
            catch (InvalidOperationException ex)
            {
                StatusChanged?.Invoke($"Canjes TTS: {ex.Message}");
                return;
            }
            if (!hasValidToken)
            {
                StatusChanged?.Invoke("Canjes TTS: vinculá tu cuenta de Twitch");
                return;
            }

            string broadcasterId;
            try
            {
                broadcasterId = await GetBroadcasterIdAsync(cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                StatusChanged?.Invoke($"Canjes TTS: no se pudo validar el canal ({ex.Message})");
                return;
            }
            catch (InvalidOperationException ex)
            {
                StatusChanged?.Invoke($"Canjes TTS: {ex.Message}");
                return;
            }
            catch (JsonException ex)
            {
                StatusChanged?.Invoke($"Canjes TTS: respuesta inválida de Twitch ({ex.Message})");
                return;
            }

            runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            runTask = RunLoopAsync(broadcasterId, runCancellation.Token);
        }
        finally
        {
            lifecycleLock.Release();
        }
    }

    public async Task StopAsync()
    {
        await lifecycleLock.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            lifecycleLock.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        if (runCancellation is null)
            return;

        runCancellation.Cancel();
        if (runTask is not null)
            await runTask;
        runCancellation.Dispose();
        runCancellation = null;
        runTask = null;
    }

    private async Task RunLoopAsync(string broadcasterId, CancellationToken cancellationToken)
    {
        var retryDelay = TimeSpan.FromSeconds(3);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!await oauth.EnsureValidTokenAsync(
                        cancellationToken, requireRedemptionManagement: true))
                    throw new InvalidOperationException("La sesión de Twitch no está conectada.");
                await RunSessionAsync(broadcasterId, cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                    StatusChanged?.Invoke("Canjes TTS: conexión cerrada; reconectando");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (
                ex is HttpRequestException or WebSocketException or JsonException or InvalidOperationException)
            {
                StatusChanged?.Invoke($"Canjes TTS: error ({ex.Message}); reintentando");
            }

            try
            {
                await Task.Delay(retryDelay, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            retryDelay = TimeSpan.FromSeconds(Math.Min(retryDelay.TotalSeconds * 2, 30));
        }
    }

    private async Task RunSessionAsync(string broadcasterId, CancellationToken cancellationToken)
    {
        ClientWebSocket? socket = new();
        try
        {
            await socket.ConnectAsync(new Uri(EventSubUrl), cancellationToken);
            using var welcome = await ReceiveJsonAsync(socket, cancellationToken)
                ?? throw new WebSocketException("Twitch cerró la conexión antes del saludo.");
            var sessionId = ReadSessionId(welcome);
            await CreateSubscriptionAsync(broadcasterId, sessionId, cancellationToken);
            StatusChanged?.Invoke($"Canjes TTS: conectado a #{config.TwitchChannel}");

            while (!cancellationToken.IsCancellationRequested)
            {
                using var message = await ReceiveJsonAsync(socket, cancellationToken);
                if (message is null)
                    return;

                var metadata = message.RootElement.GetProperty("metadata");
                var messageType = metadata.GetProperty("message_type").GetString();
                if (messageType == "session_reconnect")
                {
                    var reconnectUrl = message.RootElement
                        .GetProperty("payload")
                        .GetProperty("session")
                        .GetProperty("reconnect_url")
                        .GetString();
                    if (string.IsNullOrWhiteSpace(reconnectUrl))
                        throw new JsonException("Twitch no incluyó la URL de reconexión.");

                    var replacement = new ClientWebSocket();
                    try
                    {
                        await replacement.ConnectAsync(new Uri(reconnectUrl), cancellationToken);
                        using var nextWelcome = await ReceiveJsonAsync(replacement, cancellationToken)
                            ?? throw new WebSocketException("Twitch cerró la conexión de reconexión.");
                        _ = ReadSessionId(nextWelcome);
                        var previous = socket;
                        socket = replacement;
                        replacement = null;
                        previous.Dispose();
                    }
                    finally
                    {
                        replacement?.Dispose();
                    }
                    continue;
                }

                if (messageType == "revocation")
                {
                    var status = message.RootElement.GetProperty("payload")
                        .GetProperty("subscription").GetProperty("status").GetString();
                    throw new InvalidOperationException($"Twitch revocó la suscripción ({status}).");
                }

                if (messageType == "notification")
                    await HandleNotificationAsync(message.RootElement, metadata, cancellationToken);
            }
        }
        finally
        {
            socket?.Dispose();
        }
    }

    private async Task HandleNotificationAsync(
        JsonElement root,
        JsonElement metadata,
        CancellationToken cancellationToken)
    {
        var messageId = metadata.GetProperty("message_id").GetString();
        if (string.IsNullOrWhiteSpace(messageId) || !RememberNotification(messageId))
            return;

        var redemptionEvent = root.GetProperty("payload").GetProperty("event");
        var reward = redemptionEvent.GetProperty("reward");
        var rewardId = reward.GetProperty("id").GetString();
        if (!string.Equals(rewardId, config.TwitchTtsRewardId, StringComparison.Ordinal))
            return;

        var redemption = new TwitchRewardRedemption(
            redemptionEvent.GetProperty("broadcaster_user_id").GetString() ?? "",
            redemptionEvent.GetProperty("id").GetString() ?? "",
            rewardId ?? "",
            redemptionEvent.GetProperty("user_login").GetString() ?? "viewer",
            redemptionEvent.GetProperty("user_input").GetString() ?? "");
        await redemptionHandler(redemption);
    }

    private bool RememberNotification(string messageId)
    {
        lock (notificationLock)
        {
            if (!notificationIds.Add(messageId))
                return false;
            notificationOrder.Enqueue(messageId);
            while (notificationOrder.Count > 500)
                notificationIds.Remove(notificationOrder.Dequeue());
            return true;
        }
    }

    private async Task CreateSubscriptionAsync(
        string broadcasterId,
        string sessionId,
        CancellationToken cancellationToken)
    {
        using var request = CreateHelixRequest(
            HttpMethod.Post,
            "https://api.twitch.tv/helix/eventsub/subscriptions");
        request.Content = JsonContent.Create(new
        {
            type = SubscriptionType,
            version = "1",
            condition = new { broadcaster_user_id = broadcasterId },
            transport = new { method = "websocket", session_id = sessionId }
        });
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw CreateApiException(response.StatusCode, body);
    }

    private async Task<string> GetBroadcasterIdAsync(CancellationToken cancellationToken)
    {
        var channelLogin = config.TwitchChannel.Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(channelLogin))
            throw new InvalidOperationException("Configurá el canal de Twitch.");
        if (!string.Equals(secret.TwitchUsername, channelLogin, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Vinculá la cuenta dueña del canal; Twitch requiere que coincida con el canal configurado.");

        var uri = $"https://api.twitch.tv/helix/users?login={Uri.EscapeDataString(channelLogin)}";
        using var request = CreateHelixRequest(HttpMethod.Get, uri);
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw CreateApiException(response.StatusCode, body);

        using var document = JsonDocument.Parse(body);
        var users = document.RootElement.GetProperty("data");
        if (users.GetArrayLength() == 0)
            throw new InvalidOperationException($"Twitch no encontró el canal #{channelLogin}.");
        return users[0].GetProperty("id").GetString()
               ?? throw new JsonException("Twitch no devolvió el ID del canal.");
    }

    private async Task<ManageableReward?> FindManageableRewardAsync(
        string broadcasterId,
        string title,
        CancellationToken cancellationToken)
    {
        var uri = "https://api.twitch.tv/helix/channel_points/custom_rewards" +
                  $"?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&only_manageable_rewards=true";
        using var request = CreateHelixRequest(HttpMethod.Get, uri);
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw CreateApiException(response.StatusCode, body);

        using var document = JsonDocument.Parse(body);
        foreach (var reward in document.RootElement.GetProperty("data").EnumerateArray())
        {
            if (!string.Equals(
                    reward.GetProperty("title").GetString(),
                    title,
                    StringComparison.OrdinalIgnoreCase))
                continue;
            return new ManageableReward(
                reward.GetProperty("id").GetString()
                    ?? throw new JsonException("Twitch no devolvió el ID de la recompensa."),
                reward.GetProperty("title").GetString() ?? title,
                reward.GetProperty("cost").GetInt32(),
                reward.GetProperty("is_user_input_required").GetBoolean());
        }
        return null;
    }

    private async Task UpdateRewardCooldownAsync(
        string broadcasterId,
        string rewardId,
        AppConfig.RewardCooldownMode cooldownMode,
        int cooldownSeconds,
        CancellationToken cancellationToken)
    {
        var uri = "https://api.twitch.tv/helix/channel_points/custom_rewards" +
                  $"?broadcaster_id={Uri.EscapeDataString(broadcasterId)}" +
                  $"&id={Uri.EscapeDataString(rewardId)}";
        using var request = CreateHelixRequest(HttpMethod.Patch, uri);
        request.Content = JsonContent.Create(new
        {
            is_global_cooldown_enabled = cooldownMode == AppConfig.RewardCooldownMode.Global,
            global_cooldown_seconds = cooldownMode == AppConfig.RewardCooldownMode.Global
                ? cooldownSeconds
                : 0
        });
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw CreateApiException(response.StatusCode, body);
    }

    private HttpRequestMessage CreateHelixRequest(HttpMethod method, string uri)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", secret.TwitchAccessToken);
        request.Headers.Add("Client-Id", config.TwitchClientId);
        return request;
    }

    private static async Task<JsonDocument?> ReceiveJsonAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        var buffer = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                return null;
            if (result.MessageType != WebSocketMessageType.Text)
                throw new WebSocketException("Twitch envió un mensaje WebSocket no compatible.");
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return JsonDocument.Parse(stream.ToArray());
    }

    private static string ReadSessionId(JsonDocument welcome)
    {
        if (welcome.RootElement.GetProperty("metadata").GetProperty("message_type").GetString()
            != "session_welcome")
            throw new JsonException("Twitch no envió el saludo esperado de EventSub.");
        return welcome.RootElement.GetProperty("payload").GetProperty("session")
                   .GetProperty("id").GetString()
               ?? throw new JsonException("Twitch no devolvió el ID de sesión de EventSub.");
    }

    private static HttpRequestException CreateApiException(HttpStatusCode statusCode, string body)
    {
        var message = body;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("message", out var errorMessage))
                message = errorMessage.GetString() ?? body;
        }
        catch (JsonException)
        {
        }

        return new HttpRequestException(
            $"Solicitud a Twitch fallida ({(int)statusCode}): {message}",
            null,
            statusCode);
    }

    private sealed record ManageableReward(
        string Id,
        string Title,
        int Cost,
        bool IsUserInputRequired);
}
