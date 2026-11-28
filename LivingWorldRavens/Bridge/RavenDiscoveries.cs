using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace LwcRavens;

internal enum BiomeVisit
{
    None,
    First,
    Return
}

internal sealed class RavenDiscoveries
{
    private readonly Dictionary<string, (string? Pending, string? Confirmed)> presence = new(StringComparer.Ordinal);
    private readonly RavenFirsts seen;

    public RavenDiscoveries(string path, Action<string> warn) =>
        seen = new RavenFirsts(path, warn, "biome discovery");

    public BiomeVisit Sample(string key, string biome)
    {
        presence.TryGetValue(key, out var previous);
        if (biome != previous.Pending)
        {
            presence[key] = (biome, previous.Confirmed);
            return BiomeVisit.None;
        }
        if (biome.Length == 0 || biome == previous.Confirmed) return BiomeVisit.None;
        presence[key] = (biome, biome);
        if (seen.Remember(key, biome)) return BiomeVisit.First;
        return previous.Confirmed != null ? BiomeVisit.Return : BiomeVisit.None;
    }

    public void RetainOnline(ISet<string> connected)
    {
        foreach (string key in presence.Keys.Where(key => !connected.Contains(key)).ToArray())
            presence.Remove(key);
    }

    public void Flush() => seen.Flush();
}

internal sealed class RavenFirsts
{
    private readonly string path;
    private readonly Action<string> warn;
    private readonly string description;
    private readonly Dictionary<string, HashSet<string>> seen = new(StringComparer.Ordinal);
    private bool dirty;
    private bool readOnly;
    private bool warned;

    public RavenFirsts(string path, Action<string> warn, string description)
    {
        this.path = path;
        this.warn = warn;
        this.description = description;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return;
            if (file.Length > 512 * 1024) throw new InvalidDataException();
            var data = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(File.ReadAllText(path));
            if (data == null || data.Any(entry => entry.Key.Length is < 1 or > 64 || entry.Value == null))
                throw new InvalidDataException();
            foreach (var entry in data)
                seen[entry.Key] = entry.Value.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            readOnly = true;
            warn($"Ravens could not read the {description} journal. The saved file was preserved.");
        }
    }

    public bool Remember(string key, string milestone)
    {
        if (readOnly) return false;
        if (!seen.TryGetValue(key, out var values))
            seen[key] = values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!values.Add(milestone)) return false;
        dirty = true;
        return true;
    }

    public void Flush()
    {
        if (!dirty || readOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            RavenFiles.Write(path, JsonConvert.SerializeObject(seen, Formatting.Indented));
            dirty = false;
            warned = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!warned) warn($"Ravens could not save the {description} journal. The mod will retry.");
            warned = true;
        }
    }
}
