using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace LwcRavens;

internal static class RavenBossSignals
{
    internal sealed class Boss
    {
        public Boss(string name, string location, string pin, string defeatKey, string prefab, int color)
            => (Name, Location, Pin, DefeatKey, Prefab, Color) = (name, location, pin, defeatKey, prefab, color);

        public string Name { get; }
        public string Location { get; }
        public string Pin { get; }
        public string DefeatKey { get; }
        public string Prefab { get; }
        public int Color { get; }
    }

    // Location and pin pairs are taken from Valheim's Vegvisir and boss runestone assets.
    // The Deep North encounter's earlier phases have a separate progression key.
    internal static readonly Boss[] Bosses =
    {
        new("Eikthyr", "Eikthyrnir", "$enemy_eikthyr", "defeated_eikthyr", "Eikthyr", 0x91AB66),
        new("The Elder", "GDKing", "$enemy_gdking", "defeated_gdking", "gd_king", 0xBB945E),
        new("Bonemass", "Bonemass", "$enemy_bonemass", "defeated_bonemass", "Bonemass", 0x9CA94F),
        new("Moder", "Dragonqueen", "$enemy_dragon", "defeated_dragon", "Dragon", 0x80B4D6),
        new("Yagluth", "GoblinKing", "$enemy_goblinking", "defeated_goblinking", "GoblinKing", 0xD58F58),
        new("The Queen", "Mistlands_DvergrBossEntrance1", "$enemy_seekerqueen", "defeated_queen", "SeekerQueen", 0xAB84C8),
        new("Fader", "FaderLocation", "$enemy_fader_codename", "defeated_fader", "Fader", 0xD96B51),
        new("Kall Fimbulbringer", "DN_Bossroom", "$hud_pin_dnboss", "defeated_frozenking_p3", "FrozenKing", 0x7795CB)
    };

    private const string LocationResponse = "RPC_DiscoverLocationResponse";
    private const int BossPin = (int)Minimap.PinType.Boss;
    private static Action<long, Boss>? onReveal;
    private static Action<Boss>? onDefeat;
    private static Action<Boss, ZDOID>? onEncounter;
    private static readonly Lazy<Dictionary<int, Boss>> byPrefab =
        new(() => Bosses.ToDictionary(boss => boss.Prefab.GetStableHashCode()));
    [ThreadStatic] private static Reveal? reveal;

    private sealed class Reveal
    {
        public Reveal(long requester, Boss boss) => (Requester, Boss) = (requester, boss);
        public long Requester { get; }
        public Boss Boss { get; }
        public bool Responded { get; set; }
    }

