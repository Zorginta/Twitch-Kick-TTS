using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TwitchTtsApp;

public sealed class TtsQuotaExceededException : Exception
{
    public TtsQuotaExceededException(string provider, string details)
        : base($"{provider} informó que se agotó la cuota o los créditos disponibles. {details}")
    {
        Provider = provider;
    }

    public string Provider { get; }
}

public sealed record CloudTtsVoiceOption(string Id, string Name)
{
    public string DisplayName => Name;
}

public sealed record CloudTtsModelOption(string Id, string Name)
{
    public string DisplayName => Name;
}

public sealed record TtsAccountBalance(
    string Provider,
    long? CharactersUsed,
    long? CharacterAllowance,
    long? CharactersRemaining,
    string? ApiCreditBalance,
    long? PackageBalance,
    long? PackageTotal,
    long? PackageExtraBalance,
    bool? HasFreeCredit,
    string? Plan,
    string? AccountStatus,
    DateTimeOffset? RenewsAt);

public sealed class CloudTtsService
{
    private const string FishAudioApi = "https://api.fish.audio";
    private const string ElevenLabsApi = "https://api.elevenlabs.io";
    private const string TtsMonsterApi = "https://api.console.tts.monster";
    private static readonly HttpClient httpClient = new();

    private readonly AppConfig config;
    private readonly AppConfig.AwsSecret secret;
    private readonly TtsUsageTracker usageTracker;
    private readonly ConcurrentDictionary<TtsProvider, IReadOnlySet<string>> spanishVoiceIds = new();

    public CloudTtsService(
        AppConfig config,
        AppConfig.AwsSecret secret,
        TtsUsageTracker usageTracker)
    {
        this.config = config;
        this.secret = secret;
        this.usageTracker = usageTracker;
    }

    public async Task<IReadOnlyList<CloudTtsVoiceOption>> GetVoicesAsync(
        TtsProvider provider,
        CancellationToken cancellationToken)
    {
        var voices = await (provider switch
        {
            TtsProvider.FishAudio => GetFishAudioVoicesAsync(cancellationToken),
            TtsProvider.ElevenLabs => GetElevenLabsVoicesAsync(cancellationToken),
            TtsProvider.TtsMonster => GetTtsMonsterVoicesAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        });
        spanishVoiceIds[provider] = new HashSet<string>(
            voices.Select(voice => voice.Id),
            StringComparer.OrdinalIgnoreCase);
        return voices;
    }

    public Task<IReadOnlyList<CloudTtsModelOption>> GetModelsAsync(
        TtsProvider provider,
        CancellationToken cancellationToken) =>
        provider switch
        {
            TtsProvider.FishAudio => Task.FromResult<IReadOnlyList<CloudTtsModelOption>>(
                [
                    new("s3-pro-free", "S3 Pro Free — gratis"),
                    new("s3-pro", "S3 Pro — pago"),
                    new("s2.1-pro", "S2.1 Pro — pago"),
                    new("s2-pro", "S2 Pro — pago"),
                    new("drama-3", "Drama 3 — pago")
                ]),
            TtsProvider.ElevenLabs => GetElevenLabsModelsAsync(cancellationToken),
            _ => Task.FromResult<IReadOnlyList<CloudTtsModelOption>>([])
        };

    public Task<TtsAccountBalance> GetAccountBalanceAsync(
        TtsProvider provider,
        CancellationToken cancellationToken) =>
        provider switch
        {
            TtsProvider.FishAudio => GetFishAudioBalanceAsync(cancellationToken),
            TtsProvider.ElevenLabs => GetElevenLabsBalanceAsync(cancellationToken),
            TtsProvider.TtsMonster => GetTtsMonsterBalanceAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };

