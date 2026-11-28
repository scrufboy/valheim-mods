using System;
using System.Collections.Generic;
using System.IO;

namespace LwcRavens;

internal static class RavenPortraits
{
    private static readonly Random Shuffle = new();
    private static readonly Dictionary<string, string[]> Expressions = new(StringComparer.Ordinal)
    {
        ["👋"] = new[] { "welcoming", "waving" },
        ["🧭"] = new[] { "curious", "curious_2", "curious_3" },
        ["📍"] = new[] { "watchful", "curious" },
        ["📣"] = new[] { "warning", "alarmed_2" },
        ["🛡️"] = new[] { "watchful", "warning" },
        ["⚔️"] = new[] { "grim", "grim_2", "grim_3" },
        ["🌅"] = new[] { "cheerful", "cheerful_2", "cheerful_3" },
        ["📜"] = new[] { "remembering", "thoughtful" },
        ["🕯️"] = new[] { "watchful", "solemn_2" },
        ["🔥"] = new[] { "satisfied", "cheerful_2" },
        ["🌙"] = new[] { "wistful", "sleepy" },
        ["👀"] = new[] { "suspicious", "watchful" },
        ["✨"] = new[] { "awed", "excited" },
        ["🌬️"] = new[] { "watchful", "thoughtful" },
        ["❄️"] = new[] { "cold" },
        ["⛈️"] = new[] { "alarmed", "alarmed_3" },
        ["🌿"] = new[] { "curious_2", "satisfied" },
        ["🪨"] = new[] { "thoughtful", "grim" },
        ["🔨"] = new[] { "curious", "thoughtful" },
        ["⛵"] = new[] { "excited", "watchful" },
        ["🍄"] = new[] { "curious_3", "eating" },
        ["💤"] = new[] { "sleepy", "whispering" },
        ["💭"] = new[] { "thoughtful", "remembering", "wistful" },
        ["😂"] = new[] { "laughing", "laughing_2", "laughing_3" },
        ["😏"] = new[] { "smirking", "smirking_2", "smirking_3" },
        ["🙄"] = new[] { "eye_roll", "facepalm" },
        ["🥳"] = new[] { "cheering", "triumphant", "triumphant_3" },
        ["😮"] = new[] { "shocked", "alarmed", "alarmed_2" },
        ["😌"] = new[] { "satisfied", "proud" }
    };

    internal static string? ForReaction(string directory, bool hugin, string reaction)
    {
        if (!Expressions.TryGetValue(reaction, out var choices)) return null;
        string facing = hugin ? "right" : "left";
        string speaker = hugin ? "hugin" : "munin";
        int start;
        lock (Shuffle) start = Shuffle.Next(choices.Length);
        for (int offset = 0; offset < choices.Length; offset++)
        {
            var expression = choices[(start + offset) % choices.Length];
            var path = Path.Combine(directory, "emotes", facing, $"{speaker}_{expression}.png");
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
