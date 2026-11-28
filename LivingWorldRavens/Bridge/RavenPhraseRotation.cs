using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace LwcRavens;

internal sealed class RavenPhraseRotation
{
    private readonly Random random = new();
    private string source = "";
    private string[] phrases = Array.Empty<string>();
    private int index;
    private string? last;

    public string Next(string value)
    {
        lock (random)
        {
            if (phrases.Length == 0 || source != value)
            {
                source = value;
                phrases = source.Split(';').Distinct(StringComparer.Ordinal).ToArray();
                index = phrases.Length;
            }
            if (index == phrases.Length)
            {
                for (int i = phrases.Length - 1; i > 0; i--)
                {
                    int other = random.Next(i + 1);
                    (phrases[i], phrases[other]) = (phrases[other], phrases[i]);
                }
                if (phrases.Length > 1 && phrases[0] == last)
                    (phrases[0], phrases[1]) = (phrases[1], phrases[0]);
                index = 0;
            }
            last = phrases[index++];
            return last;
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ConfigEntry<string>, RavenPhraseRotation>
        Rotations = new();

    internal static void Hook(Harmony harmony, Assembly connector)
    {
        var messages = connector.GetType("DiscordConnector.Config.MessagesConfig", true)!;
        var choose = AccessTools.DeclaredMethod(messages, "GetRandomStringFromValue", new[] { typeof(ConfigEntry<string>) })
            ?? throw new MissingMethodException(messages.FullName, "GetRandomStringFromValue");
        harmony.Patch(choose, prefix: new HarmonyMethod(typeof(RavenPhraseRotation), nameof(Choose)));
    }

    private static bool Choose(ConfigEntry<string> __0, ref string __result)
    {
        if (__0.Definition.Section is not ("Messages.Player" or "Messages.PlayerFirsts" or "Messages.Server")) return true;
        string? value = __0.Value;
        if (string.IsNullOrEmpty(value) || !value.Contains(";")) return true;
        __result = Rotations.GetValue(__0, _ => new RavenPhraseRotation()).Next(value);
        return false;
    }
}
