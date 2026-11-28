using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using ItemType = ItemDrop.ItemData.ItemType;

namespace LwcRavens;

internal sealed class VanillaEquipment
{
    internal const string FileName = "vanilla-equipment.json";
    private const string ManifestPrefix = "  path in bundle: Assets/GameElements/Items/";

    public string ValheimVersion { get; set; } = "";
    public Item[] Items { get; set; } = Array.Empty<Item>();

    internal sealed class Item
    {
        public string Prefab { get; set; } = "";
        public string Name { get; set; } = "";
        public string LocalizationKey { get; set; } = "";
        public string ItemType { get; set; } = "";
        public string Category { get; set; } = "";
        public int MaxQuality { get; set; }
        public float Weight { get; set; }
        public string? Skill { get; set; }
        public string? Ammo { get; set; }
        public int? ToolTier { get; set; }
        public Dictionary<string, float>? BaseDamage { get; set; }
        public Dictionary<string, float>? DamagePerUpgrade { get; set; }
        public float? BaseArmor { get; set; }
        public float? ArmorPerUpgrade { get; set; }
        public string[]? DamageModifiers { get; set; }
        public float? BaseBlockArmor { get; set; }
        public float? BlockArmorPerUpgrade { get; set; }
        public float? TimedBlockMultiplier { get; set; }
        public float? DeflectionForce { get; set; }
        public float? MovementModifier { get; set; }
        public string? SetName { get; set; }
        public int? SetSize { get; set; }
        public string? SetEffect { get; set; }
        public string? EquipEffect { get; set; }
    }

