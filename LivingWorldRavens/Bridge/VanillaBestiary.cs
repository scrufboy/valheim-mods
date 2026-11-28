using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace LwcRavens;

internal static class VanillaBestiary
{
    private const string ManifestPrefix = "  path in bundle: Assets/Characters/";

    internal static HashSet<string> CharacterAssets(IEnumerable<string> manifest)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in manifest)
        {
            if (!line.StartsWith(ManifestPrefix, StringComparison.OrdinalIgnoreCase) ||
                !line.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;
            names.Add(Path.GetFileNameWithoutExtension(line.Substring(ManifestPrefix.Length)));
        }
        return names;
    }

    // Take the intersection with the game manifest so runtime-only mod-added prefabs stay out of the vanilla atlas.
    public static bool Capture(string directory, ZNetScene scene, Action<string> log)
    {
        string manifest = Path.Combine(Application.dataPath, "StreamingAssets", "SoftRef", "manifest_extended");
        if (!File.Exists(manifest))
        {
            log("Valheim's asset manifest was unavailable. The written creature guide is still available.");
            return true;
        }

        try
        {
            var vanilla = CharacterAssets(File.ReadLines(manifest));
            var entries = new List<object>();
            var loot = new List<RavenLoot.Creature>();
            string version = global::Version.GetVersionString(false);
            foreach (string name in scene.GetPrefabNames().Where(vanilla.Contains).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            {
                var prefab = scene.GetPrefab(name);
                if (prefab == null) continue;
                if (!prefab.TryGetComponent<Character>(out var character))
                {
                    var fish = prefab.GetComponent<Fish>();
                    string? aquatic = fish != null ? "Fish" : prefab.GetComponent<Leviathan>() != null ? "Leviathan" : null;
                    if (aquatic != null)
                    {
                        string key = fish != null ? fish.m_name ?? "" : "";
                        entries.Add(new
                        {
                            valheimVersion = version,
                            prefab = name,
                            name = DisplayName(key, name),
                            localizationKey = key,
                            ai = aquatic
                        });
                    }
                    continue;
                }
                if (character is Player) continue;
                bool monster = prefab.GetComponent<MonsterAI>() != null;
                bool animal = prefab.GetComponent<AnimalAI>() != null;
                if (!monster && !animal && !character.m_boss) continue;

                string label = character.m_name ?? "";
                string displayName = DisplayName(label, name);
                loot.Add(RavenLoot.Record(prefab, displayName));
                entries.Add(new
                {
                    valheimVersion = version,
                    prefab = name,
                    name = displayName,
                    localizationKey = label,
                    faction = character.m_faction.ToString(),
                    boss = character.m_boss,
                    flies = character.m_flying,
                    tameable = prefab.GetComponent<Tameable>() != null,
                    baseHealth = character.m_health,
                    defenses = Defenses(character.m_damageModifiers),
                    ai = monster ? "MonsterAI" : animal ? "AnimalAI" : "boss"
                });
            }
            if (entries.Count == 0) return false;
            Directory.CreateDirectory(directory);
            RavenFiles.Write(Path.Combine(directory, "vanilla-creatures.json"), JsonConvert.SerializeObject(entries, Formatting.Indented));
            new RavenLoot { ValheimVersion = version, Creatures = loot.ToArray() }.Save(directory);
            log($"Ravens wrote the local vanilla creature atlas ({entries.Count} registered prefab entries).");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log("Ravens could not save the local creature atlas. The written creature guide is still available.");
            return true;
        }
    }

    private static string DisplayName(string label, string prefab)
    {
        string localized = Localization.instance?.Localize(label) ?? label;
        return localized.Length == 0 || localized.StartsWith("$", StringComparison.Ordinal) ? prefab : localized;
    }

    internal static string[] Defenses(HitData.DamageModifiers modifiers)
    {
        return new[]
        {
            ("blunt", modifiers.m_blunt), ("slash", modifiers.m_slash), ("pierce", modifiers.m_pierce),
            ("chop", modifiers.m_chop), ("pickaxe", modifiers.m_pickaxe),
            ("fire", modifiers.m_fire), ("frost", modifiers.m_frost), ("lightning", modifiers.m_lightning),
            ("poison", modifiers.m_poison), ("spirit", modifiers.m_spirit)
        }.Where(entry => entry.Item2 != default)
            .Select(entry => entry.Item1 + " " + entry.Item2.ToString()).ToArray();
    }
}
