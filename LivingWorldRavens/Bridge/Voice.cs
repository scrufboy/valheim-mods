using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LwcRavens;

public static class Voice
{
    internal const string DeathMarker = "☠️";
    private const string DayMarker = "📅";
    private static readonly Regex DayHeading = new(@"(?:📅[ \t]*)?\*{0,2}\bday[ \t]+[0-9]+\b\*{0,2}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Glyphs = { "🛡️", "⚒️", "🏹", "🧭", "🪓", "⛵", "🕯️", "🪶" };
    private static readonly Regex CustomEmoji = new(@"^<a?:[A-Za-z0-9_]{2,32}:[0-9]{17,20}>$");
    private static readonly Regex Token = new(@"%([A-Z_]+)%");
    private static readonly Random Random = new();

    internal static string MarkDeath(string text) =>
        text.Contains(DeathMarker, StringComparison.Ordinal) ? text : DeathMarker + " " + text;

    internal static string MarkNewDay(string text)
    {
        if (DayHeading.IsMatch(text))
            return DayHeading.Replace(text, match => match.Value.StartsWith(DayMarker, StringComparison.Ordinal)
                ? match.Value : DayMarker + " " + match.Value, 1);
        return text.StartsWith(DayMarker, StringComparison.Ordinal) ? text : DayMarker + " " + text;
    }

    public static string Escape(string value, int max = 360)
    {
        if (value.Length > max)
        {
            if (char.IsHighSurrogate(value[max - 1])) max--;
            value = value.Substring(0, max) + "…";
        }
        var builder = new StringBuilder();
        foreach (var ch in value)
        {
            if (char.IsControl(ch))
            {
                builder.Append(' ');
                continue;
            }
            if ("\\*_~`|>[]<".IndexOf(ch) >= 0) builder.Append('\\');
            builder.Append(ch);
            if (ch == '@') builder.Append('\u200b');
        }
        return Token.Replace(builder.ToString(), "%\u200b$1%");
    }

    public static string Icon(string character, string mapping = "")
    {
        foreach (var pair in mapping.Split(';'))
        {
            var fields = pair.Split(new[] { '=' }, 2);
            if (fields.Length == 2 && string.Equals(fields[0].Trim(), character, StringComparison.OrdinalIgnoreCase)
                && CustomEmoji.IsMatch(fields[1].Trim()))
                return fields[1].Trim();
        }
        uint hash = 2166136261;
        foreach (var ch in character.ToUpperInvariant())
            hash = unchecked((hash ^ ch) * 16777619);
        return Glyphs[hash % (uint)Glyphs.Length];
    }

    private static readonly string[] FirstShoutHeadings =
    {
        "{player} sends a first shout", "First word on the wing from {player}",
        "The hall hears {player} for the first time", "{player} makes a first call across the realm",
        "First shout for the record, {player}", "Hugin heard {player} raise a voice for the first time",
        "{player} puts a first shout in the air", "A first call from {player} reaches the watch",
        "{player} calls out for the first time on record", "First shout from {player}. The birds heard that one",
        "{player} gives the watch a first word at full voice", "Munin records a first shout from {player}",
        "{player} has a first shout for the hall", "A first shout comes in from {player}",
        "A new voice on the watch. First shout from {player}", "{player} sends the ravens their first shout",
        "Hear {player} raise a first call", "First shout heard from {player}",
        "{player} makes a first call worth putting down", "First recorded shout from {player}. Go on",
        "One first shout for the book, from {player}", "The watch takes down a first shout from {player}",
        "{player} has the floor for a first shout", "First shout in the book for {player}. The words are theirs",
        "A first shout carries over from {player}",
        "{player} raises the hall's first shout from them",
        "First time we've heard {player} call out like this",
        "The watch has a new voice. {player} sends a first shout",
        "Here's {player}, making their first shout heard",
        "{player} puts a first call on the wind",
        "Make room for a first shout from {player}",
        "A first recorded call from {player} comes through",
        "First call from {player} on this watch's record",
        "{player} makes a first shout for the book",
        "{player} sends their first shout our way",
        "A first shout from {player} comes through loud",
        "The watch takes notice. First shout from {player}",
        "{player} has a first shout to pass along",
        "Munin hears the first recorded shout from {player}",
        "Hugin turns an ear to a first shout from {player}",
        "{player} makes a first shout across the hall",
        "Here's the first shout the book has for {player}",
        "Give an ear to {player}'s first shout",
        "{player} calls out in a first recorded shout",
        "The first shout of record from {player} is in",
        "One for the book. {player} sends a first shout",
        "{player} has something to say at full voice for the first time here",
        "Ears open. A first shout from {player}",
        "First shout on record for {player}. Take the floor",
        "{player} gives the watch a first shout to relay"
    };
    private static readonly string[] ShoutHeadings =
    {
        "{player} shouts", "{player} calls across the hall", "{player} has the floor",
        "A shout on the wing from {player}", "Hear {player}", "Munin caught a shout from {player}",
        "{player} sends word", "A call from {player}", "Hugin heard {player} from his perch",
        "{player} makes themself heard", "{player} called out. That carried", "From {player}, at full voice",
        "{player} calls out to the watch", "Heads up. {player} shouts", "A word at full voice from {player}",
        "{player} raises a voice above the birds", "{player} calls out. Munin leaves the wording to them",
        "A call came in from {player}", "{player} sends a shout across the realm", "The watch hears {player}",
        "{player} has something to shout", "Passing along a shout from {player}", "{player} calls to whoever can hear",
        "{player} gives the ravens a shout to carry",
        "{player} calls over",
        "Hold a moment. {player} shouts",
        "From {player}, a shout for the hall",
        "The watch catches {player} calling out",
        "{player} has a shout for whoever's listening",
        "A shout comes in from {player}",
        "{player} raises a call",
        "{player} shouts to the realm",
        "Hugin turns an ear to {player}",
        "Take a second. {player} is calling",
        "{player} puts a shout on the wind",
        "{player} speaks up across the hall",
        "The ravens relay a shout from {player}",
        "{player} calls at full voice",
        "Through to the watch, a shout from {player}",
        "{player} comes through loud",
        "{player} gets the watch's ear",
        "{player} raises their voice to be heard",
        "The hall's listening, {player}",
        "A shout to pass along from {player}",
        "{player} puts a little wind behind these words",
        "Over to {player}, who calls out",
        "{player} has the watch for a shout",
        "All ears on {player}'s shout",
        "{player} makes a call that carries",
        "Give {player} an ear"
    };
    private static readonly string FirstShoutBank = string.Join(";", FirstShoutHeadings);
    private static readonly string ShoutBank = string.Join(";", ShoutHeadings);
    private static readonly RavenPhraseRotation FirstShoutRotation = new();
    private static readonly RavenPhraseRotation ShoutRotation = new();

    public static string Shout(string character, string words, bool first, string mapping = "", int variant = -1)
    {
        string speaker = "**" + Escape(character, 60) + "**";
        string icon = Icon(character, mapping);
        string[] headings = first ? FirstShoutHeadings : ShoutHeadings;
        string heading = variant >= 0 ? headings[variant % headings.Length]
            : first ? FirstShoutRotation.Next(FirstShoutBank) : ShoutRotation.Next(ShoutBank);
        return $"{icon} {heading.Replace("{player}", speaker)}\n\n**{Escape(words.Trim())}**";
    }

    private static readonly Dictionary<string, string[]> Emotes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wave"] = new[] { "waves", "👋", "Hugin|Should we wave back?|Munin|You may. I need both wings over the water." },
        ["sit"] = new[] { "sits down", "🪑", "Munin|At last. Someone has taken my advice to do less." },
        ["cheer"] = new[] { "cheers", "🙌", "Hugin|I heard that from the far bank." },
        ["dance"] = new[] { "dances", "🎶", "Hugin|Is that a victory dance?|Munin|Better wait and see who wins." },
        ["bow"] = new[] { "bows", "🪶", "Munin|At last, someone has noticed the audience." },
        ["point"] = new[] { "points", "👉", "Hugin|I can look that way. The rest is up to you." },
        ["flex"] = new[] { "flexes", "💪", "Munin|Good. The next load of iron is yours." },
        ["thumbsup"] = new[] { "gives a thumbs-up", "👍", "Hugin|I can manage one wing up. Will that do?" },
        ["toast"] = new[] { "raises a toast", "🍻", "Munin|To the people whose turns at the oars I have not forgotten." },
    };

