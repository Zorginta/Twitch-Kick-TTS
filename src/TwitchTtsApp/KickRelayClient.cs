using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TwitchTtsApp;

public sealed class KickRelayClient
{
    private const string RelayBaseUrl = "https://nowplaying-kick-relay.zorginta.workers.dev";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly AppConfig.AwsSecret secret;
    private readonly Func<string, string, Task> messageHandler;
    private readonly SemaphoreSlim connectionLock = new(1, 1);
    private readonly object listenerLock = new();
    private CancellationTokenSource? listenerCancellation;
    private Task? listenerTask;

    public event Action<string>? StatusChanged;

    public KickRelayClient(AppConfig.AwsSecret secret, Func<string, string, Task> messageHandler)
    {
        this.secret = secret;
        this.messageHandler = messageHandler;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(secret.KickRelayToken) ||
            string.IsNullOrWhiteSpace(secret.KickRelayChannelId))
        {
            StatusChanged?.Invoke("Kick: cuenta sin vincular");
            return Task.CompletedTask;
        }

        StartListener(cancellationToken);
        return Task.CompletedTask;
    }

    public Task StopAsync() => StopListenerAsync();

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        await connectionLock.WaitAsync(cancellationToken);
        try
        {
            StatusChanged?.Invoke("Kick: esperando autorización en el navegador");
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var startRequest = new HttpRequestMessage(HttpMethod.Post, $"{RelayBaseUrl}/api/connect")
            {
                Content = JsonContent.Create(new { codeVerifier = verifier, codeChallenge = challenge })
            };
            using var startResponse = await Http.SendAsync(startRequest, cancellationToken);
            var startBody = await startResponse.Content.ReadAsStringAsync(cancellationToken);
            EnsureSuccess(startResponse, startBody);
            using var startDocument = JsonDocument.Parse(startBody);
            var start = startDocument.RootElement;
            var state = ReadRequiredString(start, "state");
            var sessionToken = ReadRequiredString(start, "sessionToken");
            var authorizeUrl = ReadRequiredString(start, "authorizeUrl");
            Process.Start(new ProcessStartInfo(authorizeUrl) { UseShellExecute = true });

            var connected = await WaitForAuthorizationAsync(
                state, sessionToken, cancellationToken);
            secret.KickRelayToken = sessionToken;
            secret.KickRelayChannelId = connected.ChannelId;
            secret.KickRelayUsername = connected.Username;
            SecretProtector.Save(secret);

            await StopListenerAsync();
            StartListener(cancellationToken);
            StatusChanged?.Invoke($"Kick: conectado a {connected.Username}; esperando mensajes");
        }
        finally
        {
            connectionLock.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(secret.KickRelayToken) ||
            string.IsNullOrWhiteSpace(secret.KickRelayChannelId))
        {
            StatusChanged?.Invoke("Kick: cuenta sin vincular");
            return;
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{RelayBaseUrl}/api/channels/{Uri.EscapeDataString(secret.KickRelayChannelId)}/disconnect");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", secret.KickRelayToken);
        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);

        await StopListenerAsync();
        secret.KickRelayToken = "";
        secret.KickRelayChannelId = "";
        secret.KickRelayUsername = "";
        SecretProtector.Save(secret);
        using var document = JsonDocument.Parse(body);
        var warning = document.RootElement.TryGetProperty("warning", out var warningElement)
            ? warningElement.GetString()
            : null;
        StatusChanged?.Invoke(string.IsNullOrWhiteSpace(warning)
            ? "Kick: cuenta desconectada"
            : $"Kick: desconectado. {warning}");
    }

    private async Task<(string ChannelId, string Username)> WaitForAuthorizationAsync(
        string state,
        string sessionToken,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(
                HttpMethod.Get, $"{RelayBaseUrl}/api/connect/{Uri.EscapeDataString(state)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
            using var response = await Http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var error = TryReadError(body) ?? $"El servicio respondió {(int)response.StatusCode}.";
                throw new HttpRequestException(error);
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (ReadRequiredString(root, "status") == "connected")
                return (
                    ReadRequiredString(root, "channelId"),
                    ReadRequiredString(root, "username"));

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }

        throw new TimeoutException(
            "La autorización de Kick tardó demasiado. Volvé a intentarlo.");
    }

    private void StartListener(CancellationToken parentCancellationToken)
    {
        lock (listenerLock)
        {
            if (listenerTask is { IsCompleted: false })
                return;
            listenerCancellation?.Dispose();
            listenerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                parentCancellationToken);
            listenerTask = ListenAsync(listenerCancellation.Token);
        }
    }

    private async Task StopListenerAsync()
    {
        Task? currentTask;
        lock (listenerLock)
        {
            listenerCancellation?.Cancel();
            currentTask = listenerTask;
            listenerTask = null;
        }

        if (currentTask is not null)
        {
            try
            {
                await currentTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        lock (listenerLock)
        {
            listenerCancellation?.Dispose();
            listenerCancellation = null;
        }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        var retryDelay = TimeSpan.FromSeconds(2);
        while (!cancellationToken.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", $"Bearer {secret.KickRelayToken}");
            var socketUri = new Uri(
                $"{RelayBaseUrl.Replace("https://", "wss://", StringComparison.Ordinal)}/api/channels/{Uri.EscapeDataString(secret.KickRelayChannelId)}/socket");
            try
            {
                await socket.ConnectAsync(socketUri, cancellationToken);
                retryDelay = TimeSpan.FromSeconds(2);
                StatusChanged?.Invoke(
                    $"Kick: conectado a {secret.KickRelayUsername}; esperando mensajes");
                await ReceiveMessagesAsync(socket, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or
                                           IOException or JsonException or InvalidDataException or
                                           OperationCanceledException)
            {
                StatusChanged?.Invoke($"Kick: conexión interrumpida ({ex.Message})");
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(retryDelay, cancellationToken);
                retryDelay = TimeSpan.FromSeconds(Math.Min(retryDelay.TotalSeconds * 2, 30));
            }
        }
    }

    private async Task ReceiveMessagesAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            var result = await socket.ReceiveAsync(
                new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                return;
            if (result.MessageType != WebSocketMessageType.Text)
                continue;
            if (message.Length + result.Count > 64 * 1024)
                throw new InvalidDataException("El relay envió un mensaje demasiado grande.");
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage)
                continue;

            using var document = JsonDocument.Parse(message.ToArray());
            message.SetLength(0);
            var root = document.RootElement;
            var id = ReadRequiredString(root, "id");
            var username = ReadRequiredString(root, "username");
            var content = ReadRequiredString(root, "content");
            content = Regex.Replace(content, @"\[emote:\d+:[^\]]+\]", " ",
                RegexOptions.IgnoreCase).Trim();
            if (!string.IsNullOrWhiteSpace(content))
                await messageHandler(username, content);

            var acknowledgement = JsonSerializer.SerializeToUtf8Bytes(new { type = "ack", id });
            await socket.SendAsync(
                new ArraySegment<byte>(acknowledgement),
                WebSocketMessageType.Text, true, cancellationToken);
        }
    }

    private static string ReadRequiredString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            throw new JsonException($"El relay no devolvió '{propertyName}'.");
        return value.GetString()!;
    }

    private static void EnsureSuccess(HttpResponseMessage response, string body)
    {
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                TryReadError(body) ?? $"El servicio respondió {(int)response.StatusCode}.");
    }

    private static string? TryReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("error", out var error)
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
