using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;

namespace LwcRavens;

internal sealed class RavenRealmMap
{
    private const string TablePrefab = "piece_cartographytable";
    private static readonly int TableHash = TablePrefab.GetStableHashCode();
    private static Action<ZDOID, byte[]?, byte[]>? observed;
    private readonly Dictionary<ZDOID, string> portals = new();
    private readonly Dictionary<ZDOID, HashSet<Pin>> tables = new();
    private readonly Dictionary<ZDOID, (byte[]? Before, byte[] After, bool Update)> pending = new();
    private readonly List<ZDO> tableScan = new();
    private readonly string path;
    private readonly Action<string> warn;
    private Task<(ZDOID Id, HashSet<Pin> Before, HashSet<Pin> After, bool Update)>? read;
    private int tableScanIndex;
    private bool tableScanDone;
    private bool surveyedPortals;
    private bool dirty = true;
    private float nextPortals;
    private float nextWrite;
    private float nextDiscord;
    private bool warnedRead;
    internal Action<RavenObservation, string, Action<string>>? AddDialogue { get; set; }

    public string[] FindLabels(RavenObservation observation)
    {
        string? term = observation.PortalTag ?? observation.Biome;
        if (string.IsNullOrEmpty(term)) return Array.Empty<string>();
        var tag = portals.Values.FirstOrDefault(value => string.Equals(value, term, StringComparison.OrdinalIgnoreCase));
        var pin = tables.Values.SelectMany(table => table).Select(entry => entry.Name)
            .FirstOrDefault(value => string.Equals(value, term, StringComparison.OrdinalIgnoreCase));
        var labels = new List<string>(2);
        if (tag != null) labels.Add("Portal tag: " + tag);
        if (pin != null) labels.Add("Shared map pin label: " + pin);
        return labels.ToArray();
    }

