using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LwcRavens;

internal static class RaidCards
{
    internal sealed class Card
    {
        public Card(string title, string realm, int color, string? image, string heading, string phase, string subject, bool death = false)
            => (Title, Realm, Color, Image, Heading, Phase, Subject, Death) = (title, realm, color, image, heading, phase, subject, death);

        public string Title { get; }
        public string Realm { get; }
        public int Color { get; }
        public string? Image { get; }
        public string Heading { get; }
        public string Phase { get; }
        public string Subject { get; }
        public bool Death { get; }
        internal bool BossDefeat { get; set; }
        internal bool SinglePost { get; set; }
        internal byte[]? Panel { get; set; }
        internal string? PanelFile { get; set; }
        internal string? Exchange { get; set; }
    }

    [ThreadStatic] internal static Card? Current;
    private static readonly Dictionary<string, byte[]> Artwork = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, (byte[] Image, string Fallback, DateTime QueuedAt)> Panels = new();
    private const string Tombstone = "lwc-raid-tombstone.png";
    private const string ResourcePrefix = "LwcRavens.RaidCards.";
    private const string AttachmentPrefix = "attachment://lwc-raid-";
    private const int MaxRetries = 3;
    private static MethodInfo? dispatchReport;
    private static FieldInfo? connectorClient;
    private static Action<string>? logWarning;
    private static string? portraitDirectory;
    private static bool rendererFailed;
    public static bool HasTombstone => Artwork.ContainsKey(Tombstone);

    public static void Hook(Harmony harmony, Assembly connector, string artDirectory, bool illustrated, Action<string> warn)
    {
        var assets = typeof(RaidCards).Assembly;
        foreach (string resourceName in assets.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(ResourcePrefix + "lwc-raid-", StringComparison.Ordinal) ||
                !resourceName.EndsWith(".png", StringComparison.Ordinal)) continue;
            using var resource = assets.GetManifestResourceStream(resourceName);
            if (resource == null) continue;
            using var image = new MemoryStream();
            resource.CopyTo(image);
            Artwork[resourceName.Substring(ResourcePrefix.Length)] = image.ToArray();
        }

        string tombstone = Path.Combine(artDirectory, Tombstone);
        try
        {
            var info = new FileInfo(tombstone);
            if (info.Exists && info.Length is > 0 and <= 4 * 1024 * 1024)
                Artwork[Tombstone] = File.ReadAllBytes(tombstone);
        }
        catch (IOException) { warn("The player tombstone image could not be loaded."); }
        catch (UnauthorizedAccessException) { warn("The player tombstone image could not be loaded."); }
        portraitDirectory = illustrated && Directory.Exists(artDirectory) ? artDirectory : null;

        var api = connector.GetType("DiscordConnector.DiscordApi", true)!;
        var webhook = connector.GetType("DiscordConnector.WebhookEntry", true)!;
        var dispatch = AccessTools.Method(api, "DispatchRequest", new[] { webhook, typeof(string) })
            ?? throw new MissingMethodException(api.FullName, "DispatchRequest");
        var send = AccessTools.Method(api, "SendAsync", new[] { typeof(string), typeof(string), typeof(string) })
            ?? throw new MissingMethodException(api.FullName, "SendAsync");
        connectorClient = AccessTools.Field(api, "s_httpClient")
            ?? throw new MissingFieldException(api.FullName, "s_httpClient");
        logWarning = warn;
        dispatchReport = dispatch;

