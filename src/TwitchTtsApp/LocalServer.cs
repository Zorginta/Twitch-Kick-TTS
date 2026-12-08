using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TwitchTtsApp;

public sealed class LocalServer
{
    private readonly AppConfig config;
    private readonly TtsQueue queue;
    private readonly Func<string, string, Task> simulate;
    private WebApplication? host;

    public LocalServer(AppConfig config, TtsQueue queue,
        Func<string, string, Task> simulate)
    {
        this.config = config;
        this.queue = queue;
        this.simulate = simulate;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (host is not null)
            return;

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(config.Port));
        var app = builder.Build();

        app.MapGet("/", () => Results.Text(Html, "text/html"));
        app.MapGet("/api/status", () => Results.Json(new
        {
            config.TwitchChannel,
            config.Port,
            queue.Current,
            QueueLength = queue.Items.Count
        }));
        app.MapGet("/api/config", () => Results.Json(config));
        app.MapPost("/api/config", async (HttpRequest request) =>
        {
            JsonObject? incoming;
            try
            {
                incoming = await JsonNode.ParseAsync(
                    request.Body,
                    cancellationToken: request.HttpContext.RequestAborted) as JsonObject;
            }
            catch (JsonException)
            {
                return Results.BadRequest("JSON inválido.");
            }

            if (incoming is null)
                return Results.BadRequest("Se esperaba un objeto JSON.");

            AppConfig merged;
            try
            {
                merged = MergeConfig(config, incoming);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Configuración inválida.");
            }

            if (merged.Port is < 1024 or > 65535)
                return Results.BadRequest("Puerto fuera de rango.");
            CopyConfig(merged, config);
            config.Save();
            return Results.Ok();
        });
        app.MapPost("/api/aws", (AppConfig.AwsSecret input) =>
        {
            // Solo se actualiza lo que realmente se envió; un campo vacío no borra la clave guardada.
            if (string.IsNullOrWhiteSpace(input.AccessKeyId) &&
                string.IsNullOrWhiteSpace(input.SecretAccessKey))
                return Results.Ok();

            var stored = SecretProtector.Load();
            if (!string.IsNullOrWhiteSpace(input.AccessKeyId))
                stored.AccessKeyId = input.AccessKeyId;
            if (!string.IsNullOrWhiteSpace(input.SecretAccessKey))
                stored.SecretAccessKey = input.SecretAccessKey;
            SecretProtector.Save(stored);
            return Results.Ok();
        });
        app.MapPost("/api/simulate", async (HttpRequest request) =>
        {
            var body = await JsonSerializer.DeserializeAsync<Simulation>(
                request.Body, cancellationToken: request.HttpContext.RequestAborted);
            if (body is null || string.IsNullOrWhiteSpace(body.Text))
                return Results.BadRequest("Texto vacío.");
            await simulate(body.User ?? "simulador", body.Text);
            return Results.Ok();
        });
        app.MapGet("/api/queue", () => Results.Json(queue.Items));
        app.MapPost("/api/queue/skip", () => { queue.Skip(); return Results.Ok(); });
        app.MapPost("/api/queue/clear", () => { queue.Clear(); return Results.Ok(); });
        app.MapPost("/api/queue/pause", () => { queue.TogglePause(); return Results.Ok(); });
        app.MapGet("/tts/latest", () =>
        {
            var path = queue.Current?.AudioPath;
            return path is null
                ? Results.NotFound()
                : Results.File(path, Path.GetExtension(path).Equals(
                    ".wav", StringComparison.OrdinalIgnoreCase) ? "audio/wav" : "audio/mpeg");
        });