    private readonly struct Pin : IEquatable<Pin>
    {
        public Pin(string name, int type, float x, float y, float z) =>
            (Name, Type, X, Y, Z) = (name, type, x, y, z);

        public string Name { get; }
        private int Type { get; }
        private float X { get; }
        private float Y { get; }
        private float Z { get; }

        public bool Equals(Pin other) =>
            Name == other.Name && Type == other.Type && X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object? other) => other is Pin pin && Equals(pin);
        public override int GetHashCode() => HashCode.Combine(Name, Type, X, Y, Z);
    }

    public RavenRealmMap(string directory, long worldId, Action<string> warn)
    {
        path = Path.Combine(directory, $"{worldId:X16}.map.json");
        this.warn = warn;
    }

    public static void Hook(Harmony harmony, Action<ZDOID, byte[]?, byte[]> onChange)
    {
        observed = onChange;
        var postfix = new HarmonyMethod(typeof(RavenRealmMap), nameof(AfterMapData));
        harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Deserialize)),
            prefix: new HarmonyMethod(typeof(RavenRealmMap), nameof(BeforeDeserialize)), postfix: postfix);
        harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(byte[]) }),
            prefix: new HarmonyMethod(typeof(RavenRealmMap), nameof(BeforeSet)),
            postfix: new HarmonyMethod(typeof(RavenRealmMap), nameof(AfterSet)));
    }

    private static void BeforeDeserialize(ZDO __instance, out byte[]? __state) =>
        __state = __instance.GetPrefab() == TableHash ? __instance.GetByteArray(ZDOVars.s_data) : null;

    private static void BeforeSet(ZDO __instance, int hash, out byte[]? __state) =>
        __state = hash == ZDOVars.s_data && __instance.GetPrefab() == TableHash
            ? __instance.GetByteArray(ZDOVars.s_data) : null;

    private static void AfterSet(ZDO __instance, int hash, byte[]? __state)
    {
        if (hash == ZDOVars.s_data) AfterMapData(__instance, __state);
    }

    private static void AfterMapData(ZDO __instance, byte[]? __state)
    {
        if (__instance.GetPrefab() != TableHash) return;
        var after = __instance.GetByteArray(ZDOVars.s_data);
        if (after != null && !ReferenceEquals(__state, after))
            observed?.Invoke(__instance.m_uid, __state, after);
    }

    public void Observe(ZDOID table, byte[]? before, byte[] after)
    {
        if (pending.TryGetValue(table, out var queued))
            before = queued.Before;
        else if (pending.Count >= 128)
            return;
        pending[table] = (before, after, true);
    }

    public void Tick(ZDOMan objects, string world, float now, RavenJournal journal, Action<string>? send)
    {
        if (now >= nextPortals)
        {
            nextPortals = now + 15f;
            SurveyPortals(objects.GetPortalList(), journal);
            foreach (var removed in tables.Keys.Where(id => objects.GetZDO(id) == null).ToArray())
            {
                tables.Remove(removed);
                dirty = true;
            }
        }

        if (!tableScanDone && objects.GetAllZDOsWithPrefabIterative(TablePrefab, tableScan, ref tableScanIndex))
        {
            tableScanDone = true;
            foreach (var table in tableScan)
            {
                var data = table.GetByteArray(ZDOVars.s_data);
                if (data != null && !pending.ContainsKey(table.m_uid) && !tables.ContainsKey(table.m_uid))
                    pending.Add(table.m_uid, (null, data, false));
            }
            tableScan.Clear();
        }

        if (read is { IsCompleted: true })
        {
            if (read.IsCompletedSuccessfully)
            {
                if (objects.GetZDO(read.Result.Id) != null) Accept(read.Result, world, now, journal, send);
            }
            else if (!warnedRead)
            {
                warnedRead = true;
                warn("Ravens could not read a shared cartography snapshot. The last readable entries were retained.");
            }
            _ = read.Exception;
            read = null;
        }

        if (read == null && pending.Count > 0)
        {
            var update = pending.First();
            pending.Remove(update.Key);
            var before = tables.TryGetValue(update.Key, out var known) ? known : null;
            read = Task.Run(() => (
                update.Key,
                before ?? ReadPins(update.Value.Before),
                ReadPins(update.Value.After),
                update.Value.Update && !update.Value.After.AsSpan().SequenceEqual(update.Value.Before)));
        }

        if (dirty && tableScanDone && read == null && pending.Count == 0 && now >= nextWrite)
        {
            nextWrite = now + 10f;
            Flush(world);
        }
    }

    private void SurveyPortals(IEnumerable<ZDO> current, RavenJournal journal)
    {
        var seen = new HashSet<ZDOID>();
        foreach (var portal in current)
        {
            seen.Add(portal.m_uid);
            string tag = RavenObservation.Clean(portal.GetString(ZDOVars.s_tag, ""), 80);
            portals.TryGetValue(portal.m_uid, out var previous);
            if (tag == previous) continue;
            if (surveyedPortals)
            {
                string fact = (previous, tag) switch
                {
                    (null, "") => "A portal was placed.",
                    (null or "", _) => $"A portal with tag {tag} was recorded.",
                    (_, "") => $"The portal tag {previous} was cleared.",
                    _ => $"A portal tag changed from {previous} to {tag}."
                };
                journal.Record(new RavenObservation(DateTimeOffset.UtcNow, "RealmPortalChanged", tag, fact) { PortalTag = tag });
            }
            portals[portal.m_uid] = tag;
            dirty = true;
        }

        foreach (var removed in portals.Keys.Where(id => !seen.Contains(id)).ToArray())
        {
            portals.Remove(removed);
            dirty = true;
        }
        surveyedPortals = true;
    }

    private void Accept((ZDOID Id, HashSet<Pin> Before, HashSet<Pin> After, bool Update) result,
        string world, float now, RavenJournal journal, Action<string>? send)
    {
        var (id, before, after, update) = result;
        tables[id] = after;
        var added = after.Except(before).ToArray();
        int removed = before.Except(after).Count();
        dirty |= added.Length > 0 || removed > 0;
        if (!update) return;
        string fact = "The shared cartography table was updated.";
        if (added.Length > 0 || removed > 0)
            fact += $" Markers added: {added.Length}. Markers removed: {removed}.";
        var observation = new RavenObservation(DateTimeOffset.UtcNow, "RealmMapUpdated", world, fact)
        {
            MapPins = added.Select(pin => pin.Name).Where(name => name.Length > 0).Distinct().Take(6).ToArray()
        };
        journal.Record(observation);
        if (send == null || now < nextDiscord) return;
        nextDiscord = now + 120f;
        string report = $"🗺️ **{Voice.Escape(world, 80)}** · {fact}";
        if (AddDialogue == null) send(report);
        else AddDialogue(observation, report, send);
    }

    private void Flush(string world)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tags = portals.Values.Where(tag => tag.Length > 0).GroupBy(tag => tag).OrderBy(group => group.Key)
                .Select(group => new { tag = group.Key, portals = group.Count() }).ToArray();
            var pins = tables.Values.SelectMany(table => table).Distinct().Select(pin => pin.Name)
                .Where(name => name.Length > 0).Distinct().OrderBy(name => name).ToArray();
            RavenFiles.Write(path, JsonConvert.SerializeObject(new { world, portal_tags = tags, shared_pin_names = pins },
                Formatting.Indented), path + ".previous");
            dirty = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn("Ravens could not write the realm cartography index.");
        }
    }

    private static HashSet<Pin> ReadPins(byte[]? packed)
    {
        var pins = new HashSet<Pin>();
        if (packed == null) return pins;
        if (packed.Length > 8 * 1024 * 1024) throw new InvalidDataException("Shared map is too large.");
        using var input = new MemoryStream(packed, writable: false);
        using var map = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new BinaryReader(map);
        int version = reader.ReadInt32();
        if (version is < 1 or > 3) throw new InvalidDataException("Unknown shared map format.");
        int remaining = reader.ReadInt32();
        if (remaining is < 0 or > 16 * 1024 * 1024) throw new InvalidDataException("Invalid shared exploration size.");
        var buffer = new byte[Math.Min(remaining, 8192)];
        while (remaining > 0)
        {
            int read = map.Read(buffer, 0, Math.Min(remaining, buffer.Length));
            if (read == 0) throw new EndOfStreamException();
            remaining -= read;
        }
        if (version == 1) return pins;
        int count = reader.ReadInt32();
        if (count is < 0 or > 10000) throw new InvalidDataException("Invalid shared pin count.");
        for (int index = 0; index < count; index++)
        {
            reader.ReadInt64(); // Character ID. No attribution is published.
            string name = RavenObservation.Clean(ReadLabel(reader), 80);
            float x = reader.ReadSingle();
            float y = reader.ReadSingle();
            float z = reader.ReadSingle();
            int type = reader.ReadInt32();
            reader.ReadBoolean();
            if (version >= 3) ReadLabel(reader);
            pins.Add(new Pin(name, type, x, y, z));
        }
        return pins;
    }

    private static string ReadLabel(BinaryReader reader)
    {
        int size = 0;
        for (int shift = 0; shift <= 7; shift += 7)
        {
            byte next = reader.ReadByte();
            size |= (next & 127) << shift;
            if ((next & 128) != 0) continue;
            if (size > 1024) break;
            byte[] data = reader.ReadBytes(size);
            if (data.Length != size) throw new EndOfStreamException();
            return System.Text.Encoding.UTF8.GetString(data);
        }
        throw new InvalidDataException("Invalid shared map label length.");
    }
}
