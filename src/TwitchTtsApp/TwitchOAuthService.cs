using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TwitchTtsApp;

public sealed class TwitchOAuthService
{
    private const string DeviceGrantType = "urn:ietf:params:oauth:grant-type:device_code";
    private const string ChatScope = "chat:read";
    private const string RedemptionManagementScope = "channel:manage:redemptions";
    private const string DeviceEndpoint = "https://id.twitch.tv/oauth2/device";
    private const string TokenEndpoint = "https://id.twitch.tv/oauth2/token";
    private const string ValidateEndpoint = "https://id.twitch.tv/oauth2/validate";
    private static readonly HttpClient Http = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppConfig config;
    private readonly AppConfig.AwsSecret secret;

    public TwitchOAuthService(AppConfig config, AppConfig.AwsSecret secret)
    {
        this.config = config;
        this.secret = secret;
    }

    public async Task<DeviceLogin> BeginDeviceLoginAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.TwitchClientId))
            throw new InvalidOperationException(
                "Primero registrá una app en Twitch Developers y pegá su Client ID.");

        using var deviceResponse = await Http.PostAsync(
            DeviceEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = config.TwitchClientId,
                ["scopes"] = GetRequestedScopes()
            }),
            cancellationToken);
        var device = await ReadSuccessAsync<DeviceAuthorization>(
            deviceResponse, cancellationToken);

        return new DeviceLogin(
            device.DeviceCode,
            device.UserCode,
            device.VerificationUri,
            device.ExpiresIn,
            Math.Max(1, device.Interval));
    }

    public async Task<string> CompleteDeviceLoginAsync(
        DeviceLogin device,
        CancellationToken cancellationToken)
    {
        var intervalSeconds = device.Interval;
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(device.ExpiresIn);

        while (DateTimeOffset.UtcNow < expiresAt)
        {
            await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), cancellationToken);
            using var tokenResponse = await Http.PostAsync(
                TokenEndpoint,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = config.TwitchClientId,
                    ["device_code"] = device.DeviceCode,
                    ["grant_type"] = DeviceGrantType
                }),
                cancellationToken);

            if (tokenResponse.IsSuccessStatusCode)
            {
                var token = await ReadSuccessAsync<TokenResponse>(
                    tokenResponse, cancellationToken);
                var identity = await ValidateAsync(token.AccessToken, cancellationToken);
                EnsureClientMatches(identity);
                EnsureRequiredScopes(identity.Scopes, config.TwitchChannelPointsEnabled);

                secret.TwitchAccessToken = token.AccessToken;
                secret.TwitchRefreshToken = token.RefreshToken;
                secret.TwitchUsername = identity.Login;
                SecretProtector.Save(secret);
                return identity.Login;
            }

            var error = await ReadErrorAsync(tokenResponse, cancellationToken);
            if (error.Message.Equals("authorization_pending", StringComparison.OrdinalIgnoreCase))
                continue;
            if (error.Message.Equals("slow_down", StringComparison.OrdinalIgnoreCase))
            {
                intervalSeconds += 5;
                continue;
            }
            if (error.Message.Equals("access_denied", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Se canceló la autorización de Twitch.");
            if (error.Message.Equals("expired_token", StringComparison.OrdinalIgnoreCase))
                break;

            throw new InvalidOperationException(
                $"Twitch no pudo completar el inicio de sesión: {error.Message}");
        }

        throw new TimeoutException("El código de Twitch venció. Volvé a iniciar la conexión.");
    }

    public async Task<bool> EnsureValidTokenAsync(
        CancellationToken cancellationToken,
        bool requireRedemptionManagement = false)
    {
        if (string.IsNullOrWhiteSpace(secret.TwitchAccessToken))
            return false;

        var identity = await TryValidateAsync(secret.TwitchAccessToken, cancellationToken);
        if (identity is not null)
        {
            EnsureClientMatches(identity);
            EnsureRequiredScopes(identity.Scopes, requireRedemptionManagement);
            secret.TwitchUsername = identity.Login;
            return true;
        }

        if (string.IsNullOrWhiteSpace(secret.TwitchRefreshToken))
            throw new InvalidOperationException(
                "La sesión de Twitch venció. Volvé a conectar tu cuenta.");

        using var refreshResponse = await Http.PostAsync(
            TokenEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = config.TwitchClientId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = secret.TwitchRefreshToken
            }),
            cancellationToken);
        var refreshed = await ReadSuccessAsync<TokenResponse>(
            refreshResponse, cancellationToken);

        secret.TwitchAccessToken = refreshed.AccessToken;
        secret.TwitchRefreshToken = refreshed.RefreshToken;
        SecretProtector.Save(secret);

        identity = await ValidateAsync(secret.TwitchAccessToken, cancellationToken);
        EnsureClientMatches(identity);
        EnsureRequiredScopes(identity.Scopes, requireRedemptionManagement);
        secret.TwitchUsername = identity.Login;
        SecretProtector.Save(secret);
        return true;
    }

    private async Task<ValidationResponse> ValidateAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        var identity = await TryValidateAsync(accessToken, cancellationToken);
        return identity ?? throw new InvalidOperationException(
            "Twitch rechazó la sesión. Volvé a conectar tu cuenta.");
    }

    private async Task<ValidationResponse?> TryValidateAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ValidateEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", accessToken);
        using var response = await Http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;

        return await ReadSuccessAsync<ValidationResponse>(response, cancellationToken);
    }

    private void EnsureClientMatches(ValidationResponse identity)
    {
        if (!identity.ClientId.Equals(config.TwitchClientId, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "El token de Twitch pertenece a otro Client ID. Volvé a conectar la cuenta.");
    }

    private string GetRequestedScopes()
    {
        return config.TwitchChannelPointsEnabled
            ? $"{ChatScope} {RedemptionManagementScope}"
            : ChatScope;
    }

    private static void EnsureRequiredScopes(
        IEnumerable<string> scopes,
        bool requireRedemptionManagement)
    {
        if (!scopes.Contains(ChatScope, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "La autorización no incluye chat:read. Volvé a vincular la cuenta.");
        if (requireRedemptionManagement &&
            !scopes.Contains(RedemptionManagementScope, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "La autorización no incluye channel:manage:redemptions. Volvé a vincular la cuenta con la recompensa TTS activada.");
    }

    private static async Task<T> ReadSuccessAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var error = await ReadErrorAsync(response, cancellationToken);
            throw new HttpRequestException(
                $"Solicitud a Twitch fallida ({(int)response.StatusCode}): {error.Message}");
        }

        return await JsonSerializer.DeserializeAsync<T>(
                   await response.Content.ReadAsStreamAsync(cancellationToken),
                   JsonOptions,
                   cancellationToken)
               ?? throw new InvalidOperationException("Twitch devolvió una respuesta vacía.");
    }

    private static async Task<ApiError> ReadErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            return JsonSerializer.Deserialize<ApiError>(body, JsonOptions)
                   ?? new ApiError { Message = response.ReasonPhrase ?? "Error desconocido" };
        }
        catch (JsonException)
        {
            return new ApiError { Message = response.ReasonPhrase ?? "Error desconocido" };
        }
    }

    private sealed record DeviceAuthorization(
        [property: JsonPropertyName("device_code")] string DeviceCode,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("interval")] int Interval,
        [property: JsonPropertyName("user_code")] string UserCode,
        [property: JsonPropertyName("verification_uri")] string VerificationUri);

    public sealed record DeviceLogin(
        string DeviceCode,
        string UserCode,
        string VerificationUri,
        int ExpiresIn,
        int Interval);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken);

    private sealed record ValidationResponse(
        [property: JsonPropertyName("client_id")] string ClientId,
        [property: JsonPropertyName("login")] string Login,
        [property: JsonPropertyName("scopes")] string[] Scopes);

    private sealed class ApiError
    {
        public string Message { get; set; } = "";
    }
}