        // The Connector still queues and flushes these tasks by webhook. Leave its async state machine intact.
        harmony.Patch(send, prefix: new HarmonyMethod(typeof(RaidCards), nameof(SendAttachment)));
        harmony.Patch(dispatch, prefix: new HarmonyMethod(typeof(RaidCards), nameof(QueueCard)));
    }

    public static Card For(RavenObservation raid, string realm, string? gameTitle = null)
    {
        string name = raid.Subject switch
        {
            "foresttrolls" => "The Ground Is Shaking",
            "army_bonemass" => "A Foul Smell from the Swamp",
            "" => "Valheim raid",
            _ => RaidLines.Title(raid.Subject)
        };
        if (!string.IsNullOrWhiteSpace(gameTitle)) name = RavenObservation.Clean(gameTitle, 120);
        else if (raid.Route == "EventStop" && raid.Subject == "foresttrolls") name = "The shaking begins to fade";
        (string phase, int color) = raid.Route switch
        {
            "EventStart" => ("Raid started", 0xBB563B),
            "EventPaused" => ("Raid paused", 0xB38B45),
            "EventResumed" => ("Raid resumed", 0xBB563B),
            _ => ("Raid ended", 0x82594B)
        };
        string file = raid.Subject switch
        {
            "foresttrolls" => "lwc-raid-troll.png",
            "army_bonemass" => "lwc-raid-draugr.png",
            _ => "lwc-raid-" + raid.Subject.ToLowerInvariant() + ".png"
        };
        if (!Artwork.ContainsKey(file)) file = "lwc-raid-watch.png";
        return new Card(RaidLines.Icon(raid.Subject) + " " + phase + " · " + name, RavenObservation.Clean(realm, 100), color,
            Artwork.ContainsKey(file) ? file : null, name, phase, raid.Subject);
    }

    public static Card? ForDeath(RavenObservation death, string realm)
    {
        if (!HasTombstone || string.IsNullOrWhiteSpace(death.Subject)) return null;
        string name = RavenObservation.Clean(death.Subject, 80);
        if (name.Length == 0) return null;
        return new Card(Voice.MarkDeath(Voice.Escape(name, 80) + " fell"), RavenObservation.Clean(realm, 100), 0xAC747D,
            Tombstone, name + " fell", Voice.MarkDeath("Player death"), death.Route, true);
    }

    internal static Card ForBoss(RavenBossSignals.Boss boss, string realm, bool firstDefeat, bool repeat = false)
    {
        string phase = firstDefeat ? "First realm defeat" : repeat ? "Encounter started again" : "Encounter started";
        string heading = firstDefeat ? $"{boss.Name} slain" : boss.Name;
        string icon = firstDefeat ? "🏆" : "⚔️";
        string subject = boss.Prefab switch
        {
            "Eikthyr" => "army_eikthyr",
            "gd_king" => "army_theelder",
            "Bonemass" => "army_bonemass",
            "Dragon" => "army_moder",
            "GoblinKing" => "army_goblin",
            "SeekerQueen" => "army_seekers",
            "Fader" => "army_charred",
            "FrozenKing" => "army_jotuns",
            _ => ""
        };
        string image = "lwc-raid-boss-" + boss.Prefab.ToLowerInvariant() + ".png";
        if (!Artwork.ContainsKey(image)) image = "lwc-raid-watch.png";
        return new Card($"{icon} {heading} · {phase}", RavenObservation.Clean(realm, 100), firstDefeat ? 0xE2B76D : boss.Color,
            Artwork.ContainsKey(image) ? image : null, heading, phase, subject)
            { SinglePost = true, BossDefeat = firstDefeat };
    }

    public static bool TryIllustrate(Card? card, string? exchange)
    {
        if (card?.Image == null || portraitDirectory == null || rendererFailed ||
            !Artwork.TryGetValue(card.Image, out var art)) return false;
        try
        {
            var picture = EventCardArt.Render(card, art, portraitDirectory, exchange);
            if (picture == null) return false;
            card.Panel = picture;
            card.PanelFile = "lwc-raid-panel-" + Guid.NewGuid().ToString("N") + ".png";
            card.Exchange = exchange;
            return true;
        }
        catch (Exception error)
        {
            if (!rendererFailed)
                logWarning?.Invoke($"Illustrated event cards are unavailable ({error.GetBaseException().GetType().Name}). Using native cards.");
            rendererFailed = true;
            return false;
        }
    }

    private static bool QueueCard(object __0, string __1)
    {
        if (Current is not { } card || string.IsNullOrEmpty(__1)) return true;
        Current = null;
        try
        {
            if (card.Panel == null) TryIllustrate(card, card.Exchange);
            if (card.SinglePost && card.Panel != null)
                card.PanelFile = "lwc-raid-panel-" + Guid.NewGuid().ToString("N") + ".png";
            string payload = BuildPayload(__1, card);
            if (card.PanelFile is { } name && card.Panel is { } image)
            {
                var now = DateTime.UtcNow;
                foreach (var item in Panels)
                    if (now - item.Value.QueuedAt > TimeSpan.FromMinutes(10)) Panels.TryRemove(item.Key, out _);
                Panels[name] = (image, BuildPayload(__1, card, true), now);
            }
            dispatchReport!.Invoke(null, new[] { __0, payload });
            return !card.SinglePost;
        }
        catch (Exception error)
        {
            if (card.PanelFile is { } name) Panels.TryRemove(name, out _);
            logWarning?.Invoke($"Could not queue the raid card ({error.GetBaseException().GetType().Name}).");
            return true;
        }
        finally { Current = card; }
    }

    internal static string BuildPayload(string original, Card card, bool fallback = false)
    {
        var source = JObject.Parse(original);
        string? panel = fallback ? null : card.PanelFile;
        var embed = new JObject { ["color"] = card.Color };
        var payload = new JObject { ["embeds"] = new JArray(embed) };
        foreach (string key in new[] { "username", "avatar_url", "allowed_mentions" })
            if (source[key] is { } value) payload[key] = value.DeepClone();
        if (panel != null)
        {
            embed["image"] = new JObject { ["url"] = "attachment://" + panel };
            string alt = card.Phase + " · " + card.Heading + " · " + card.Realm;
            if (card.Exchange != null) alt += "\n" + card.Exchange.Replace("**", "").Replace("__", "").Replace("*", "");
            payload["attachments"] = new JArray(new JObject { ["id"] = 0, ["filename"] = panel,
                ["description"] = RavenObservation.Clean(alt, 1000) });
            return payload.ToString(Formatting.None);
        }
        embed["title"] = card.Title;
        if (card.Realm.Length != 0)
            embed["footer"] = new JObject { ["text"] = card.Realm };
        if ((fallback || card.SinglePost) && card.Exchange is { } exchange) embed["description"] = exchange;
        if (!fallback && card.Image != null)
        {
            embed["thumbnail"] = new JObject { ["url"] = "attachment://" + card.Image };
            payload["attachments"] = new JArray(new JObject { ["id"] = 0, ["filename"] = card.Image });
        }
        return payload.ToString(Formatting.None);
    }

    private static bool SendAttachment(string __0, string __1, string __2, ref Task __result)
    {
        if (string.IsNullOrEmpty(__1) || __1.IndexOf(AttachmentPrefix, StringComparison.Ordinal) < 0) return true;
        string? filename;
        try
        {
            var payload = JObject.Parse(__1);
            filename = payload["attachments"] is JArray { Count: 1 } files && files[0] is JObject file
                ? (string?)file["filename"] : null;
        }
        catch (JsonException) { return true; }
        if (filename == null || connectorClient?.GetValue(null) is not HttpClient client) return true;
        if (Panels.TryRemove(filename, out var panel))
            __result = PostImage(client, __0, __1, __2, filename, panel.Image, panel.Fallback);
        else if (Artwork.TryGetValue(filename, out var image))
            __result = PostImage(client, __0, __1, __2, filename, image);
        else return true;
        return false;
    }

    private static async Task PostImage(HttpClient client, string url, string json, string requestId, string filename, byte[] image, string? fallback = null)
    {
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var multipart = new MultipartFormDataContent();
                multipart.Add(new StringContent(json, Encoding.UTF8, "application/json"), "payload_json");
                var attachment = new ByteArrayContent(image);
                attachment.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                multipart.Add(attachment, "files[0]", filename);

                using var response = await client.PostAsync(url, multipart).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return;
                if (fallback != null && (int)response.StatusCode is 400 or 413 or 415)
                {
                    using var body = new StringContent(fallback, Encoding.UTF8, "application/json");
                    using var result = await client.PostAsync(url, body).ConfigureAwait(false);
                    if (result.IsSuccessStatusCode) return;
                }
                if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxRetries)
                {
                    double seconds = await RetryAfterSeconds(response).ConfigureAwait(false);
                    if (seconds <= 30)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.25, seconds))).ConfigureAwait(false);
                        continue;
                    }
                }
                logWarning?.Invoke($"Raid card {requestId} was not delivered. Discord returned HTTP {(int)response.StatusCode}.");
                return;
            }
        }
        catch (HttpRequestException)
        {
            logWarning?.Invoke($"Raid card {requestId} could not reach Discord.");
        }
        catch (OperationCanceledException)
        {
            logWarning?.Invoke($"Raid card {requestId} timed out.");
        }
    }

    private static async Task<double> RetryAfterSeconds(HttpResponseMessage response)
    {
        double seconds;
        if (response.Headers.TryGetValues("Retry-After", out var values))
            foreach (string value in values)
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds >= 0)
                    return seconds;

        if (response.Headers.RetryAfter?.Date is { } retryAt)
            return Math.Max(0, (retryAt - DateTimeOffset.UtcNow).TotalSeconds);

        if (response.Content == null) return 1;
        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        try
        {
            if (JObject.Parse(body)["retry_after"] is not JValue retry) return 1;
            string value = retry.ToString(CultureInfo.InvariantCulture);
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds >= 0
                ? seconds : 1;
        }
        catch (JsonException) { return 1; }
    }
}