    public async Task<string> SynthesizeAsync(
        TtsProvider provider,
        string text,
        CancellationToken cancellationToken)
    {
        var voiceId = GetConfiguredVoiceId(provider);
        if (string.IsNullOrWhiteSpace(voiceId))
            throw new InvalidOperationException($"Elegí una voz española de {GetProviderName(provider)}.");
        if (!await IsConfiguredVoiceSpanishAsync(provider, voiceId, cancellationToken))
            throw new InvalidOperationException(
                $"La voz guardada de {GetProviderName(provider)} no está identificada como español. " +
                "Actualizá la lista y elegí una voz española antes de sintetizar.");

        return await (provider switch
        {
            TtsProvider.FishAudio => SynthesizeFishAudioAsync(text, cancellationToken),
            TtsProvider.ElevenLabs => SynthesizeElevenLabsAsync(text, cancellationToken),
            TtsProvider.TtsMonster => SynthesizeTtsMonsterAsync(text, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        });
    }

    private async Task<bool> IsConfiguredVoiceSpanishAsync(
        TtsProvider provider,
        string voiceId,
        CancellationToken cancellationToken)
    {
        if (!spanishVoiceIds.TryGetValue(provider, out var voices))
        {
            await GetVoicesAsync(provider, cancellationToken);
            spanishVoiceIds.TryGetValue(provider, out voices);
        }

        return voices?.Contains(voiceId) == true;
    }

    private string GetConfiguredVoiceId(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => config.FishAudioVoiceId,
            TtsProvider.ElevenLabs => config.ElevenLabsVoiceId,
            TtsProvider.TtsMonster => config.TtsMonsterVoiceId,
            _ => ""
        };

    private static string GetProviderName(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => "Fish Audio",
            TtsProvider.ElevenLabs => "ElevenLabs",
            TtsProvider.TtsMonster => "TTS.Monster",
            _ => "el proveedor"
        };

    private async Task<IReadOnlyList<CloudTtsVoiceOption>> GetFishAudioVoicesAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.FishAudioApiKey, "Fish Audio");
        var voices = new Dictionary<string, CloudTtsVoiceOption>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var ownModels in new[] { false, true })
        {
            for (var page = 1; page <= 20; page++)
            {
                var query = $"language=es&page_size=100&page_number={page}&self={ownModels.ToString().ToLowerInvariant()}";
                if (!ownModels)
                    query += "&licensed=true";

                using var request = new HttpRequestMessage(
                    HttpMethod.Get, $"{FishAudioApi}/model?{query}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                using var response = await SendAsync(request, "Fish Audio", cancellationToken);
                using var document = await ReadJsonAsync(response, cancellationToken);
                var root = document.RootElement;
                if (!root.TryGetProperty("items", out var items) ||
                    items.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException(
                        "Fish Audio devolvió una lista de voces con un formato no válido.");

                foreach (var item in items.EnumerateArray())
                {
                    if (!GetString(item, "type").Equals(
                            "tts", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var language = GetString(item, "language");
                    if (language.Length > 0 && !IsSpanishLanguage(language))
                        continue;
                    var id = GetString(item, "_id");
                    var name = GetString(item, "title");
                    if (id.Length > 0 && name.Length > 0)
                        voices[id] = new CloudTtsVoiceOption(id, name);
                }

                if (!root.TryGetProperty("has_more", out var hasMore) ||
                    hasMore.ValueKind != JsonValueKind.True)
                    break;

                if (page == 20)
                    throw new InvalidOperationException(
                        "Fish Audio devolvió demasiadas voces para cargar en una sola lista.");
            }
        }

        return voices.Values
            .OrderBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<IReadOnlyList<CloudTtsVoiceOption>> GetElevenLabsVoicesAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.ElevenLabsApiKey, "ElevenLabs");
        var voices = new Dictionary<string, CloudTtsVoiceOption>(
            StringComparer.OrdinalIgnoreCase);
        string? nextPageToken = null;

        for (var page = 0; page < 50; page++)
        {
            var query = "page_size=100";
            if (!string.IsNullOrWhiteSpace(nextPageToken))
                query += $"&next_page_token={Uri.EscapeDataString(nextPageToken)}";

            using var request = new HttpRequestMessage(
                HttpMethod.Get, $"{ElevenLabsApi}/v2/voices?{query}");
            request.Headers.Add("xi-api-key", apiKey);
            using var response = await SendAsync(request, "ElevenLabs", cancellationToken);
            using var document = await ReadJsonAsync(response, cancellationToken);
            var root = document.RootElement;
            if (!root.TryGetProperty("voices", out var items) ||
                items.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException(
                    "ElevenLabs devolvió una lista de voces con un formato no válido.");

            foreach (var item in items.EnumerateArray())
            {
                var id = GetString(item, "voice_id");
                var name = GetString(item, "name");
                if (id.Length > 0 && name.Length > 0 && IsSpanishVoice(item))
                    voices[id] = new CloudTtsVoiceOption(id, name);
            }

            if (!root.TryGetProperty("has_more", out var hasMore) ||
                hasMore.ValueKind != JsonValueKind.True ||
                !root.TryGetProperty("next_page_token", out var nextToken) ||
                nextToken.ValueKind != JsonValueKind.String)
                break;

            var next = nextToken.GetString();
            if (string.IsNullOrWhiteSpace(next) ||
                string.Equals(next, nextPageToken, StringComparison.Ordinal))
                break;
            nextPageToken = next;
            if (page == 49)
                throw new InvalidOperationException(
                    "ElevenLabs devolvió demasiadas voces para cargar en una sola lista.");
        }

        return voices.Values
            .OrderBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<IReadOnlyList<CloudTtsModelOption>> GetElevenLabsModelsAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.ElevenLabsApiKey, "ElevenLabs");
        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"{ElevenLabsApi}/v1/models");
        request.Headers.Add("xi-api-key", apiKey);
        using var response = await SendAsync(request, "ElevenLabs", cancellationToken);
        using var document = await ReadJsonAsync(response, cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("ElevenLabs devolvió una lista de modelos no válida.");

        return document.RootElement.EnumerateArray()
            .Where(model =>
                model.TryGetProperty("can_do_text_to_speech", out var canDoTts) &&
                canDoTts.ValueKind == JsonValueKind.True)
            .Select(model =>
            {
                var id = GetString(model, "model_id");
                var name = GetString(model, "name");
                return new CloudTtsModelOption(id, name.Length > 0 ? name : id);
            })
            .Where(model => model.Id.Length > 0)
            .OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<TtsAccountBalance> GetFishAudioBalanceAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.FishAudioApiKey, "Fish Audio");
        using var creditRequest = new HttpRequestMessage(
            HttpMethod.Get, $"{FishAudioApi}/wallet/self/api-credit?check_free_credit=true");
        creditRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var creditResponse = await SendAsync(
            creditRequest, "Fish Audio", cancellationToken);
        using var creditDocument = await ReadJsonAsync(creditResponse, cancellationToken);
        var creditRoot = creditDocument.RootElement;
        var credit = GetStringOrNumber(creditRoot, "credit");
        if (credit.Length == 0)
            throw new InvalidOperationException(
                "Fish Audio devolvió un saldo de créditos con un formato no válido.");

        using var packageRequest = new HttpRequestMessage(
            HttpMethod.Get, $"{FishAudioApi}/wallet/self/package");
        packageRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var packageResponse = await SendAsync(
            packageRequest, "Fish Audio", cancellationToken);
        using var packageDocument = await ReadJsonAsync(packageResponse, cancellationToken);
        var packageRoot = packageDocument.RootElement;
        var packageBalance = GetRequiredInt64(packageRoot, "balance", "Fish Audio");
        var packageTotal = GetRequiredInt64(packageRoot, "total", "Fish Audio");

        // La API no informa una fecha de renovación confiable: finished_at se usa solo como
        // referencia del ciclo mensual y la interfaz estima el próximo reinicio a partir de ella.
        var renewal = GetOptionalDateTimeOffset(packageRoot, "current_period_end") ??
            GetOptionalDateTimeOffset(packageRoot, "finished_at");
        return new TtsAccountBalance(
            "Fish Audio",
            null,
            null,
            null,
            credit,
            packageBalance,
            packageTotal,
            GetOptionalInt64(packageRoot, "extra_balance"),
            GetOptionalBoolean(creditRoot, "has_free_credit"),
            GetString(packageRoot, "type"),
            GetString(packageRoot, "subscription_status"),
            renewal);
    }

    private async Task<TtsAccountBalance> GetElevenLabsBalanceAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.ElevenLabsApiKey, "ElevenLabs");
        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"{ElevenLabsApi}/v1/user/subscription");
        request.Headers.Add("xi-api-key", apiKey);
        using var response = await SendAsync(request, "ElevenLabs", cancellationToken);
        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var used = GetRequiredInt64(root, "character_count", "ElevenLabs");
        var allowance = GetRequiredInt64(root, "character_limit", "ElevenLabs");
        return new TtsAccountBalance(
            "ElevenLabs",
            used,
            allowance,
            allowance - used,
            null,
            null,
            null,
            null,
            null,
            GetString(root, "tier"),
            GetString(root, "status"),
            GetOptionalUnixDateTimeOffset(root, "next_character_count_reset_unix"));
    }

    private async Task<TtsAccountBalance> GetTtsMonsterBalanceAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.TtsMonsterApiKey, "TTS.Monster");
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{TtsMonsterApi}/user");
        request.Headers.TryAddWithoutValidation("Authorization", apiKey);
        using var response = await SendAsync(request, "TTS.Monster", cancellationToken);
        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var used = GetRequiredInt64(root, "character_usage", "TTS.Monster");
        var allowance = GetRequiredInt64(root, "character_allowance", "TTS.Monster");
        return new TtsAccountBalance(
            "TTS.Monster",
            used,
            allowance,
            allowance - used,
            null,
            null,
            null,
            null,
            null,
            GetString(root, "current_plan"),
            GetString(root, "status"),
            GetOptionalUnixDateTimeOffset(root, "renewal_time"));
    }

    private async Task<IReadOnlyList<CloudTtsVoiceOption>> GetTtsMonsterVoicesAsync(
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.TtsMonsterApiKey, "TTS.Monster");
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{TtsMonsterApi}/voices");
        request.Headers.TryAddWithoutValidation("Authorization", apiKey);
        using var response = await SendAsync(request, "TTS.Monster", cancellationToken);
        using var document = await ReadJsonAsync(response, cancellationToken);
        var voices = new Dictionary<string, CloudTtsVoiceOption>(
            StringComparer.OrdinalIgnoreCase);

        if (!document.RootElement.TryGetProperty("voices", out var publicVoices) ||
            publicVoices.ValueKind != JsonValueKind.Array ||
            !document.RootElement.TryGetProperty("customVoices", out var customVoices) ||
            customVoices.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(
                "TTS.Monster devolvió una lista de voces con un formato no válido.");

        AddMonsterVoices(document.RootElement, "voices", voices);
        AddMonsterVoices(document.RootElement, "customVoices", voices);
        return voices.Values
            .OrderBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<string> SynthesizeFishAudioAsync(
        string text,
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.FishAudioApiKey, "Fish Audio");
        if (string.IsNullOrWhiteSpace(config.FishAudioVoiceId))
            throw new InvalidOperationException("Elegí una voz de Fish Audio.");

        var speed = Math.Clamp(config.FishAudioSpeed, 0.5m, 2m);
        var model = string.IsNullOrWhiteSpace(config.FishAudioModel)
            ? "s3-pro-free"
            : config.FishAudioModel;
        var settings = $"{model}:{config.FishAudioVoiceId}:{speed}";
        return await SynthesizeCachedAsync(
            "Fish Audio", text, settings, ".mp3",
            async () =>
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post, $"{FishAudioApi}/v1/tts");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Headers.Add("model", model);
                request.Content = JsonContent(new
                {
                    text,
                    reference_id = config.FishAudioVoiceId,
                    format = "mp3",
                    prosody = new { speed }
                });
                using var response = await SendAsync(request, "Fish Audio", cancellationToken);
                return await response.Content.ReadAsByteArrayAsync(cancellationToken);
            },
            cancellationToken);
    }

    private async Task<string> SynthesizeElevenLabsAsync(
        string text,
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.ElevenLabsApiKey, "ElevenLabs");
        if (string.IsNullOrWhiteSpace(config.ElevenLabsVoiceId))
            throw new InvalidOperationException("Elegí una voz de ElevenLabs.");

        var model = string.IsNullOrWhiteSpace(config.ElevenLabsModelId)
            ? "eleven_multilingual_v2"
            : config.ElevenLabsModelId;
        var stability = Math.Clamp(config.ElevenLabsStability, 0m, 1m);
        var similarity = Math.Clamp(config.ElevenLabsSimilarity, 0m, 1m);
        var style = Math.Clamp(config.ElevenLabsStyle, 0m, 1m);
        var speed = Math.Clamp(config.ElevenLabsSpeed, 0.7m, 1.2m);
        var settings = $"{model}:{config.ElevenLabsVoiceId}:{stability}:{similarity}:{style}:{speed}:{config.ElevenLabsSpeakerBoost}";
        var voiceId = Uri.EscapeDataString(config.ElevenLabsVoiceId);
        return await SynthesizeCachedAsync(
            "ElevenLabs", text, settings, ".mp3",
            async () =>
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"{ElevenLabsApi}/v1/text-to-speech/{voiceId}?output_format=mp3_44100_128");
                request.Headers.Add("xi-api-key", apiKey);
                request.Content = JsonContent(new
                {
                    text,
                    model_id = model,
                    voice_settings = new
                    {
                        stability,
                        similarity_boost = similarity,
                        style,
                        speed,
                        use_speaker_boost = config.ElevenLabsSpeakerBoost
                    }
                });
                using var response = await SendAsync(request, "ElevenLabs", cancellationToken);
                return await response.Content.ReadAsByteArrayAsync(cancellationToken);
            },
            cancellationToken);
    }

    private async Task<string> SynthesizeTtsMonsterAsync(
        string text,
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(secret.TtsMonsterApiKey, "TTS.Monster");
        if (string.IsNullOrWhiteSpace(config.TtsMonsterVoiceId))
            throw new InvalidOperationException("Elegí una voz de TTS.Monster.");
        if (new System.Globalization.StringInfo(text).LengthInTextElements > 500)
            throw new InvalidOperationException(
                "TTS.Monster admite hasta 500 caracteres por mensaje. Bajá el largo máximo en la pestaña Reglas.");

        var voiceId = config.TtsMonsterVoiceId;
        return await SynthesizeCachedAsync(
            "TTS.Monster", text, voiceId, ".wav",
            async () =>
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post, $"{TtsMonsterApi}/generate")
                {
                    Content = JsonContent(new
                    {
                        voice_id = voiceId,
                        message = text,
                        return_usage = true
                    })
                };
                request.Headers.TryAddWithoutValidation("Authorization", apiKey);
                using var response = await SendAsync(request, "TTS.Monster", cancellationToken);
                using var document = await ReadJsonAsync(response, cancellationToken);
                var root = document.RootElement;
                if (root.TryGetProperty("status", out var status) &&
                    int.TryParse(status.ToString(), out var statusCode))
                {
                    if (statusCode == 402)
                        throw new TtsQuotaExceededException(
                            "TTS.Monster", "La cuota de caracteres fue excedida.");
                    if (statusCode != 200)
                        throw new InvalidOperationException(
                            $"TTS.Monster rechazó la solicitud (estado {statusCode}).");
                }

                var audioUrl = GetString(root, "url");
                if (!Uri.TryCreate(audioUrl, UriKind.Absolute, out var uri) ||
                    uri.Scheme != Uri.UriSchemeHttps ||
                    !uri.Host.EndsWith(".tts.monster", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "TTS.Monster devolvió una dirección de audio no válida.");

                using var audioRequest = new HttpRequestMessage(HttpMethod.Get, uri);
                using var audioResponse = await SendAsync(
                    audioRequest, "Descarga de audio TTS.Monster", cancellationToken);
                return await audioResponse.Content.ReadAsByteArrayAsync(cancellationToken);
            },
            cancellationToken);
    }

    private async Task<string> SynthesizeCachedAsync(
        string provider,
        string text,
        string settings,
        string extension,
        Func<Task<byte[]>> generate,
        CancellationToken cancellationToken)
    {
        var cacheKey = JsonSerializer.Serialize(new[] { provider, settings, text });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey)))
            .ToLowerInvariant();
        var path = Path.Combine(AppConfig.CacheDirectory, $"{hash}{extension}");
        if (File.Exists(path))
            return path;

        var audio = await generate();
        if (audio.Length == 0)
            throw new InvalidOperationException($"{provider} devolvió un audio vacío.");

        usageTracker.Record(provider, text);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, audio, cancellationToken);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }

        return path;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        string provider,
        CancellationToken cancellationToken)
    {
        var response = await httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.IsSuccessStatusCode)
            return response;

        using (response)
        {
            var statusCode = response.StatusCode;
            var reasonPhrase = response.ReasonPhrase;
            var details = await response.Content.ReadAsStringAsync(cancellationToken);
            if (IsQuotaExhaustion(provider, statusCode, details))
                throw new TtsQuotaExceededException(
                    provider, details.Length > 500 ? details[..500] : details);
            if (details.Length > 500)
                details = details[..500];
            throw new HttpRequestException(
                $"{provider} respondió HTTP {(int)statusCode} ({reasonPhrase}): {details}");
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static StringContent JsonContent<T>(T value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static string RequireApiKey(string apiKey, string provider) =>
        !string.IsNullOrWhiteSpace(apiKey)
            ? apiKey
            : throw new InvalidOperationException($"Ingresá la clave de API de {provider}.");

    private static string GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? ""
            : "";

    private static string GetStringOrNumber(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
            return "";
        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString() ?? "",
            JsonValueKind.Number => property.GetRawText(),
            _ => ""
        };
    }

    private static long GetRequiredInt64(
        JsonElement element,
        string propertyName,
        string provider)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt64(out var value))
            return value;
        throw new InvalidOperationException(
            $"{provider} devolvió un valor no válido para {propertyName}.");
    }

    private static long? GetOptionalInt64(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind == JsonValueKind.Null)
            return null;
        if (property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt64(out var value))
            return value;
        throw new InvalidOperationException(
            $"La respuesta de la API tiene un valor no válido para {propertyName}.");
    }

    private static bool? GetOptionalBoolean(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind == JsonValueKind.Null)
            return null;
        if (property.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return property.GetBoolean();
        throw new InvalidOperationException(
            $"La respuesta de la API tiene un valor no válido para {propertyName}.");
    }

    private static DateTimeOffset? GetOptionalDateTimeOffset(
        JsonElement element,
        string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind == JsonValueKind.Null)
            return null;
        if (property.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(
                property.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var value))
            return value;
        throw new InvalidOperationException(
            $"La respuesta de la API tiene una fecha no válida para {propertyName}.");
    }

    private static DateTimeOffset? GetOptionalUnixDateTimeOffset(
        JsonElement element,
        string propertyName)
    {
        var timestamp = GetOptionalInt64(element, propertyName);
        if (timestamp is null)
            return null;
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(timestamp.Value);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidOperationException(
                $"La respuesta de la API tiene una fecha no válida para {propertyName}.", ex);
        }
    }

    private static bool IsSpanishVoice(JsonElement voice)
    {
        if (voice.TryGetProperty("labels", out var labels) &&
            labels.ValueKind == JsonValueKind.Object &&
            IsSpanishLanguage(GetString(labels, "language")))
            return true;

        if (voice.TryGetProperty("verified_languages", out var verifiedLanguages) &&
            verifiedLanguages.ValueKind == JsonValueKind.Array &&
            verifiedLanguages.EnumerateArray().Any(language =>
                IsSpanishLanguage(GetString(language, "language"))))
            return true;

        return voice.TryGetProperty("fine_tuning", out var fineTuning) &&
            IsSpanishLanguage(GetString(fineTuning, "language"));
    }

    private static bool IsSpanishLanguage(string language)
    {
        var value = language.Trim();
        return value.Equals("es", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("es-", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("es_", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("spanish", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("español", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsQuotaExhaustion(
        string provider,
        HttpStatusCode statusCode,
        string details)
    {
        if (statusCode == HttpStatusCode.PaymentRequired && provider == "TTS.Monster")
            return true;

        var message = details.ToLowerInvariant();
        if (message.Contains("rate limit") ||
            message.Contains("too many requests") ||
            message.Contains("requests per second"))
            return false;

        return message.Contains("quota_exceeded") ||
            message.Contains("quota exceeded") ||
            message.Contains("character quota") ||
            message.Contains("character limit exceeded") ||
            message.Contains("insufficient credits") ||
            message.Contains("not enough credits") ||
            message.Contains("don't have enough credits") ||
            message.Contains("credits exhausted") ||
            message.Contains("insufficient balance") ||
            message.Contains("credit balance is insufficient") ||
            message.Contains("out of credits") ||
            message.Contains("credit limit exceeded") ||
            message.Contains("monthly limit exceeded") ||
            message.Contains("free tier limit reached");
    }

    private static void AddMonsterVoices(
        JsonElement root,
        string propertyName,
        IDictionary<string, CloudTtsVoiceOption> voices)
    {
        if (!root.TryGetProperty(propertyName, out var items) ||
            items.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in items.EnumerateArray())
        {
            var id = GetString(item, "voice_id");
            var name = GetString(item, "name");
            var metadata = GetString(item, "metadata");
            var language = GetString(item, "language");
            if (language.Length == 0 && metadata.Length > 0)
                language = metadata.Split('|')[0];
            if (!IsSpanishLanguage(language))
                continue;
            if (name.Length > 0 && metadata.Length > 0)
                name = $"{name} ({metadata})";
            if (id.Length > 0 && name.Length > 0)
                voices[id] = new CloudTtsVoiceOption(id, name);
        }
    }
}