    public static void HookReveals(Harmony harmony, Action<long, Boss> report)
    {
        var discover = AccessTools.DeclaredMethod(typeof(Game), "RPC_DiscoverClosestLocation",
            new[] { typeof(long), typeof(string), typeof(Vector3), typeof(string), typeof(int), typeof(bool), typeof(bool) });
        var respond = AccessTools.DeclaredMethod(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC),
            new[] { typeof(long), typeof(string), typeof(object[]) });
        if (discover == null || respond == null) throw new MissingMethodException("Valheim boss-location routing");
        harmony.Patch(respond, postfix: new HarmonyMethod(typeof(RavenBossSignals), nameof(ObserveResponse)));
        harmony.Patch(discover, prefix: new HarmonyMethod(typeof(RavenBossSignals), nameof(BeginReveal)),
            finalizer: new HarmonyMethod(typeof(RavenBossSignals), nameof(EndReveal)));
        onReveal = report;
    }

    public static void HookDefeats(Harmony harmony, Action<Boss> report)
    {
        var setKey = AccessTools.DeclaredMethod(typeof(ZoneSystem), "RPC_SetGlobalKey",
            new[] { typeof(long), typeof(string) }) ?? throw new MissingMethodException("Valheim world progression");
        harmony.Patch(setKey, prefix: new HarmonyMethod(typeof(RavenBossSignals), nameof(BeforeSetKey)),
            postfix: new HarmonyMethod(typeof(RavenBossSignals), nameof(AfterSetKey)));
        onDefeat = report;
    }

    public static void HookEncounters(Harmony harmony, Action<Boss, ZDOID> report)
    {
        var deserialize = AccessTools.DeclaredMethod(typeof(ZDO), "Deserialize", new[] { typeof(ZPackage) });
        var setBool = AccessTools.DeclaredMethod(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(bool) });
        if (deserialize == null || setBool == null) throw new MissingMethodException("Valheim boss activation");
        var hooks = typeof(RavenBossSignals);
        harmony.Patch(deserialize, prefix: new HarmonyMethod(hooks, nameof(BeforeSnapshot)),
            postfix: new HarmonyMethod(hooks, nameof(AfterSnapshot)));
        harmony.Patch(setBool, prefix: new HarmonyMethod(hooks, nameof(BeforeBossFlag)),
            postfix: new HarmonyMethod(hooks, nameof(AfterSnapshot)));
        onEncounter = report;
    }

    private static void BeforeSnapshot(ZDO __instance, out bool __state)
    {
        __state = false;
        if (onEncounter == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
        int prefab = __instance.GetPrefab();
        __state = prefab == 0 || byPrefab.Value.ContainsKey(prefab) &&
            !HasActivationFlags(__instance.GetBool(ZDOVars.s_bossCount), __instance.GetBool(ZDOVars.s_alert));
    }

    private static void BeforeBossFlag(ZDO __instance, int __0, bool __1, out bool __state)
    {
        __state = false;
        if (__1 && (__0 == ZDOVars.s_bossCount || __0 == ZDOVars.s_alert)) BeforeSnapshot(__instance, out __state);
    }

    private static void AfterSnapshot(ZDO __instance, bool __state)
    {
        if (!__state || __instance.m_uid.IsNone() || !byPrefab.Value.ContainsKey(__instance.GetPrefab())) return;
        var boss = FindActiveEncounter(__instance.GetPrefab(), __instance.GetBool(ZDOVars.s_bossCount),
            __instance.GetBool(ZDOVars.s_alert));
        if (boss != null) onEncounter?.Invoke(boss, __instance.m_uid);
    }

    internal static Boss? FindActiveEncounter(int prefab, bool counted, bool alerted) =>
        HasActivationFlags(counted, alerted) && byPrefab.Value.TryGetValue(prefab, out var boss) ? boss : null;

    internal static bool HasActivationFlags(bool counted, bool alerted) => counted && alerted;

    private static void BeginReveal(long __0, string __1, string __3, int __4, out Reveal? __state)
    {
        __state = reveal;
        var boss = __4 == BossPin ? Array.Find(Bosses, boss => boss.Location == __1 && boss.Pin == __3) : null;
        reveal = boss == null ? null : new Reveal(__0, boss);
    }

    private static void ObserveResponse(long __0, string __1, object[] __2)
    {
        if (reveal is { } request && request.Requester == __0 && __1 == LocationResponse &&
            __2 is { Length: 4 } && __2[0] is string pin && pin == request.Boss.Pin &&
            __2[1] is int type && type == BossPin)
            request.Responded = true;
    }

    private static void EndReveal(Exception? __exception, Reveal? __state)
    {
        var settled = reveal;
        reveal = __state;
        if (__exception == null && settled is { Responded: true })
            onReveal?.Invoke(settled.Requester, settled.Boss);
    }

    internal static Boss? FindDefeat(string key) => Array.Find(Bosses, boss => boss.DefeatKey == key);

    private static void BeforeSetKey(ZoneSystem __instance, string __1, out Boss? __state)
    {
        __state = FindDefeat(__1);
        if (__state != null && __instance.GetGlobalKey(__state.DefeatKey)) __state = null;
    }

    private static void AfterSetKey(ZoneSystem __instance, Boss? __state)
    {
        if (__state != null && __instance.GetGlobalKey(__state.DefeatKey))
            onDefeat?.Invoke(__state);
    }

    internal static (RavenObservation Observation, string Report) Describe(
        string realm, Boss boss, string? player, string? key)
    {
        string world = Voice.Escape(realm, 80);
        if (player != null)
        {
            var reveal = new RavenObservation(DateTimeOffset.UtcNow, "PlayerBossReveal", player,
                $"The server provided {player} with a location for {boss.Name}.", characterKey: key) { Boss = boss.Name };
            return (reveal, $"🗺️ **{Voice.Escape(player, 60)}** received a location for **{boss.Name}** in **{world}**.");
        }
        var defeat = new RavenObservation(DateTimeOffset.UtcNow, "BossFirstDefeat", boss.Name,
            $"The world recorded its first defeat of {boss.Name}.") { Boss = boss.Name };
        return (defeat, $"🏆 First defeat of **{boss.Name}** recorded in **{world}**.");
    }

    internal static (RavenObservation Observation, string Report) DescribeEncounter(string realm, Boss boss, bool repeat)
    {
        string fact = repeat
            ? $"{boss.Name} became active again in a new encounter. This world has a prior defeat recorded."
            : $"{boss.Name} became active in a boss encounter.";
        var encounter = new RavenObservation(DateTimeOffset.UtcNow, "BossEncounterStart", boss.Name, fact) { Boss = boss.Name };
        string phase = repeat ? "encounter underway again" : "encounter underway";
        return (encounter, $"⚔️ **{boss.Name}** · {phase} in **{Voice.Escape(realm, 80)}**.");
    }
}
