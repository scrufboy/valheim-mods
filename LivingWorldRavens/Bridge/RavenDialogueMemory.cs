using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace LwcRavens;

internal sealed class RavenDialogueMemory
{
    private const int Capacity = 128;
    private readonly string path;
    private readonly Action<string> warn;
    private readonly List<Entry> lines = new();
    private bool dirty;
    private bool warned;
    private bool readOnly;

    private sealed class Entry
    {
        public DateTimeOffset AcceptedAt { get; set; }
        public string Route { get; set; } = "";
        public string Exchange { get; set; } = "";
    }

    public RavenDialogueMemory(string path, Action<string> warn)
    {
        this.path = path;
        this.warn = warn;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return;
            if (file.Length > 512 * 1024) throw new InvalidDataException();
            var saved = JsonConvert.DeserializeObject<List<Entry>>(File.ReadAllText(path));
            if (saved == null || saved.Any(entry => entry == null || string.IsNullOrEmpty(entry.Route) ||
                string.IsNullOrEmpty(entry.Exchange) || entry.Exchange.Length > 1000)) throw new InvalidDataException();
            lines.AddRange(saved.Skip(Math.Max(0, saved.Count - Capacity)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            readOnly = true;
            warn("Raven dialogue memory could not be read. The saved file was preserved.");
        }
    }

    public bool Allows(string[] keys) => !lines.SelectMany(entry => RavenChatter.SpeechKeys(entry.Exchange)).Any(keys.Contains);

    public bool RecentlyUsedReaction(string emoji) => lines.Skip(Math.Max(0, lines.Count - 4))
        .Count(entry => entry.Exchange.Contains(emoji, StringComparison.Ordinal)) >= 2;

    public bool RepeatsQuietTheme(string exchange)
    {
        string topic = RavenChatter.QuietTheme(exchange);
        return topic.Length > 0 && lines.Any(entry => (entry.Route is "Quiet" or "PlayerBiomeCheckIn") &&
            entry.AcceptedAt >= DateTimeOffset.UtcNow.AddMinutes(-45) && RavenChatter.QuietTheme(entry.Exchange) == topic);
    }

    public void Accept(string route, string exchange)
    {
        lines.Add(new Entry { AcceptedAt = DateTimeOffset.UtcNow, Route = route, Exchange = exchange });
        if (lines.Count > Capacity) lines.RemoveAt(0);
        dirty = true;
    }

    public string[] StyleExamples(string route)
    {
        if (route.StartsWith("Player", StringComparison.Ordinal) || route == "Quiet") return Array.Empty<string>();
        return lines.AsEnumerable().Reverse().Where(entry => entry.Route == route).Take(2)
            .Select(entry => entry.Exchange).ToArray();
    }

    public void Flush()
    {
        if (!dirty || readOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            RavenFiles.Write(path, JsonConvert.SerializeObject(lines, Formatting.Indented));
            dirty = false;
            warned = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!warned) warn("Raven dialogue memory could not save. The mod will retry.");
            warned = true;
        }
    }
}