    public static string? Emote(string character, string move, string mapping = "", int variant = -1)
    {
        if (!Emotes.TryGetValue(move, out var entry)) return null;
        string headline = $"{Icon(character, mapping)} **{Escape(character, 60)}** {entry[0]}. {entry[1]}";
        if (variant < 0) variant = Random.Next(3);
        if (variant != 0) return headline;
        var lines = entry[2].Split('|');
        return headline + "\n\n" + string.Join("\n", Enumerable.Range(0, lines.Length / 2)
            .Select(i => $"**{lines[i * 2]}** · *“{lines[i * 2 + 1]}”*"));
    }
}

public sealed class EmoteTracker
{
    private readonly Dictionary<long, (string Character, int Sequence, DateTimeOffset LastReport)> seen = new();

    public bool Changed(long peer, string character, int sequence, string action, DateTimeOffset now)
    {
        bool known = seen.TryGetValue(peer, out var last) && last.Character == character;
        if (!known || sequence < last.Sequence)
        {
            seen[peer] = (character, sequence, DateTimeOffset.MinValue);
            return false;
        }
        if (sequence == last.Sequence) return false;
        bool report = action.Length > 0 && now - last.LastReport >= TimeSpan.FromSeconds(8);
        seen[peer] = (character, sequence, report ? now : last.LastReport);
        return report;
    }

    public void Prune(ICollection<long> ready)
    {
        foreach (long peer in seen.Keys.Where(key => !ready.Contains(key)).ToArray())
            seen.Remove(peer);
    }
}
