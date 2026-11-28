using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LwcRavens;

internal sealed class RavenObservation
{
    [JsonConstructor]
    public RavenObservation(DateTimeOffset observedAt, string route, string subject, string fact, string[]? gear = null,
        string? characterKey = null, string[]? equipment = null, string[]? prefabMechanics = null)
    {
        ObservedAt = observedAt.ToUniversalTime();
        Route = Clean(route, 32);
        Subject = Clean(subject, 64);
        Fact = Clean(fact, 240);
        Gear = (gear ?? Array.Empty<string>()).Take(7).Select(item => Clean(item, 60)).Where(item => item.Length > 0).ToArray();
        CharacterKey = string.IsNullOrEmpty(characterKey) ? null : Clean(characterKey, 64);
        Equipment = equipment == null ? null : equipment.Take(7).Select(item => Clean(item, 95)).Where(item => item.Length > 0).ToArray();
        PrefabMechanics = prefabMechanics == null ? null : prefabMechanics.Take(2).Select(item => Clean(item, 220)).Where(item => item.Length > 0).ToArray();
    }

    public DateTimeOffset ObservedAt { get; }
    public string Route { get; }
    public string Subject { get; }
    public string Fact { get; }
    public string[] Gear { get; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? CharacterKey { get; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string[]? Equipment { get; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string[]? PrefabMechanics { get; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? Biome { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? OriginBiome { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? PortalTag { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string[]? MapPins { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? Boss { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? Creature { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public int? GameDay { get; set; }
    [JsonIgnore]
    public bool IsRaid => Route.StartsWith("Event", StringComparison.Ordinal);

    internal static string Clean(string? input, int length)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        string line = input.Trim();
        int end = Math.Min(line.Length, length);
        if (char.IsHighSurrogate(line[end - 1])) end--;
        return new string(line.Take(end).Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
    }
}

internal sealed class RavenJournal
{
    private const int FormatVersion = 1;
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private readonly string path;
    private readonly string previous;
    private readonly long worldId;
    private readonly int capacity;
    private readonly Action<string> warn;
    private List<RavenObservation> history = new();
    private bool dirty;
    private bool writeFailed;
    private bool recovered;
    private bool readOnly;

    public RavenJournal(string directory, long worldId, int capacity, Action<string> warn)
    {
        this.worldId = worldId;
        this.capacity = capacity;
        this.warn = warn;
        path = Path.Combine(directory, worldId.ToString("X16", CultureInfo.InvariantCulture) + ".json");
        previous = path + ".previous";
        Dialogue = new RavenDialogueMemory(Path.ChangeExtension(path, ".dialogue.json"), warn);
        Discoveries = new RavenDiscoveries(Path.ChangeExtension(path, ".biomes.json"), warn);
        BossMilestones = new RavenFirsts(Path.ChangeExtension(path, ".bosses.json"), warn, "boss milestone");
        Load();
    }

    public RavenDialogueMemory Dialogue { get; }
    public RavenDiscoveries Discoveries { get; }
    public RavenFirsts BossMilestones { get; }

    // A first visit gets no callback. A return can recall a confirmed departure from the matching record.
    public RavenObservation[] Recall(RavenObservation current)
    {
        if (current.Route == "NewDayNumber") return PreviousDayHighlights(current);
        if (current.Route is "ServerStart" or "ServerLaunch")
            return history.AsEnumerable().Reverse()
                .Where(entry => entry.ObservedAt < current.ObservedAt && entry.Route is "ServerShutdown" or "ServerSave")
                .GroupBy(entry => entry.Route, StringComparer.Ordinal)
                .Select(group => group.First()).ToArray();
        if (current.Route == "PlayerFirstJoin" || current.Subject.Length == 0) return Array.Empty<RavenObservation>();
        bool playerEvent = current.Route.StartsWith("Player", StringComparison.Ordinal);
        if (playerEvent && current.CharacterKey == null) return Array.Empty<RavenObservation>();
        var older = current.ObservedAt.AddMinutes(-2);
        var result = new List<RavenObservation>(3);
        for (int index = history.Count - 1; index >= 0 && result.Count < 3; index--)
        {
            var entry = history[index];
            bool returnAfterDeparture = current.Route == "PlayerJoin" && entry.Route is "PlayerLeave" or "PlayerFirstLeave";
            if (entry.ObservedAt >= current.ObservedAt || (!returnAfterDeparture && entry.ObservedAt > older) ||
                entry.IsRaid != current.IsRaid) continue;
            bool same = current.CharacterKey != null
                ? current.CharacterKey == entry.CharacterKey
                : entry.CharacterKey == null && string.Equals(entry.Subject, current.Subject, StringComparison.OrdinalIgnoreCase);
            if (same) result.Add(entry);
        }
        return result.ToArray();
    }

    private RavenObservation[] PreviousDayHighlights(RavenObservation dawn)
    {
        int? day = DawnNumber(dawn);
        if (day is not > 1) return Array.Empty<RavenObservation>();

        var earlierDawns = history.Where(entry => entry.ObservedAt < dawn.ObservedAt && entry.Route == "NewDayNumber");
        if (earlierDawns.Any(entry => DawnNumber(entry) == day)) return Array.Empty<RavenObservation>();
        var previous = earlierDawns.Where(entry => DawnNumber(entry) == day - 1).OrderBy(entry => entry.ObservedAt).FirstOrDefault();
        if (previous == null) return Array.Empty<RavenObservation>();

        return history.Where(entry => entry.ObservedAt > previous.ObservedAt && entry.ObservedAt < dawn.ObservedAt)
            .Select(entry => (Entry: entry, Priority: entry.Route switch
            {
                "BossFirstDefeat" or "BossEncounterStart" or "EventStart" or "EventStop" => 3,
                "PlayerBossReveal" or "PlayerBiome" or "PlayerDeath" or "PlayerFirstDeath" => 2,
                "PlayerPortalTravel" or "PlayerBiomeReturn" or "PlayerKillCredit" or "RealmSleepStart" or "RealmMapUpdated" => 1,
                _ => 0
            }))
            .Where(item => item.Priority > 0)
            .GroupBy(item => item.Entry.Fact, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(item => item.Entry.ObservedAt).First())
            .OrderByDescending(item => item.Priority).ThenByDescending(item => item.Entry.ObservedAt)
            .Take(6).Select(item => item.Entry).ToArray();
    }

    private static int? DawnNumber(RavenObservation entry)
    {
        if (entry.GameDay.HasValue) return entry.GameDay;
        // Earlier journals recorded Valheim's day number in the fact text.
        const string prefix = "Day ";
        const string suffix = " has begun.";
        if (entry.Fact.Length > prefix.Length + suffix.Length &&
            entry.Fact.StartsWith(prefix, StringComparison.Ordinal) && entry.Fact.EndsWith(suffix, StringComparison.Ordinal) &&
            int.TryParse(entry.Fact.Substring(prefix.Length, entry.Fact.Length - prefix.Length - suffix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out int day))
            return day;
        return null;
    }

    public void Record(RavenObservation observation)
    {
        if (observation.Fact.Length == 0) return;
        history.Add(observation);
        if (history.Count > capacity) history.RemoveRange(0, history.Count - capacity);
        dirty = true;
    }

    public RavenObservation[] RecallCheckIn(RavenObservation player)
    {
        if (player.CharacterKey == null) return Array.Empty<RavenObservation>();
        var since = player.ObservedAt.AddMinutes(-20);
        return history.AsEnumerable().Reverse()
            .Where(entry => entry.CharacterKey == player.CharacterKey &&
                entry.ObservedAt >= since && entry.ObservedAt < player.ObservedAt)
            .TakeWhile(entry => entry.Route is not ("PlayerJoin" or "PlayerFirstJoin" or "PlayerLeave" or "PlayerFirstLeave"))
            .Where(entry => entry.Route is "PlayerBiome" or "PlayerBiomeReturn" or "PlayerPortalTravel" or "PlayerBossReveal" or "PlayerPing" or "PlayerFirstPing" or
                "PlayerShout" or "PlayerFirstShout" or "PlayerDeath" or "PlayerFirstDeath" or "PlayerBedEnter" or "PlayerBedLeave" or
                "PlayerEquipmentChanged" or "PlayerKillCredit")
            .Take(2).ToArray();
    }

    public string[] RecentKillCredits(RavenObservation player)
    {
        if (player.CharacterKey == null) return Array.Empty<string>();
        var since = player.ObservedAt.AddMinutes(-20);
        return history.AsEnumerable().Reverse()
            .Where(entry => entry.CharacterKey == player.CharacterKey && entry.ObservedAt >= since && entry.ObservedAt < player.ObservedAt)
            .TakeWhile(entry => entry.Route is not ("PlayerJoin" or "PlayerFirstJoin" or "PlayerLeave" or "PlayerFirstLeave"))
            .Where(entry => entry.Route == "PlayerKillCredit" && !string.IsNullOrEmpty(entry.Creature))
            .GroupBy(entry => entry.Creature!, StringComparer.OrdinalIgnoreCase)
            .Take(3).Select(group => $"{group.Key}: {group.Count()} recorded kill credit(s)").ToArray();
    }

    public void Flush()
    {
        Dialogue.Flush();
        Discoveries.Flush();
        BossMilestones.Flush();
        if (!dirty || readOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string json = JsonConvert.SerializeObject(new { version = FormatVersion, worldId, observations = history }, Formatting.Indented);
            RavenFiles.Write(path, json, recovered ? null : previous);
            recovered = false;
            dirty = false;
            writeFailed = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!writeFailed) warn("Raven journal could not save. The mod will retry.");
            writeFailed = true;
        }
    }

    private void Load()
    {
        try
        {
            if (TryRead(path)) return;
            if (!TryRead(previous)) return;
            recovered = true;
            dirty = true;
            warn("Raven journal recovered its previous snapshot.");
        }
        catch (NotSupportedException)
        {
            readOnly = true;
            warn("Raven journal uses a newer format. This build will leave the saved journal intact.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            try
            {
                if (TryRead(previous))
                {
                    recovered = true;
                    dirty = true;
                    warn("Raven journal recovered its previous snapshot.");
                    return;
                }
            }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException or JsonException
                or ArgumentException or NotSupportedException) { }
            readOnly = true;
            warn("Raven journal could not be read. The saved files were preserved.");
        }
    }

    private bool TryRead(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists) return false;
        if (info.Length > MaxFileBytes) throw new InvalidDataException("Oversized raven journal.");
        var data = JObject.Parse(File.ReadAllText(file, Encoding.UTF8));
        int? version = (int?)data["version"];
        if (version > FormatVersion) throw new NotSupportedException();
        if (version != FormatVersion || (long?)data["worldId"] != worldId || data["observations"] is not JArray observations)
            throw new InvalidDataException("Invalid raven journal header.");
        var records = observations.ToObject<List<RavenObservation>>();
        if (records == null || records.Any(entry => entry == null || entry.Fact.Length == 0))
            throw new InvalidDataException("Invalid raven journal entries.");
        history = records.Skip(Math.Max(0, records.Count - capacity)).ToList();
        return true;
    }
}

internal static class RavenFiles
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static void Write(string path, string text, string? previous = null)
    {
        string temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = Utf8.GetBytes(text);
            file.Write(bytes, 0, bytes.Length);
            file.Flush(true);
        }
        if (File.Exists(path)) File.Replace(temporary, path, previous);
        else File.Move(temporary, path);
    }
}
