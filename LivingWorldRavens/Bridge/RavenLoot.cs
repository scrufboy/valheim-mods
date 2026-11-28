using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace LwcRavens;

internal sealed class RavenLoot
{
    internal const string FileName = "vanilla-loot.json";

    public string ValheimVersion { get; set; } = "";
    public Creature[] Creatures { get; set; } = Array.Empty<Creature>();
    public Raid[] Raids { get; set; } = Array.Empty<Raid>();

    internal sealed class Drop
    {
        public string Prefab { get; set; } = "";
        public string Name { get; set; } = "";
        public int BaseMin { get; set; }
        public int BaseMax { get; set; }
        public float BaseChance { get; set; }
        public bool OnePerPlayer { get; set; }
        public bool LevelMultiplier { get; set; }
        public bool LevelMultiplierNotAmount { get; set; }
        public bool DontScale { get; set; }
    }

    internal sealed class Creature
    {
        public string Prefab { get; set; } = "";
        public string Name { get; set; } = "";
        public Drop[] Drops { get; set; } = Array.Empty<Drop>();
    }

    internal sealed class Raid
    {
        public string Id { get; set; } = "";
        public string[] Prefabs { get; set; } = Array.Empty<string>();
    }

    public static RavenLoot Read(string directory, string version, Action<string> warn)
    {
        try
        {
            var file = new FileInfo(Path.Combine(directory, FileName));
            if (!file.Exists || file.Length > 1024 * 1024) return new RavenLoot();
            var catalog = JsonConvert.DeserializeObject<RavenLoot>(File.ReadAllText(file.FullName));
            if (catalog == null || catalog.ValheimVersion != version) return new RavenLoot();
            return catalog;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            warn("Ravens could not load the current creature loot reference.");
            return new RavenLoot();
        }
    }

    public static Creature Record(GameObject prefab, string name)
    {
        var configured = prefab.GetComponent<CharacterDrop>()?.m_drops;
        var drops = configured?.Where(drop => drop?.m_prefab != null)
            .Select(drop =>
            {
                var item = drop.m_prefab.GetComponent<ItemDrop>();
                string label = item?.m_itemData?.m_shared?.m_name ?? "";
                string localized = Localization.instance?.Localize(label) ?? label;
                if (localized.Length == 0 || localized.StartsWith("$", StringComparison.Ordinal)) localized = drop.m_prefab.name;
                return new Drop
                {
                    Prefab = drop.m_prefab.name, Name = localized, BaseMin = drop.m_amountMin,
                    BaseMax = drop.m_amountMax, BaseChance = drop.m_chance, OnePerPlayer = drop.m_onePerPlayer,
                    LevelMultiplier = drop.m_levelMultiplier, LevelMultiplierNotAmount = drop.m_levelMultiplierNotAmount,
                    DontScale = drop.m_dontScale
                };
            }).ToArray();
        return new Creature { Prefab = prefab.name, Name = name, Drops = drops ?? Array.Empty<Drop>() };
    }

    public void Save(string directory)
    {
        var events = RandEventSystem.instance?.m_events;
        if (events != null)
            Raids = events.Where(raid => raid != null && !string.IsNullOrWhiteSpace(raid.m_name))
                .Select(raid => new Raid
                {
                    Id = raid.m_name,
                    Prefabs = raid.m_spawn?.Where(spawn => spawn?.m_prefab != null).Select(spawn => spawn.m_prefab.name)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? Array.Empty<string>()
                }).ToArray();
        RavenFiles.Write(Path.Combine(directory, FileName), JsonConvert.SerializeObject(this, Formatting.Indented));
    }

    public string[] PossibleRaidDrops(string raidId)
    {
        var raid = Raids?.FirstOrDefault(entry => string.Equals(entry?.Id, raidId, StringComparison.OrdinalIgnoreCase));
        if (raid?.Prefabs == null || Creatures == null) return Array.Empty<string>();
        return Creatures.Where(creature => creature?.Drops is { Length: > 0 } &&
                raid.Prefabs.Contains(creature.Prefab, StringComparer.OrdinalIgnoreCase))
            .Select(creature => new
            {
                creature.Name,
                Items = creature.Drops.Where(drop => drop != null && drop.BaseChance > 0 && !string.IsNullOrEmpty(drop.Name))
                    .Select(drop => drop.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray()
            }).Where(entry => entry.Items.Length > 0).Take(3)
            .Select(entry => $"{entry.Name} may drop {string.Join(", ", entry.Items)}.").ToArray();
    }
}
