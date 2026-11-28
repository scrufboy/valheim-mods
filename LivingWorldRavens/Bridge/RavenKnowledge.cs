using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LwcRavens;

internal sealed class RavenKnowledge : IDisposable
{
    private const string Announcements = "https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/" +
        "?appid=892970&count=70&maxlength=4800&feeds=steam_community_announcements";
    private const string CorrectionsFile = "RavenCorrections.md";
    private const string MechanicsFile = "ValheimMechanics.json";
    private const int GuideLimit = 48 * 1024;
    private static readonly Regex Markup = new(@"\[/?[a-z]{1,12}(?:=[^\]\r\n]{0,256})?\]|<[^>\r\n]{1,256}>", RegexOptions.IgnoreCase);
    private static readonly Regex Sentences = new(@"(?<=[.!?])\s+|[\r\n]+");
    private static readonly Regex Words = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);

    private sealed class Topic
    {
        public Topic(string name, string[] terms, string note)
        {
            (Name, Terms, Note) = (name, terms, note);
            Matchers = terms.Select(SearchPattern).OfType<Regex>().ToArray();
        }
        public string Name { get; }
        public string[] Terms { get; }
        public string Note { get; }
        private Regex[] Matchers { get; }
        public bool Matches(string text) => Matchers.Any(pattern => pattern.IsMatch(text));
    }

    internal sealed class SourceNote
    {
        public string Topic { get; set; } = "";
        public string Title { get; set; } = "";
        public string Excerpt { get; set; } = "";
        public string Source { get; set; } = "";
        public DateTimeOffset PublishedAt { get; set; }
    }

    private sealed class Creature
    {
        public string Prefab { get; set; } = "";
        public string Name { get; set; } = "";
        public string? ValheimVersion { get; set; }
        public string Ai { get; set; } = "";
        public string Faction { get; set; } = "";
        public bool Boss { get; set; }
        public bool Flies { get; set; }
        public bool Tameable { get; set; }
        public float? BaseHealth { get; set; }
        public string[]? Defenses { get; set; }
    }

    private readonly Topic[] topics;
    private readonly Topic[] eventCues;
    private readonly JObject mechanics;
    private readonly string cachePath;
    private readonly string atlasPath;
    private readonly string referenceDirectory;
    private readonly string correctionsPath;
    private readonly bool fetchNews;
    private readonly Action<string> warn;
    private readonly CancellationTokenSource stop = new();
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 1024 * 1024
    };
    private SourceNote[] notes = Array.Empty<SourceNote>();
    private Creature[] atlas = Array.Empty<Creature>();
    private Dictionary<string, string> equipmentAtlas = new(StringComparer.OrdinalIgnoreCase);
    private RavenLoot loot = new();
    private Topic[] corrections;
    private readonly Topic[] bossPlaybook;
    private (DateTime Modified, long Length)? correctionsVersion;
    private bool warnedCorrections;
    private Task<SourceNote[]>? refresh;
    private DateTimeOffset nextRefresh;

    public RavenKnowledge(string directory, bool fetchNews, string extraTopics, Action<string> warn)
    {
        this.fetchNews = fetchNews;
        this.warn = warn;
        referenceDirectory = directory;
        cachePath = Path.Combine(directory, "official-notes.json");
        atlasPath = Path.Combine(directory, "vanilla-creatures.json");
        correctionsPath = Path.Combine(directory, CorrectionsFile);
        corrections = ParseGuide(ReadGuide(directory, CorrectionsFile, warn)).ToArray();
        eventCues = ParseGuide(ReadGuide(directory, "RavenEventCues.md", warn)).ToArray();
        bossPlaybook = ParseGuide(ReadGuide(directory, "ValheimBossPlaybook.md", warn)).ToArray();
        mechanics = ReadMechanics(Path.Combine(directory, MechanicsFile), warn);
        VoiceGuide = ReadGuide(directory, "RavenVoices.md", warn);
        var localTopics = new[] { "ValheimRaidRules.md", "ValheimSpawnRules.md", "ValheimLore.md", "VanillaCreatures.md", "ValheimTips.md",
            "ValheimProgression.md", "ValheimCompendium.md" }
            .SelectMany(name => ParseGuide(ReadGuide(directory, name, warn), name == "ValheimSpawnRules.md" ? 120 : 60)).ToList();
        foreach (string candidate in extraTopics.Split(';').Take(20))
        {
            string name = RavenObservation.Clean(candidate, 64);
            if (name.Length > 1 && localTopics.All(topic => !topic.Terms.Contains(name, StringComparer.OrdinalIgnoreCase)))
                localTopics.Add(new Topic(name, new[] { name }, ""));
        }
        topics = localTopics.ToArray();
        LoadCache();
        LoadAtlas();
    }

    public string VoiceGuide { get; }

    private static JObject ReadMechanics(string path, Action<string> warn)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new JObject();
            if (info.Length > GuideLimit) throw new InvalidDataException();
            return JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            warn("Ravens could not read the optional Valheim mechanics lookup.");
            return new JObject();
        }
    }

    public string[] FindMechanics(RavenObservation observation)
    {
        var equipment = mechanics["equipment"] as JObject;
        var raids = mechanics["raids"] as JObject;
        IEnumerable<string> held = observation.Equipment != null
            ? observation.PrefabMechanics ?? Array.Empty<string>()
            : observation.Gear.Select(name => equipment?.GetValue(name, StringComparison.OrdinalIgnoreCase))
                .OfType<JValue>().Select(value => value.Value).OfType<string>().Distinct().Take(2);
        var registered = observation.Gear.Where(equipmentAtlas.ContainsKey).Select(name => equipmentAtlas[name]);
        var raid = observation.IsRaid ? raids?.GetValue(observation.Subject, StringComparison.OrdinalIgnoreCase) as JArray : null;
        return held.Concat(registered).Distinct(StringComparer.OrdinalIgnoreCase).Take(4)
            .Concat(raid?.OfType<JValue>().Select(value => value.Value).OfType<string>().Take(2)
                ?? Enumerable.Empty<string>())
            .Select(fact => RavenObservation.Clean(fact, 220)).Where(fact => fact.Length > 0).ToArray();
    }

    public string FindEventCue(string route) =>
        eventCues.FirstOrDefault(topic => topic.Terms.Contains(route, StringComparer.OrdinalIgnoreCase))?.Note ?? "";

    public string[] FindBossPlaybook(RavenObservation observation) =>
        bossPlaybook.Where(topic => topic.Terms.Contains(observation.Route, StringComparer.OrdinalIgnoreCase) ||
            (observation.Boss != null && topic.Terms.Contains(observation.Boss, StringComparer.OrdinalIgnoreCase)))
            .Select(topic => topic.Note).Take(2).ToArray();

    public string[] FindCorrections(RavenObservation observation)
    {
        RefreshCorrections();
        bool Matches(Topic topic, string term) => topic.Terms.Contains(term, StringComparer.OrdinalIgnoreCase);
        return corrections.Where(topic => Matches(topic, "Always")).Take(1)
            .Concat(corrections.Where(topic => !Matches(topic, "Always") &&
                (Matches(topic, observation.Route) ||
                    (observation.IsRaid && (Matches(topic, "Raid") || Matches(topic, observation.Subject)))))
                .Take(3))
            .Select(topic => topic.Note).Where(note => note.Length != 0).ToArray();
    }

    private void RefreshCorrections()
    {
        try
        {
            var info = new FileInfo(correctionsPath);
            if (!info.Exists) return;
            var version = (info.LastWriteTimeUtc, info.Length);
            if (version == correctionsVersion) return;
            if (info.Length > GuideLimit) throw new InvalidDataException();
            corrections = ParseGuide(File.ReadAllText(correctionsPath, Encoding.UTF8)).ToArray();
            correctionsVersion = version;
            warnedCorrections = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!warnedCorrections) warn("Ravens could not reload the corrections file. Using the last readable notes.");
            warnedCorrections = true;
        }
    }

    public string FindLore(string subject)
    {
        var related = FindTopics(subject).Take(3).ToArray();
        var guides = related.Where(topic => topic.Note.Length > 0).Select(topic => topic.Name + " — " + topic.Note);
        var aliases = related.SelectMany(topic => topic.Terms).Append(subject).Select(Compact).ToHashSet();
        var local = atlas.Where(entry => aliases.Contains(Compact(entry.Name)) || aliases.Contains(Compact(entry.Prefab)))
            .Take(2).Select(DescribeCreature);
        return string.Join("\n", guides.Concat(local));
    }

    private static string DescribeCreature(Creature entry)
    {
        if (entry.Ai is "Fish" or "Leviathan")
            return $"Registered aquatic prefab — {entry.Name}; component {entry.Ai}.";
        return $"Registered vanilla creature — {entry.Name}; faction {entry.Faction}; " +
            $"boss {entry.Boss}; prefab flying flag {entry.Flies}; tameable {entry.Tameable}." +
            (entry.BaseHealth is > 0 ? $" Prefab base health: {entry.BaseHealth.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}." : "") +
            (entry.Defenses is { Length: > 0 } defenses ? $" Base damage modifiers: {string.Join(", ", defenses)}." : "");
    }

    public string[] FindRaidLoot(string raidId) => loot.PossibleRaidDrops(raidId);

    public string FindEventLore(string primary, RavenObservation current, IReadOnlyList<RavenObservation> memories)
    {
        var keys = new[] { primary, current.Boss, current.Creature, current.Biome, current.Route }
            .Concat(memories.Select(memory => memory.Creature))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key!)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var excerpts = keys.Select(FindLore).Where(text => text.Length > 0).Distinct().Take(2);
        return string.Join("\n", excerpts.Select(text => text.Length > 900 ? RavenObservation.Clean(text, 900) : text));
    }

    public SourceNote[] FindSources(string subject)
    {
        var names = FindTopics(subject).Select(topic => topic.Name).Append(subject).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return notes.Where(note => names.Contains(note.Topic)).OrderByDescending(note => note.PublishedAt)
            .GroupBy(note => note.Source).Select(group => group.First()).Take(2).ToArray();
    }

    private IEnumerable<Topic> FindTopics(string key) => topics.Where(topic => topic.Terms.Contains(key, StringComparer.OrdinalIgnoreCase));

    private static string Compact(string text) => string.Concat(Words.Matches(text).Cast<Match>().Select(word => word.Value)).ToUpperInvariant();

    public void LoadAtlas()
    {
        string gameVersion = global::Version.GetVersionString(false);
        loot = RavenLoot.Read(referenceDirectory, gameVersion, warn);
        equipmentAtlas = VanillaEquipment.Read(referenceDirectory, gameVersion, warn);
        try
        {
            var info = new FileInfo(atlasPath);
            if (!info.Exists || info.Length > 512 * 1024) return;
            var current = JsonConvert.DeserializeObject<Creature[]>(File.ReadAllText(atlasPath));
            if (current != null) atlas = current.Where(entry => entry?.Prefab?.Length > 0 && entry.Name?.Length > 0 &&
                (entry.ValheimVersion == null || entry.ValheimVersion == gameVersion)).Take(512).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            warn("Ravens could not read the local creature atlas. The written guide is still available.");
        }
    }

    public void Tick(DateTimeOffset now)
    {
        if (!fetchNews) return;
        if (refresh != null)
        {
            if (!refresh.IsCompleted) return;
            try
            {
                // Keep older findings when they fall off the public feed.
                var merged = refresh.GetAwaiter().GetResult().Concat(notes)
                    .GroupBy(note => (note.Topic, note.Source)).Select(group => group.First())
                    .GroupBy(note => note.Topic).SelectMany(group => group.OrderByDescending(note => note.PublishedAt).Take(3)).Take(240)
                    .ToArray();
                Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
                RavenFiles.Write(cachePath, JsonConvert.SerializeObject(merged, Formatting.Indented));
                notes = merged;
                nextRefresh = now + RefreshInterval;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException
                or IOException or UnauthorizedAccessException or ArgumentException)
            {
                warn("Raven research could not refresh the Valheim announcements. Existing notes are still available.");
                nextRefresh = now.AddMinutes(30);
            }
            refresh = null;
        }
        if (now >= nextRefresh) refresh = Fetch();
    }

    private async Task<SourceNote[]> Fetch()
    {
        using var response = await http.GetAsync(Announcements, stop.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var data = JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        if (data["appnews"]?["newsitems"] is not JArray items) throw new JsonException("Valheim announcement feed is missing.");

        var result = new List<SourceNote>();
        foreach (var article in items.OfType<JObject>().Take(70))
        {
            string? number = (string?)article["gid"];
            long? date = (long?)article["date"];
            if ((string?)article["feedname"] != "steam_community_announcements" || date == null ||
                number == null || !ulong.TryParse(number, out _)) continue;
            string title = RavenObservation.Clean((string?)article["title"], 120);
            string plain = Markup.Replace(WebUtility.HtmlDecode((string?)article["contents"] ?? ""), " ");
            string[] sentences = Sentences.Split(plain).Where(line => line.Length >= 16).ToArray();
            foreach (var topic in topics)
            {
                string? match = sentences.FirstOrDefault(topic.Matches);
                if (match == null && !topic.Matches(title)) continue;

                result.Add(new SourceNote
                {
                    Topic = topic.Name,
                    Title = title,
                    Excerpt = Excerpt(match ?? title),
                    Source = "https://store.steampowered.com/news/app/892970/view/" + number,
                    PublishedAt = DateTimeOffset.FromUnixTimeSeconds(date.Value)
                });
            }
        }
        return result.ToArray();
    }

    private static string Excerpt(string text) => RavenObservation.Clean(
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(22)), 210);

    private static Regex? SearchPattern(string term)
    {
        var parts = Words.Matches(term).Cast<Match>().Select(word => Regex.Escape(word.Value)).ToArray();
        return parts.Length == 0 ? null : new Regex(@"(?<![\p{L}\p{N}])" + string.Join(@"[\s-]+", parts) + @"(?![\p{L}\p{N}])",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    private void LoadCache()
    {
        try
        {
            var info = new FileInfo(cachePath);
            if (!info.Exists) return;
            if (info.Length > 256 * 1024) throw new InvalidDataException();
            var saved = JsonConvert.DeserializeObject<SourceNote[]>(File.ReadAllText(cachePath)) ?? Array.Empty<SourceNote>();
            notes = saved.Where(note => note != null && note.Topic?.Length > 0 && note.Excerpt?.Length is > 0 and <= 210 &&
                note.Source?.StartsWith("https://store.steampowered.com/news/app/892970/view/", StringComparison.Ordinal) == true)
                .Take(240).ToArray();
            nextRefresh = new DateTimeOffset(info.LastWriteTimeUtc) + RefreshInterval;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            warn("Raven research could not read the saved notes. The reference guides are still available.");
        }
    }

    private static string ReadGuide(string directory, string name, Action<string> warn)
    {
        using var stream = typeof(RavenKnowledge).Assembly.GetManifestResourceStream("LwcRavens.Reference." + name)
            ?? throw new InvalidDataException("Ravens reference guide missing from build: " + name);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string standard = reader.ReadToEnd();
        string path = Path.Combine(directory, name);
        try
        {
            Directory.CreateDirectory(directory);
            var info = new FileInfo(path);
            if (!info.Exists) RavenFiles.Write(path, standard);
            else if (info.Length <= GuideLimit) return File.ReadAllText(path, Encoding.UTF8);
            else warn("Ravens reference guide is too large. Using the built-in guide.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn("Ravens could not read or write a local reference guide. Using the built-in guide.");
        }
        return standard;
    }

    private static IEnumerable<Topic> ParseGuide(string markdown, int maxSections = 60)
    {
        foreach (string section in Regex.Split(markdown, @"(?m)^## ").Skip(1).Take(maxSections))
        {
            int end = section.IndexOf('\n');
            if (end < 0) continue;
            string[] terms = section.Substring(0, end).Split('|').Select(term => term.Trim())
                .Where(term => term.Length > 0 && term.Length <= 64).Take(10).ToArray();
            if (terms.Length != 0) yield return new Topic(terms[0], terms, RavenObservation.Clean(section.Substring(end), 530));
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        http.Dispose();
        stop.Dispose();
    }
}