        try
        {
            await app.StartAsync(cancellationToken);
            host = app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public async Task StopAsync()
    {
        var currentHost = host;
        host = null;
        if (currentHost is null)
            return;

        try
        {
            await currentHost.StopAsync();
        }
        finally
        {
            await currentHost.DisposeAsync();
        }
    }

    private sealed record Simulation(string? User, string Text);

    // Parte de la configuracion actual y le aplica solo las propiedades que llegaron en el JSON.
    // Lo que no se envia conserva su valor actual (no vuelve al valor por defecto de la clase).
    private static AppConfig MergeConfig(AppConfig current, JsonObject incoming)
    {
        var merged = JsonSerializer.SerializeToNode(current) as JsonObject ?? new JsonObject();
        foreach (var property in incoming)
        {
            var key = merged
                .Select(existing => existing.Key)
                .FirstOrDefault(existing =>
                    existing.Equals(property.Key, StringComparison.OrdinalIgnoreCase))
                ?? property.Key;
            merged[key] = property.Value?.DeepClone();
        }

        return merged.Deserialize<AppConfig>(
                   new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
               ?? throw new JsonException("Configuración vacía.");
    }

    private static void CopyConfig(AppConfig source, AppConfig target)
    {
        target.TwitchChannel = source.TwitchChannel;
        target.TwitchClientId = source.TwitchClientId;
        target.TwitchChannelPointsEnabled = source.TwitchChannelPointsEnabled;
        target.TwitchTtsRewardId = source.TwitchTtsRewardId;
        target.TwitchTtsRewardTitle = source.TwitchTtsRewardTitle;
        target.TwitchTtsRewardCost = source.TwitchTtsRewardCost;
        target.TwitchTtsRewardCooldownMode = source.TwitchTtsRewardCooldownMode;
        target.TwitchTtsRewardCooldownSeconds = source.TwitchTtsRewardCooldownSeconds;
        target.Command = source.Command;
        target.CooldownSeconds = source.CooldownSeconds;
        target.MaxCharacters = source.MaxCharacters;
        target.CharacterLimitPerMonth = source.CharacterLimitPerMonth;
        target.AwsRegion = source.AwsRegion;
        target.VoiceId = source.VoiceId;
        target.Engine = source.Engine;
        target.VolumePercent = source.VolumePercent;
        target.AudioOutputDeviceNumber = source.AudioOutputDeviceNumber;
        target.AudioOutputDeviceName = source.AudioOutputDeviceName;
        target.LocalPlayback = source.LocalPlayback;
        target.ObsSource = source.ObsSource;
        target.Port = source.Port;
        target.BlockedWords = source.BlockedWords;
        target.BlockedUsers = source.BlockedUsers;
        target.IgnoredBots = source.IgnoredBots;
    }

    private const string Html = """
<!doctype html><html lang="es"><head><meta charset="utf-8">
<title>Now Playing TTS</title>
<style>body{font-family:system-ui;margin:0;background:#111827;color:#e5e7eb}main{max-width:900px;margin:auto;padding:24px}section{background:#1f2937;border-radius:12px;padding:16px;margin-bottom:16px}label{display:block;margin:8px 0 4px}input,select{width:100%;padding:8px;box-sizing:border-box}.grid{display:grid;grid-template-columns:1fr 1fr;gap:12px}button{padding:8px 12px;margin:4px 4px 4px 0}</style>
</head><body><main><h1>Now Playing TTS</h1>
<section><h2>Twitch</h2><label>Canal<input id="channel"></label><label>Comando<input id="command" value="!tts"></label><label>Cooldown (segundos)<input id="cooldown" type="number"></label></section>
<section><h2>Amazon Polly</h2><div class="grid"><label>Access key ID<input id="accessKey"></label><label>Secret access key<input id="secretKey" type="password"></label></div><label>Región<input id="region" value="us-east-1"></label><label>Voz<input id="voice" value="Mia"></label><label>Motor<select id="engine"><option>standard</option><option>neural</option></select></label></section>
<section><h2>Reglas y cola</h2><label>Largo máximo<input id="maxCharacters" type="number" value="200"></label><label>Palabras prohibidas (coma)<input id="blockedWords"></label><label>Usuarios bloqueados (coma)<input id="blockedUsers"></label><button onclick="save()">Guardar</button><button onclick="simulate()">Simular</button><button onclick="skip()">Saltar</button><button onclick="pause()">Pausar</button><button onclick="clearQueue()">Limpiar cola</button></section>
<section><h2>Estado</h2><pre id="status"></pre></section><audio id="obsAudio" autoplay></audio></main>
<script>
async function load(){const c=await(await fetch('/api/config')).json();channel.value=c.twitchChannel||'';command.value=c.command||'!tts';cooldown.value=c.cooldownSeconds||20;region.value=c.awsRegion||'us-east-1';voice.value=c.voiceId||'Mia';const e=c.engine||'standard';if(![...engine.options].some(o=>o.value===e))engine.add(new Option(e,e));engine.value=e;maxCharacters.value=c.maxCharacters||200;blockedWords.value=(c.blockedWords||[]).join(',');blockedUsers.value=(c.blockedUsers||[]).join(',');refresh()}
async function save(){const c={TwitchChannel:channel.value,Command:command.value,CooldownSeconds:+cooldown.value,AwsRegion:region.value,VoiceId:voice.value,Engine:engine.value,MaxCharacters:+maxCharacters.value,BlockedWords:blockedWords.value.split(',').map(x=>x.trim()).filter(Boolean),BlockedUsers:blockedUsers.value.split(',').map(x=>x.trim()).filter(Boolean)};const r=await fetch('/api/config',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(c)});if(!r.ok){alert('Error: '+await r.text());return}if(accessKey.value||secretKey.value){await fetch('/api/aws',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({AccessKeyId:accessKey.value,SecretAccessKey:secretKey.value})})}alert('Guardado')}
async function simulate(){await fetch('/api/simulate',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({User:'simulador',Text:'Hola, esta es una prueba'})})}
async function skip(){await fetch('/api/queue/skip',{method:'POST'})}async function pause(){await fetch('/api/queue/pause',{method:'POST'})}async function clearQueue(){await fetch('/api/queue/clear',{method:'POST'})}
async function refresh(){const s=await(await fetch('/api/status')).json();status.textContent=JSON.stringify(s,null,2)}
setInterval(()=>{obsAudio.src='/tts/latest?t='+Date.now();obsAudio.play().catch(()=>{});refresh()},3000);load();
</script></body></html>
""";
}