    internal static HashSet<string> EquipmentAssets(IEnumerable<string> manifest)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in manifest)
        {
            if (line.StartsWith(ManifestPrefix, StringComparison.OrdinalIgnoreCase) &&
                line.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                names.Add(Path.GetFileNameWithoutExtension(line.Substring(ManifestPrefix.Length)));
        }
        return names;
    }

    internal static string? CategoryOf(ItemType type) => type switch
    {
        ItemType.OneHandedWeapon or ItemType.TwoHandedWeapon or ItemType.TwoHandedWeaponLeft or ItemType.Bow => "weapon",
        ItemType.Helmet or ItemType.Chest or ItemType.Legs or ItemType.Hands or ItemType.Shoulder => "armor",
        ItemType.Shield => "shield",
        ItemType.Tool => "tool",
        ItemType.Torch => "light",
        ItemType.Ammo or ItemType.AmmoNonEquipable => "ammunition",
        ItemType.Utility or ItemType.Trinket => "accessory",
        _ => null
    };

    public static bool Capture(string directory, Action<string> log)
    {
        var database = ObjectDB.instance;
        if (database == null || database.m_items == null || database.m_items.Count == 0) return false;
        string manifest = Path.Combine(Application.dataPath, "StreamingAssets", "SoftRef", "manifest_extended");
        if (!File.Exists(manifest))
        {
            log("Valheim's asset manifest was unavailable for the local equipment atlas.");
            return true;
        }

        try
        {
            var vanilla = EquipmentAssets(File.ReadLines(manifest));
            var items = new List<Item>();
            foreach (var prefab in database.m_items.Where(prefab => prefab != null && vanilla.Contains(prefab.name))
                .OrderBy(prefab => prefab.name, StringComparer.OrdinalIgnoreCase))
            {
                var shared = prefab.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
                if (shared == null || CategoryOf(shared.m_itemType) is not { } category) continue;
                items.Add(Record(prefab, shared, category));
            }
            if (items.Count == 0) return false;
            var atlas = new VanillaEquipment
            {
                ValheimVersion = global::Version.GetVersionString(false),
                Items = items.ToArray()
            };
            Directory.CreateDirectory(directory);
            RavenFiles.Write(Path.Combine(directory, FileName), JsonConvert.SerializeObject(atlas, Formatting.Indented,
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
            log($"Ravens wrote the local equipment atlas ({items.Count} registered vanilla-prefab items).");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log("Ravens could not save the local equipment atlas. Existing equipment notes are still available.");
            return true;
        }
    }

    public static Dictionary<string, string> Read(string directory, string version, Action<string> warn)
    {
        try
        {
            var file = new FileInfo(Path.Combine(directory, FileName));
            if (file.Exists && file.Length <= 1024 * 1024)
            {
                var catalog = JsonConvert.DeserializeObject<VanillaEquipment>(File.ReadAllText(file.FullName));
                if (catalog?.ValheimVersion == version && catalog.Items != null)
                    return catalog.Items.Where(item => item != null && !string.IsNullOrWhiteSpace(item.Prefab) &&
                            !string.IsNullOrWhiteSpace(item.Name))
                        .SelectMany(item => new[] { (Key: item.Prefab, Fact: Describe(item)), (Key: item.Name, Fact: Describe(item)) })
                        .GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                        .Where(group => group.Select(entry => entry.Fact).Distinct(StringComparer.Ordinal).Take(2).Count() == 1)
                        .ToDictionary(group => group.Key, group => group.First().Fact, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            warn("Ravens could not read the local equipment atlas. Existing equipment notes are still available.");
        }
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private static Item Record(GameObject prefab, ItemDrop.ItemData.SharedData shared, string category)
    {
        bool armor = category == "armor";
        bool shield = category == "shield";
        return new Item
        {
            Prefab = prefab.name,
            Name = Localized(shared.m_name) ?? prefab.name,
            LocalizationKey = shared.m_name,
            ItemType = shared.m_itemType.ToString(),
            Category = category,
            MaxQuality = shared.m_maxQuality,
            Weight = shared.m_weight,
            Skill = category is "weapon" or "tool" ? shared.m_skillType.ToString() : null,
            Ammo = string.IsNullOrWhiteSpace(shared.m_ammoType) ? null : shared.m_ammoType,
            ToolTier = category is "weapon" or "tool" ? shared.m_toolTier : null,
            BaseDamage = Damage(shared.m_damages),
            DamagePerUpgrade = Damage(shared.m_damagesPerLevel),
            BaseArmor = armor ? shared.m_armor : null,
            ArmorPerUpgrade = armor ? shared.m_armorPerLevel : null,
            DamageModifiers = shared.m_damageModifiers is { Count: > 0 }
                ? shared.m_damageModifiers.Select(pair => pair.m_type + " " + pair.m_modifier).ToArray() : null,
            BaseBlockArmor = shield ? shared.m_blockPower : null,
            BlockArmorPerUpgrade = shield ? shared.m_blockPowerPerLevel : null,
            TimedBlockMultiplier = shield ? shared.m_timedBlockBonus : null,
            DeflectionForce = shield ? shared.m_deflectionForce : null,
            MovementModifier = shared.m_movementModifier == 0 ? null : shared.m_movementModifier,
            SetName = Localized(shared.m_setName),
            SetSize = shared.m_setSize > 0 ? shared.m_setSize : null,
            SetEffect = Localized(shared.m_setStatusEffect?.m_name),
            EquipEffect = Localized(shared.m_equipStatusEffect?.m_name)
        };
    }

    internal static Dictionary<string, float>? Damage(HitData.DamageTypes damage)
    {
        var values = new[]
        {
            ("generic", damage.m_damage), ("blunt", damage.m_blunt), ("slash", damage.m_slash),
            ("pierce", damage.m_pierce), ("chop", damage.m_chop), ("pickaxe", damage.m_pickaxe),
            ("fire", damage.m_fire), ("frost", damage.m_frost), ("lightning", damage.m_lightning),
            ("poison", damage.m_poison), ("spirit", damage.m_spirit), ("non-player", damage.m_nonPlayer)
        }.Where(entry => entry.Item2 > 0 && !float.IsInfinity(entry.Item2)).ToDictionary(entry => entry.Item1, entry => entry.Item2);
        return values.Count == 0 ? null : values;
    }

    private static string? Localized(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        string value = Localization.instance?.Localize(label) ?? label!;
        return value.Length == 0 || value.StartsWith("$", StringComparison.Ordinal) ? null : value;
    }

    private static string Describe(Item item)
    {
        var traits = new List<string>(4);
        if (item.BaseDamage is { Count: > 0 } damage) traits.Add("base damage: " + string.Join(", ", damage.Keys));
        if (item.BaseArmor is { } armor) traits.Add("base armor " + armor.ToString("0.##", CultureInfo.InvariantCulture));
        if (item.BaseBlockArmor is { } block) traits.Add("base block armor " + block.ToString("0.##", CultureInfo.InvariantCulture));
        if (item.DamageModifiers is { Length: > 0 } modifiers) traits.Add(string.Join(", ", modifiers.Take(3)));
        if (!string.IsNullOrEmpty(item.EquipEffect)) traits.Add("equip effect " + item.EquipEffect);
        string details = traits.Count == 0 ? "" : "; " + string.Join("; ", traits);
        return $"{item.Name} is a registered {item.Category}{details}.";
    }
}
