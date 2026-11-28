using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LwcRavens;

public sealed class RavenDelivery
{
    private RavenDelivery(string speaker, string target, string message)
    {
        Speaker = speaker;
        Target = target;
        Message = message;
    }

    public string Speaker { get; }
    public string Target { get; }
    public string Message { get; }

    internal string HudMessage(out bool centered)
    {
        bool direct = Target.Length != 0;
        bool isMunin = Speaker == "Munin";
        bool muninBroadcast = !direct && isMunin;
        centered = direct || muninBroadcast;
        string text = isMunin ? Message : Speaker + ": " + Message;
        return muninBroadcast ? "<color=#FF7568>" + text + "</color>" : text;
    }

    public static RavenDelivery? Read(string[] fields, string session, long now)
    {
        if (fields.Length != 3 && fields.Length != 5) return null;
        if (fields[0] != session || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long expires)
            || expires < now || expires > now + 15) return null;

        string speaker = fields.Length == 5 ? fields[2] : "Hugin";
        string target = fields.Length == 5 ? fields[3] : "";
        string message = fields[fields.Length - 1];
        if (speaker is not ("Hugin" or "Munin" or "Discord" or "Archon") || target.Length > 80 || target.Any(char.IsControl)
            || message.Length > 160 || string.IsNullOrWhiteSpace(message)
            || message.Any(ch => char.IsControl(ch) || ch is '<' or '>'))
            return null;
        return new RavenDelivery(speaker, target, message);
    }

    public string Resolve(IReadOnlyDictionary<long, string> roster, long everyone, out long recipient)
    {
        recipient = everyone;
        if (Target.Length == 0) return roster.Count == 0 ? "offline" : "accepted";

        var matches = roster.Where(entry => string.Equals(entry.Value, Target, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (matches.Length == 0) return "offline";
        if (matches.Length > 1) return "ambiguous";
        if (matches[0].Key == everyone) return "offline";
        recipient = matches[0].Key;
        return "accepted";
    }
}
