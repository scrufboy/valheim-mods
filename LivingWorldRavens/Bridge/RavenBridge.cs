using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace LwcRavens;

[BepInPlugin("lwc.valheim.ravens.preview", "LWC Ravens Preview", "0.6.21")]
[BepInDependency("nwesterhausen.DiscordConnector")]
public sealed class RavenBridge : BaseUnityPlugin
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly object RaidLock = new();
    private static readonly Queue<(ZNet Host, RavenObservation Event)> observations = new();
    private const string WorldMilestones = "world";
    private static string raid = "";
    private static string phase = "";
    private static ZNet? raidHost;
    private static string icons = "";
    private static IReadOnlyDictionary<string, string> characterPronouns = CharacterPronouns.ParseOverrides("");
    private static string relayStamp = "";
    private static RavenChatter? chatter;
    [ThreadStatic] private static RavenObservation? reportingPlayer;
    [ThreadStatic] private static object? reportingRaid;
    [ThreadStatic] private static bool replayingReport;
    [ThreadStatic] private static RaidCards.Card? replayingRaidCard;
    private static bool raidCardsEnabled;
    private static bool deathCardsEnabled;
    private static MethodInfo? replayReport;
    private static PropertyInfo? payloadContent;
    private static PropertyInfo? payloadEmbeds;
    private static readonly MethodInfo? readDay = AccessTools.Method(typeof(EnvMan), "GetCurrentDay");
    private static readonly FieldInfo? raidRealmName = typeof(ZNet).GetField("m_ServerName",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    private static bool journalEnabled;
    private static object? connectorConfig;
    private readonly EmoteTracker emotes = new();
    private RavenPortalTravel portalTravel = new();
    private readonly RavenPlayerWatch playerWatch = new();
    private float nextPlayerWatch;
    private bool reportSleep;
    private RavenRealmMap? realmMap;
    private readonly Dictionary<long, string> ready = new();
    private readonly Queue<(long World, RavenBossSignals.Boss Boss, string? Player, string? Key)> pendingBosses = new();
    private readonly Queue<(long World, RavenBossSignals.Boss Boss, ZDOID Instance, bool Repeat)> pendingEncounters = new();
    private readonly HashSet<ZDOID> announcedEncounters = new();
    private readonly ScoutSnapshot snapshot = new();
    private string? stateFile;
    private string? inbox;
    private MethodInfo? emoteSender;
    private Action<string>? milestoneSender;
    private bool reportBiomes;
    private bool reportPortals;
    private bool reportMapUpdates;
    private ConfigEntry<bool>? biomeSetting, portalSetting, cartographySetting;
    private ConfigEntry<string>? ollamaModelSetting;
    private (DateTime Modified, long Length)? settingsVersion;
    private float nextSettingsRead;
    private bool warnedSettings;
    private bool reportBossDefeats;
    private bool bossCardsEnabled;
    private bool bossBaselineReady;
    private bool reportedBossError;
    private RavenJournal? journal;
    private RavenDialogueAudit? dialogueAudit;
    private RavenKnowledge? knowledge;
    private string? journalDirectory;
    private string? referenceDirectory;
    private long journalWorldId;
    private ZNet? journalHost;
    private int journalCapacity;
    private float nextJournalSave;
    private float nextAtlasAttempt;
    private bool atlasWritten;
    private bool equipmentWritten;
    private bool reportedMemoryError;
    private bool reportEmotes;
    private bool reportedError;
    private float nextPoll;
    private float nextSnapshot;
    private float nextBiomeSample;
    private float nextTravelSample;

    private void Awake()
    {
        bool enabled = Config.Bind("Bridge", "Enabled", false,
            "Enable this instance when launched by a dedicated-server manager.").Value;
        string configuredPath = Config.Bind("Bridge", "State File", "",
            "Optional absolute path to the scout snapshot. Blank uses this server's BepInEx config directory.").Value;
        bool allowAnnouncements = Config.Bind("Bridge", "Allow Discord Announcements", false,
            "Enable the local inbox for authorized Discord-to-game announcements.").Value;
        muninHudSeconds = Config.Bind("Bridge", "Munin HUD Seconds", RavenAnnouncementHold.DefaultSeconds,
            new ConfigDescription("Approximate center HUD duration for new Munin say and tell messages. Reloads after save.",
                new AcceptableValueRange<int>(RavenAnnouncementHold.MinimumSeconds, RavenAnnouncementHold.MaximumSeconds)));
        var environmentPath = Environment.GetEnvironmentVariable("LWC_RAVENS_STATE");
        if (!enabled && string.IsNullOrWhiteSpace(environmentPath)) return;
        stateFile = !string.IsNullOrWhiteSpace(environmentPath) ? environmentPath
            : !string.IsNullOrWhiteSpace(configuredPath) ? configuredPath
            : Path.Combine(Paths.ConfigPath, "lwc-ravens", "scout.json");
        stateFile = Path.GetFullPath(stateFile);
        var stateDirectory = Path.GetDirectoryName(stateFile)!;
        Directory.CreateDirectory(stateDirectory);
        if (allowAnnouncements || Environment.GetEnvironmentVariable("LWC_RAVENS_TELL") == "1")
        {
            inbox = Path.Combine(stateDirectory, "inbox");
            Directory.CreateDirectory(inbox);
        }
        icons = Config.Bind("Discord", "Player Emoji", "",
            "Optional name=<:emoji:id> pairs separated by semicolons. Otherwise the character gets a stable gear symbol.").Value;
        characterPronouns = CharacterPronouns.ParseOverrides(Config.Bind("Dialogue", "Character Pronouns", "",
            "Optional character overrides, e.g. Astrid=she;Leif=he;Eira=they. Others use their synchronized body model.").Value);
        reportEmotes = Config.Bind("Discord", "Report Emotes", false,
            "Send recognized emote starts to the connector Other webhook route.").Value;
        relayStamp = Guid.NewGuid().ToString("N");
        var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos["nwesterhausen.DiscordConnector"].Instance;
        var connector = plugin.GetType().Assembly;
        connectorConfig = AccessTools.Field(plugin.GetType(), "StaticConfig")?.GetValue(null)
            ?? AccessTools.Property(plugin.GetType(), "StaticConfig")?.GetValue(null);
        var hooks = new Harmony("lwc.valheim.ravens.preview");
        TryHook(() => RavenPhraseRotation.Hook(hooks, connector), "authored phrase rotation");
        TryHook(() => HookDialogue(hooks, connector), "player dialogue");
        TryHook(() => HookRaids(hooks, connector), "raid transitions");
        TryHook(ConfigureMemory, "realm journal and references");
        TryHook(() => ConfigureReportPipeline(hooks, connector), "Discord report hooks");
        TryHook(() => ConfigureRaidCards(hooks, connector), "Discord raid cards");
        TryHook(() => ConfigureChatter(connector), "Ollama reporting");
        biomeSetting = Config.Bind("Discord", "Report Biome Discoveries", true,
            "Journal and report a character's first stable observation in a new biome on this realm. Reloads after save.");
        portalSetting = Config.Bind("Discord", "Report Portal Journeys", true,
            "Report strong portal matches from synchronized arrival and departure positions. Reloads after save.");
        cartographySetting = Config.Bind("Discord", "Report Cartography Updates", true,
            "Report changes to shared cartography tables without publishing pins or coordinates. Reloads after save.");
        (reportBiomes, reportPortals, reportMapUpdates) = (biomeSetting.Value, portalSetting.Value, cartographySetting.Value);
        bool reportBossReveals = Config.Bind("Discord", "Report Boss Reveals", true,
            "Report a character's first successful boss-location reveal in this realm. Uses the Connector Other route.").Value;
        reportBossDefeats = Config.Bind("Discord", "Report First Boss Defeats", true,
            "Report the first time this world's progression marks each Forsaken defeated. Uses the Connector Other route.").Value;
        reportSleep = Config.Bind("Discord", "Report Realm Sleep", true,
            "Post once when the server starts a sleep skip. Individual bed transitions remain in the journal.").Value;
        bool reportEncounters = Config.Bind("Discord", "Report Boss Encounter Starts", true,
            "Report when a recognized Forsaken instance first becomes active. Uses the Connector Other route.").Value;
        if (journalEnabled)
        {
            var sender = AccessTools.Method(connector.GetType("DiscordConnector.DiscordApi"), "SendMessage", new[] { typeof(string) });
            if (sender != null) milestoneSender = message => sender.Invoke(null, new object[] { message });
        }
        if (journalEnabled && milestoneSender != null)
        {
            TryHook(() => RavenRealmMap.Hook(hooks, (table, before, after) => realmMap?.Observe(table, before, after)),
                "shared cartography");
            if (reportBossReveals)
                TryHook(() => RavenBossSignals.HookReveals(hooks,
                    (requester, boss) => CaptureBossSignal(() => QueueBossReveal(requester, boss))), "boss-location reveals");
            if (reportBossDefeats)
                TryHook(() => RavenBossSignals.HookDefeats(hooks,
                    boss => CaptureBossSignal(() => QueueBossMilestone(boss))), "first boss defeats");
            if (reportEncounters)
                TryHook(() => RavenBossSignals.HookEncounters(hooks,
                    (boss, id) => CaptureBossSignal(() => QueueBossEncounter(boss, id))), "boss encounter starts");
        }
        if (journalEnabled)
        {
            TryHook(HookSleep, "server sleep announcements");
            TryHook(HookKillCredits, "server-issued encounter credits");
        }
        if (reportEmotes)
        {
            emoteSender = AccessTools.Method(connector.GetType("DiscordConnector.DiscordApi"), "SendMessage", new[] { typeof(string) });
            if (emoteSender == null || connectorConfig == null)
            {
                reportEmotes = false;
                Logger.LogWarning("Emote feed disabled because the connector's sender or mute settings could not be found.");
            }
        }
        Logger.LogInfo("Ravens preview ready. Scout writes to the local instance state.");
    }

    private void RefreshReportSettings(float now)
    {
        if (now < nextSettingsRead || biomeSetting == null || portalSetting == null || cartographySetting == null) return;
        nextSettingsRead = now + 2f;
        try
        {
            var file = new FileInfo(Config.ConfigFilePath);
            if (!file.Exists || file.Length == 0) return;
            var version = (file.LastWriteTimeUtc, file.Length);
            if (version == settingsVersion) return;
            Config.Reload();
            settingsVersion = version;
            (reportBiomes, reportPortals, reportMapUpdates) = (biomeSetting.Value, portalSetting.Value, cartographySetting.Value);
            if (ollamaModelSetting != null && chatter?.TryChangeModel(ollamaModelSetting.Value) == true)
                Logger.LogInfo("Ravens reloaded the Ollama model setting for the next reply.");
            warnedSettings = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!warnedSettings) Logger.LogWarning("Ravens could not reload reporting settings. Using the last readable settings.");
            warnedSettings = true;
        }
    }

    private void TryHook(Action install, string feature)
    {
        try { install(); }
        catch (Exception error) { Logger.LogWarning($"Ravens preview {feature}: {error.GetBaseException().Message}"); }
    }

    private void ConfigureMemory()
    {
        string directory = Path.Combine(Paths.ConfigPath, "lwc-ravens");
        journalDirectory = Path.Combine(directory, "journal");
        journalEnabled = Config.Bind("Journal", "Enabled", true,
            "Remember supported world events in a local journal for this Valheim world.").Value;
        journalCapacity = Config.Bind("Journal", "Entries to Keep", 512,
            new BepInEx.Configuration.ConfigDescription("Maximum saved observations per world.",
                new BepInEx.Configuration.AcceptableValueRange<int>(32, 2048))).Value;
        bool online = Config.Bind("Knowledge", "Search Official News", false,
            "Refresh local research notes from the public official Valheim Steam announcement feed.").Value;
        string subjects = Config.Bind("Knowledge", "Research Topics", "",
            "Extra named subjects to find in official announcements. Separate subjects with semicolons.").Value;
        referenceDirectory = Path.Combine(directory, "reference");
        knowledge = new RavenKnowledge(referenceDirectory, online, subjects,
            warning => Logger.LogWarning(warning));
    }

    private static void ConfigureReportPipeline(Harmony harmony, Assembly connector)
    {
        var payload = connector.GetType("DiscordConnector.DiscordExecuteWebhook", true)!;
        payloadContent = AccessTools.Property(payload, "content") ?? throw new MissingMemberException(payload.FullName, "content");
        payloadEmbeds = AccessTools.Property(payload, "embeds") ?? throw new MissingMemberException(payload.FullName, "embeds");
        var send = AccessTools.Method(payload, "SendFor") ?? throw new MissingMethodException(payload.FullName, "SendFor");
        harmony.Patch(send, prefix: new HarmonyMethod(typeof(RavenBridge), nameof(ReportPrefix)),
            finalizer: new HarmonyMethod(typeof(RavenBridge), nameof(RestoreRaidCard)));
        replayReport = send;
    }

    private void ConfigureRaidCards(Harmony harmony, Assembly connector)
    {
        bool raids = Config.Bind("Discord", "Raid Cards", true,
            "Post an illustrated Discord card before the existing raid report.").Value;
        bool deaths = Config.Bind("Discord", "Death Cards", true,
            "Post a tombstone card before the existing player death report.").Value;
        bool bosses = Config.Bind("Discord", "Boss Cards", true,
            "Use cards for boss encounter starts and first world defeats.").Value;
        bool illustrated = Config.Bind("Discord", "Illustrated Raven Dialogue", true,
            "Use local raven artwork to illustrate raid and death cards.").Value;
        if ((!raids && !deaths && !bosses) || replayReport == null) return;
        string art = Path.Combine(Paths.ConfigPath, "lwc-ravens", "card-art");
        RaidCards.Hook(harmony, connector, art, illustrated, warning => Logger.LogWarning(warning));
        raidCardsEnabled = raids;
        deathCardsEnabled = deaths && RaidCards.HasTombstone;
        bossCardsEnabled = bosses;
        Logger.LogInfo($"Discord event cards ready (raids: {raidCardsEnabled}, deaths: {deathCardsEnabled}).");
    }

    private void ConfigureChatter(Assembly connector)
    {
        bool enabled = Config.Bind("Ollama", "Enabled", false,
            "Let the ravens occasionally discuss a confirmed game event in Discord.").Value;
        string address = Config.Bind("Ollama", "Address", "http://127.0.0.1:11434",
            "Base URL of the Ollama server used for optional raven dialogue.").Value;
        ollamaModelSetting = Config.Bind("Ollama", "Model", "qwen2.5:3b",
            "Installed Ollama model tag. Saving a new tag applies to the next reply.");
        string model = ollamaModelSetting.Value.Trim();
        int cooldown = Config.Bind("Ollama", "Cooldown Seconds", 45,
            new BepInEx.Configuration.ConfigDescription("Retry delay after a failed generation. Also the minimum gap before a quiet remark.",
                new BepInEx.Configuration.AcceptableValueRange<int>(30, 3600))).Value;
        bool quiet = Config.Bind("Ollama", "Quiet Remarks", true,
            "Occasionally let the ravens speak during quiet time. Uses the Connector Other route.").Value;
        if (!enabled || replayReport == null) return;

        if (!Uri.TryCreate(address, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps) ||
            baseUri.UserInfo.Length != 0 || baseUri.Query.Length != 0 || baseUri.Fragment.Length != 0 || model.Length == 0)
            throw new InvalidOperationException("Set a valid Ollama address and model to enable chatter.");

        Action<string>? sendQuiet = null;
        if (quiet)
        {
            var sender = AccessTools.Method(connector.GetType("DiscordConnector.DiscordApi"), "SendMessage", new[] { typeof(string) });
            if (sender != null) sendQuiet = message => sender.Invoke(null, new object[] { message });
            else Logger.LogWarning("Raven remarks need the Discord Connector Other route.");
        }
        chatter = new RavenChatter(new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/api/chat"), model, cooldown,
            knowledge?.VoiceGuide ?? "", warning => Logger.LogWarning(warning), sendQuiet)
        {
            Banter = new RavenBanterBank(referenceDirectory ?? Path.Combine(Paths.ConfigPath, "lwc-ravens", "reference"),
                warning => Logger.LogWarning(warning)),
            Review = (route, outcome, detail, draft) =>
            {
                Logger.LogInfo($"Ravens dialogue {route}: {outcome}, {detail}.");
                dialogueAudit?.Record(route, outcome, detail, draft);
            }
        };
        chatter.LoadPhrasebook(Path.Combine(Paths.ConfigPath, "games.nwest.valheim.discordconnector", "discordconnector-messages.cfg"));
        Logger.LogInfo("Ollama is part of the existing Discord reporting path.");
    }

    private static void HookDialogue(Harmony harmony, Assembly connector)
    {
        var hooks = typeof(RavenBridge);
        var handler = connector.GetType("DiscordConnector.Handlers", true);
        var formatters = AccessTools.GetDeclaredMethods(handler)
            .Where(method => method.Name == "FinalizeFormattingAndSend").ToArray();
        var shout = formatters.Single(method => method.GetParameters().Any(parameter => parameter.Name == "text"));
        var player = formatters.Single(method => method.GetParameters().Length == 6);
        harmony.Patch(shout, prefix: new HarmonyMethod(hooks, nameof(ShoutPrefix)),
            finalizer: new HarmonyMethod(hooks, nameof(RestorePlayerReport)));
        harmony.Patch(player, prefix: new HarmonyMethod(hooks, nameof(PlayerPrefix)),
            finalizer: new HarmonyMethod(hooks, nameof(RestorePlayerReport)));
        var voices = connector.GetType("DiscordConnector.MuninRaidVoice", true);
        harmony.Patch(AccessTools.Method(voices, "Pick"),
            postfix: new HarmonyMethod(typeof(RaidLines), nameof(RaidLines.Revise)));
    }

    private static void HookRaids(Harmony harmony, Assembly connector)
    {
        var watcher = connector.GetType("DiscordConnector.EventWatcher", true);
        foreach (string eventName in new[] { "Start", "Paused", "Resumed", "Stop" })
        {
            var trigger = AccessTools.Method(watcher, "TriggerEvent" + eventName)
                ?? throw new MissingMethodException(watcher.FullName, eventName);
            harmony.Patch(trigger, prefix: new HarmonyMethod(typeof(RavenBridge), nameof(RaidReportScope)),
                postfix: new HarmonyMethod(typeof(RavenBridge), nameof(RaidTransition)),
                finalizer: new HarmonyMethod(typeof(RavenBridge), nameof(RestoreRaidReport)));
        }
    }

    private static void ShoutPrefix(ZNetPeer peer, ref string preFormattedMessage, string text, object[] __args,
        out RavenObservation? __state)
    {
        __state = reportingPlayer;
        reportingPlayer = null;
        if (string.IsNullOrWhiteSpace(preFormattedMessage) || string.IsNullOrWhiteSpace(text)) return;
        string name = peer.m_playerName;
        string? route = __args[6].ToString();
        bool first = route == "PlayerFirstShout";
        preFormattedMessage = Voice.Shout(name, text, first, icons);
        if (route is not ("PlayerShout" or "PlayerFirstShout") || IsMuted(name)) return;
        reportingPlayer = new RavenObservation(DateTimeOffset.UtcNow, route, name,
            name + (first ? " made their first shout." : " shouted."),
            characterKey: CharacterKey(__args[1] as string, name));
    }

    private static void PlayerPrefix(ZNetPeer peer, ref string preFormattedMessage, Vector3 pos, object[] __args,
        out RavenObservation? __state)
    {
        __state = reportingPlayer;
        reportingPlayer = null;
        if (string.IsNullOrWhiteSpace(preFormattedMessage)) return;
        string name = peer.m_playerName;
        if (CharacterPronouns.HasTokens(preFormattedMessage))
        {
            characterPronouns.TryGetValue(name, out var preference);
            int? model = ZDOMan.instance?.GetZDO(peer.m_characterID)?.GetInt(ZDOVars.s_modelIndex, -1);
            preFormattedMessage = CharacterPronouns.Choose(model, preference).Render(preFormattedMessage);
        }
        preFormattedMessage = Voice.Icon(name, icons) + " " +
            preFormattedMessage.Replace("%PLAYER_NAME%", Voice.Escape(name, 60));
        string? kind = __args[5].ToString();
        bool death = kind is "PlayerDeath" or "PlayerFirstDeath";
        if (death)
            preFormattedMessage = Voice.MarkDeath(preFormattedMessage);
        if ((journalEnabled || chatter != null || (death && deathCardsEnabled)) && !IsMuted(name))
        {
            string? fact = kind switch
            {
                "PlayerFirstJoin" => name + " made their first recorded arrival.",
                "PlayerJoin" => name + " arrived in the realm.",
                "PlayerFirstLeave" or "PlayerLeave" => name + " left the realm.",
                "PlayerFirstDeath" => name + " had their first recorded death in this realm.",
                "PlayerDeath" => name + " died.",
                "PlayerFirstPing" => name + " marked the map for the first time on record.",
                "PlayerPing" => name + " marked the map.",
                _ => null
            };
            if (fact != null)
            {
                var loadout = ReadVisibleLoadout(peer);
                var observation = new RavenObservation(DateTimeOffset.UtcNow, kind!, name, fact,
                    loadout.Names, CharacterKey(__args[1] as string, name), loadout.Slots, loadout.Mechanics);
                reportingPlayer = observation;
                if (kind is not ("PlayerPing" or "PlayerFirstPing")) Observe(observation);
            }
        }
        if (kind != "PlayerPing" && kind != "PlayerFirstPing") return;
        var world = WorldGenerator.instance;
        if (world == null || float.IsNaN(pos.x) || float.IsNaN(pos.z)
            || Math.Abs(pos.x) > 10500 || Math.Abs(pos.z) > 10500) return;
        string biome = world.GetBiome(pos).ToString();
        if (biome == "None" || biome.Length == 0) return;
        if (biome == "BlackForest") biome = "Black Forest";
        if (biome == "DeepNorth") biome = "Deep North";
        preFormattedMessage += "\n\n🧭 *Map mark in " + biome + ".*";
        if (reportingPlayer is { } ping)
            reportingPlayer = new RavenObservation(ping.ObservedAt, ping.Route, ping.Subject,
                ping.Fact.TrimEnd('.') + " in " + biome + ".", ping.Gear, ping.CharacterKey, ping.Equipment, ping.PrefabMechanics);
    }

    private static void RestorePlayerReport(RavenObservation? __state) => reportingPlayer = __state;

    private static void RaidReportScope(object __instance, out object? __state)
    {
        __state = reportingRaid;
        reportingRaid = __instance;
    }

    private static void RestoreRaidReport(object? __state) => reportingRaid = __state;

    private static void RestoreRaidCard(RaidCards.Card? __state) => RaidCards.Current = __state;

    private static bool ReportPrefix(object __instance, object __0, out RaidCards.Card? __state)
    {
        __state = RaidCards.Current;
        RaidCards.Current = null;
        if (replayingReport)
        {
            RaidCards.Current = replayingRaidCard;
            return true;
        }
        try
        {
            string? route = __0.ToString();
            if (route == null) return true;
            if (route == "Other" && __state is { SinglePost: true })
            {
                RaidCards.Current = __state;
                return true;
            }
            RavenObservation? fact = null;
            bool isRaid = raidCardsEnabled && route is "EventStart" or "EventStop" or "EventPaused" or "EventResumed";
            bool isDeath = deathCardsEnabled && route is "PlayerDeath" or "PlayerFirstDeath";
            if (isRaid || isDeath)
            {
                fact = ReportFact(route);
                if (fact != null)
                {
                    string? realm = raidRealmName?.GetValue(null) as string;
                    if (string.IsNullOrWhiteSpace(realm)) realm = ZNet.instance?.GetWorldName() ?? "";
                    RaidCards.Current = isDeath ? RaidCards.ForDeath(fact, realm)
                        : RaidCards.For(fact, realm, ReadGameRaidTitle(fact.Subject, route == "EventStop"));
                }
            }
            var current = chatter;
            bool newDay = route == "NewDayNumber";
            if (current == null && !newDay) return true;
            bool ending = route is "ServerStop" or "ServerShutdown";
            if (ending) current?.Flush();
            else if (!newDay && ZNet.GetWorldIfIsHost() == null) return true;
            if (route.StartsWith("Player", StringComparison.Ordinal) || route.StartsWith("Event", StringComparison.Ordinal))
                current?.MarkActivity();
            object target = __instance;
            var text = payloadContent!;
            var embeds = payloadEmbeds!.GetValue(__instance) as IList;
            if (embeds != null && embeds.Count > 0)
            {
                if (embeds.Count != 1 || embeds[0] == null) return true;
                target = embeds[0]!;
                text = AccessTools.Property(target.GetType(), "description");
            }
            if (text == null || !text.CanWrite) return true;
            string original = text.GetValue(target) as string ?? "";
            if (original.Length == 0 && embeds?.Count != 1) return true;
            int limit = embeds?.Count == 1 ? 4096 : 2000;
            if (newDay && original.Length != 0)
            {
                string marked = Voice.MarkNewDay(original);
                if (marked != original && marked.Length <= limit)
                {
                    text.SetValue(target, marked);
                    original = marked;
                }
            }
            if (current == null || (newDay && ZNet.GetWorldIfIsHost() == null)) return true;
            fact ??= ReportFact(route);
            if (fact == null) return true;
            if (route is "NewDayNumber" or "ServerLaunch" or "ServerStart" or "ServerSave" or "ServerStop" or "ServerShutdown")
                Observe(fact);
            if (ending)
            {
                var farewell = route == "ServerShutdown" ? current.PreparedFarewell() : null;
                if (farewell != null) text.SetValue(target, RavenChatter.Append(original, farewell, limit));
                return true;
            }
            var card = RaidCards.Current;
            return !current.Offer(fact, original, reply =>
            {
                replayingReport = true;
                replayingRaidCard = card;
                try
                {
                    if (reply != null && !RaidCards.TryIllustrate(card, reply))
                    {
                        try
                        {
                            text.SetValue(target, RavenChatter.Append(original, reply, limit));
                        }
                        catch (Exception) { /* Replay the original if the connector cannot update the payload. */ }
                    }
                    replayReport!.Invoke(__instance, new[] { __0 });
                }
                finally
                {
                    replayingRaidCard = null;
                    replayingReport = false;
                }
            });
        }
        catch (Exception) { return true; }
    }

    private static string? ReadGameRaidTitle(string id, bool ending)
    {
        var raid = RandEventSystem.instance?.m_events?.FirstOrDefault(entry => entry.m_name == id);
        string? text = ending ? raid?.m_endMessage : raid?.m_startMessage;
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!text.StartsWith("$", StringComparison.Ordinal)) return text;
        string? localized = Localization.instance?.Localize(text);
        return string.IsNullOrWhiteSpace(localized) || localized.StartsWith("$", StringComparison.Ordinal)
            || localized.StartsWith("[", StringComparison.Ordinal) ? null : localized;
    }

    private static RavenObservation? ReportFact(string route)
    {
        if (reportingPlayer?.Route == route) return reportingPlayer;
        var now = DateTimeOffset.UtcNow;
        if (route is "EventStart" or "EventStop" or "EventPaused" or "EventResumed")
        {
            var watcher = reportingRaid;
            string? id = watcher == null ? null : AccessTools.Field(watcher.GetType(), "MuninRaidId")?.GetValue(watcher) as string;
            string action = route switch
            {
                "EventStart" => "began", "EventStop" => "ended", "EventPaused" => "paused", _ => "resumed"
            };
            return string.IsNullOrEmpty(id) ? new RavenObservation(now, route, "", $"A raid {action}.")
                : new RavenObservation(now, route, id, $"Raid {action} · {RaidLines.Title(id)}.");
        }
        int? day = route == "NewDayNumber" ? ReadDay() : null;
        string? fact = route switch
        {
            "NewDayNumber" when day != null => "Day " + day + " has begun.",
            "NewDayNumber" => "A new day has begun.",
            "ServerLaunch" => "The server is launching.",
            "ServerStart" => "The realm has loaded.",
            "ServerSave" => "The realm saved.",
            "ServerStop" => "The realm is shutting down.",
            "ServerShutdown" => "The realm has shut down.",
            _ => null
        };
        return fact == null ? null : new RavenObservation(now, route, route, fact) { GameDay = day };
    }

    private static int? ReadDay() => EnvMan.instance != null && readDay?.Invoke(EnvMan.instance, null) is int day && day > 0
        ? day : null;

    private static string? CharacterKey(string? account, string name)
    {
        var world = ZNet.GetWorldIfIsHost();
        if (string.IsNullOrWhiteSpace(account) || world == null) return null;
        using var sha = SHA256.Create();
        var digest = sha.ComputeHash(Utf8.GetBytes(world.m_uid + "\n" + account + "\n" + name));
        return BitConverter.ToString(digest).Replace("-", "");
    }

    private static readonly (int Slot, string Label, bool Held)[] VisibleSlots =
    {
        (ZDOVars.s_leftItem, "Left hand", true),
        (ZDOVars.s_rightItem, "Right hand", true),
        (ZDOVars.s_helmetItem, "Head", false),
        (ZDOVars.s_chestItem, "Chest", false),
        (ZDOVars.s_legItem, "Legs", false),
        (ZDOVars.s_shoulderItem, "Shoulders", false),
        (ZDOVars.s_utilityItem, "Utility", false)
    };

    private static (string[] Names, string[] Slots, string[] Mechanics) ReadVisibleLoadout(ZNetPeer peer)
    {
        var data = ZDOMan.instance?.GetZDO(peer.m_characterID);
        var scene = ZNetScene.instance;
        if (data == null || scene == null) return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var equipment = new List<string>(VisibleSlots.Length);
        var mechanics = new List<string>(2);
        foreach (var (slot, label, held) in VisibleSlots)
        {
            int item = data.GetInt(slot, 0);
            if (item == 0) continue;
            var prefab = scene.GetPrefab(item);
            var shared = prefab?.GetComponent<ItemDrop>()?.m_itemData.m_shared;
            if (string.IsNullOrEmpty(shared?.m_name)) continue;
            string name = Localization.instance?.Localize(shared!.m_name) ?? prefab!.name;
            names.Add(name);
            equipment.Add(label + ": " + name);
            if (!held) continue;
            var damage = shared!.m_damages;
            var types = new[]
            {
                ("blunt", damage.m_blunt), ("slash", damage.m_slash), ("pierce", damage.m_pierce),
                ("chop", damage.m_chop), ("pickaxe", damage.m_pickaxe), ("fire", damage.m_fire),
                ("frost", damage.m_frost), ("lightning", damage.m_lightning),
                ("poison", damage.m_poison), ("spirit", damage.m_spirit)
            }.Where(entry => entry.Item2 > 0).Select(entry => entry.Item1).ToArray();
            if (types.Length > 0) mechanics.Add(name + " has these base damage types: " + string.Join(", ", types) + ".");
        }
        return (names.ToArray(), equipment.ToArray(), mechanics.Distinct().ToArray());
    }

    private static RavenObservation[] ReadQuietPlayers(ZNet network)
    {
        var observed = new List<RavenObservation>();
        var world = WorldGenerator.instance;
        if (world == null) return Array.Empty<RavenObservation>();
        var now = DateTimeOffset.UtcNow;
        foreach (var peer in network.GetPeers())
        {
            if (!peer.IsReady() || string.IsNullOrWhiteSpace(peer.m_playerName) || IsMuted(peer.m_playerName)) continue;
            var data = ZDOMan.instance?.GetZDO(peer.m_characterID);
            if (data == null) continue;
            string biome = ReadBiome(world, data.GetPosition());
            string? key = CharacterKey(peer.m_socket.GetHostName(), peer.m_playerName);
            if (biome.Length == 0 || key == null) continue;
            var gear = ReadVisibleLoadout(peer);
            string fact = peer.m_playerName + " is in " + biome + ".";
            if (data.GetBool(ZDOVars.s_inBed)) fact += " Their character is in bed.";
            observed.Add(new RavenObservation(now, "PlayerBiomeCheckIn", peer.m_playerName, fact, gear.Names,
                key, gear.Slots, gear.Mechanics) { Biome = biome });
        }
        return observed.ToArray();
    }

    private static bool ValidPosition(Vector3 point) =>
        !float.IsNaN(point.y) && !float.IsInfinity(point.y) && Math.Abs(point.x) <= 10500 && Math.Abs(point.z) <= 10500;

    private static string ReadBiome(WorldGenerator world, Vector3 point) =>
        !ValidPosition(point) ? "" : world.GetBiome(point) switch
            {
                Heightmap.Biome.Meadows => "Meadows",
                Heightmap.Biome.BlackForest => "Black Forest",
                Heightmap.Biome.Swamp => "Swamp",
                Heightmap.Biome.Mountain => "Mountains",
                Heightmap.Biome.Plains => "Plains",
                Heightmap.Biome.Ocean => "Ocean",
                Heightmap.Biome.Mistlands => "Mistlands",
                Heightmap.Biome.AshLands => "Ashlands",
                Heightmap.Biome.DeepNorth => "Deep North",
                _ => ""
            };

    private static void RaidTransition(object __instance, MethodBase __originalMethod)
    {
        var network = ZNet.instance;
        if (network == null || !network.IsServer()) return;
        var field = AccessTools.Field(__instance.GetType(), "MuninRaidId");
        string id = (string?)field?.GetValue(__instance) ?? "";
        string nextPhase = __originalMethod.Name.Substring("TriggerEvent".Length);
        string raidId;
        lock (RaidLock)
        {
            if (!ReferenceEquals(raidHost, network))
            {
                raidHost = network;
                raid = "";
                phase = "";
            }
            if (phase == nextPhase && (string.IsNullOrEmpty(id) || raid == id)) return;
            if (!string.IsNullOrEmpty(id)) raid = id;
            phase = nextPhase;
            raidId = raid;
        }
        if (raidId.Length == 0) return;
        string? transition = nextPhase switch
        {
            "Start" when id.Length > 0 => "A raid began: ",
            "Paused" => "A raid paused: ",
            "Resumed" => "A raid resumed: ",
            "Stop" => "A raid ended: ",
            _ => null
        };
        if (transition != null) Observe(new RavenObservation(DateTimeOffset.UtcNow, "Event" + nextPhase, raidId,
            transition + RaidLines.Title(raidId) + "."));
    }

    private static void Observe(RavenObservation observation)
    {
        if (!journalEnabled && chatter == null) return;
        var network = ZNet.instance;
        if (network == null || !network.IsServer()) return;
        lock (observations)
        {
            if (observations.Count >= 128) observations.Dequeue();
            observations.Enqueue((network, observation));
        }
    }

    private void Update()
    {
        if (stateFile == null || Time.realtimeSinceStartup < nextPoll) return;
        var network = ZNet.instance;
        if (network == null || !network.IsServer()) return;
        nextPoll = Time.realtimeSinceStartup + 0.5f;
        try
        {
            ready.Clear();
            foreach (var peer in network.GetPeers())
            {
                if (!peer.IsReady() || string.IsNullOrWhiteSpace(peer.m_playerName)) continue;
                ready[peer.m_uid] = peer.m_playerName;
                if (reportEmotes) CheckEmote(peer);
            }
            if (reportEmotes) emotes.Prune(ready.Keys);
            try
            {
                UpdateMemory(network, Time.realtimeSinceStartup);
                reportedMemoryError = false;
            }
            catch (Exception error)
            {
                if (!reportedMemoryError) Logger.LogWarning($"Ravens memory update: {error.GetBaseException().Message}");
                reportedMemoryError = true;
            }
            if (Time.realtimeSinceStartup >= nextSnapshot)
            {
                nextSnapshot = Time.realtimeSinceStartup + 2f;
                snapshot.world = network.GetWorldName();
                snapshot.players = ready.Count;
                snapshot.names = inbox == null ? Array.Empty<string>() : ready.Values.ToArray();
                snapshot.session = relayStamp;
                snapshot.updated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                lock (RaidLock)
                {
                    snapshot.raid = ReferenceEquals(raidHost, network) ? RaidLines.Title(raid) : "";
                    snapshot.phase = ReferenceEquals(raidHost, network) ? phase : "";
                }
                WriteAtomic(stateFile, JsonUtility.ToJson(snapshot));
            }
            if (inbox != null) DeliverAnnouncements(inbox);
        }
        catch (Exception error)
        {
            if (reportedError) return;
            reportedError = true;
            Logger.LogWarning($"Ravens preview update: {error.GetBaseException().Message}");
        }
    }

    private void SampleTravel(ZNet network, RavenJournal current, Action<string> send, float now, bool sampleBiomes)
    {
        var generator = WorldGenerator.instance;
        var objects = ZDOMan.instance;
        if (generator == null || objects == null) return;
        var connected = new HashSet<string>(StringComparer.Ordinal);
        var traveling = new HashSet<ZDOID>();
        var portals = new List<RavenPortalTravel.Portal>();
        if (reportPortals)
        {
            foreach (var portal in objects.GetPortalList())
            {
                var destination = portal.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal);
                if (!destination.IsNone())
                    portals.Add(new RavenPortalTravel.Portal(portal.m_uid, destination, portal.GetPosition(),
                        portal.GetString(ZDOVars.s_tag, "")));
            }
        }
        foreach (var peer in network.GetPeers())
        {
            if (!peer.IsReady() || string.IsNullOrWhiteSpace(peer.m_playerName) || IsMuted(peer.m_playerName)) continue;
            var character = objects.GetZDO(peer.m_characterID);
            if (character == null) continue;
            string? key = CharacterKey(peer.m_socket.GetHostName(), peer.m_playerName);
            if (key == null) continue;
            var position = character.GetPosition();
            connected.Add(key);
            if (reportPortals && peer.m_rpc.IsConnected() &&
                RavenPortalTravel.MatchesPeer(peer.m_uid, character.m_uid, character.GetOwner()) &&
                ValidPosition(position) && !character.GetBool(ZDOVars.s_dead))
            {
                traveling.Add(peer.m_characterID);
                if (portalTravel.Observe(peer.m_uid, peer.m_characterID, now, position, portals) is { } journey)
                {
                    string from = ReadBiome(generator, journey.Departure);
                    string to = ReadBiome(generator, position);
                    if (from.Length > 0 && to.Length > 0)
                        ReportPortalJourney(current, peer.m_playerName, key, from, to, journey.Tag, send);
                }
            }
            if (!sampleBiomes) continue;
            string biome = ReadBiome(generator, position);
            var visit = current.Discoveries.Sample(key, biome);
            if (visit == BiomeVisit.None) continue;

            string player = peer.m_playerName;
            if (visit == BiomeVisit.Return)
            {
                current.Record(new RavenObservation(DateTimeOffset.UtcNow, "PlayerBiomeReturn", player,
                    $"{player} returned to {biome}.", characterKey: key) { Biome = biome });
                continue;
            }
            var observation = new RavenObservation(DateTimeOffset.UtcNow, "PlayerBiome", player,
                $"{player} reached {biome} for the first time recorded by this realm's journal.", characterKey: key)
                { Biome = biome };
            string report = $"🧭 **{Voice.Escape(player, 60)}** reached **{biome}**. First visit recorded in **{Voice.Escape(network.GetWorldName(), 80)}**.";
            RavenChatter.ReportMilestone(current, observation, report, chatter, send);
        }
        if (sampleBiomes) current.Discoveries.RetainOnline(connected);
        portalTravel.RetainOnline(traveling);
    }

    private void ReportPortalJourney(RavenJournal current, string player, string key, string from, string to, string? tag,
        Action<string> send)
    {
        var observation = new RavenObservation(DateTimeOffset.UtcNow, "PlayerPortalTravel", player,
            $"{player} was seen near linked portals in {from} and then {to}.", characterKey: key)
            { Biome = to, OriginBiome = from, PortalTag = tag == null ? null : RavenObservation.Clean(tag, 80) };
        string report = RavenPortalTravel.Describe(player, from, to, observation.PortalTag);
        RavenChatter.ReportMilestone(current, observation, report, chatter, send);
    }

    private void HookSleep()
    {
        var target = AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC),
            new[] { typeof(long), typeof(ZDOID), typeof(string), typeof(object[]) });
        if (target == null) throw new MissingMethodException(nameof(ZRoutedRpc.InvokeRoutedRPC));
        var harmony = new Harmony("lwc.valheim.ravens.sleep");
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(RavenBridge), nameof(ObserveSleepBroadcast)));
    }

    private static void ObserveSleepBroadcast(long __0, ZDOID __1, string __2)
    {
        if (__0 != ZRoutedRpc.Everybody || !__1.IsNone() || __2 is not ("SleepStart" or "SleepStop")) return;
        var server = ZNet.instance;
        if (server == null || !server.IsServer() || ZNet.GetWorldIfIsHost() == null) return;
        bool starting = __2 == "SleepStart";
        Observe(new RavenObservation(DateTimeOffset.UtcNow, starting ? "RealmSleepStart" : "RealmSleepEnd",
            server.GetWorldName(), starting ? "The server began a sleep skip toward morning." : "The server ended the sleep skip."));
    }

    private void HookKillCredits()
    {
        var target = AccessTools.Method(typeof(Game), nameof(Game.RegisterKill));
        if (target == null) throw new MissingMethodException(nameof(Game.RegisterKill));
        var harmony = new Harmony("lwc.valheim.ravens.kills");
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(RavenBridge), nameof(ObserveKillCredit)));
    }

    private static void ObserveKillCredit(long __0, string __1, bool __5)
    {
        var server = ZNet.instance;
        if (__5 || server == null || !server.IsServer() || ZNet.GetWorldIfIsHost() == null) return;
        var peer = server.GetPeer(__0);
        if (peer == null || !peer.IsReady() || string.IsNullOrWhiteSpace(peer.m_playerName) || IsMuted(peer.m_playerName)) return;
        string? key = CharacterKey(peer.m_socket.GetHostName(), peer.m_playerName);
        if (key == null || string.IsNullOrWhiteSpace(__1)) return;
        string creature = RavenObservation.Clean(Localization.instance?.Localize(__1) ?? __1, 60);
        if (creature.Length == 0) return;
        Observe(new RavenObservation(DateTimeOffset.UtcNow, "PlayerKillCredit", peer.m_playerName,
            $"{peer.m_playerName} received kill credit for {creature}.", characterKey: key) { Creature = creature });
    }

    private void SamplePlayerState(ZNet network, RavenJournal current, float now)
    {
        var objects = ZDOMan.instance;
        if (objects == null || ZNetScene.instance == null) return;
        var connected = new HashSet<ZDOID>();
        var at = DateTimeOffset.UtcNow;
        foreach (var peer in network.GetPeers())
        {
            if (!peer.IsReady() || !ready.ContainsKey(peer.m_uid) || IsMuted(peer.m_playerName)) continue;
            var avatar = objects.GetZDO(peer.m_characterID);
            if (avatar == null || !RavenPortalTravel.MatchesPeer(peer.m_uid, avatar.m_uid, avatar.GetOwner()) ||
                avatar.GetBool(ZDOVars.s_dead)) continue;
            string? key = CharacterKey(peer.m_socket.GetHostName(), peer.m_playerName);
            if (key == null) continue;
            connected.Add(avatar.m_uid);
            bool inBed = avatar.GetBool(ZDOVars.s_inBed);
            var slots = VisibleSlots.Select(slot => avatar.GetInt(slot.Slot, 0)).ToArray();
            var changes = playerWatch.Sample(avatar.m_uid, key, inBed, slots, now);
            string player = peer.m_playerName;
            if (changes.BedChanged)
                current.Record(new RavenObservation(at, inBed ? "PlayerBedEnter" : "PlayerBedLeave", player,
                    inBed ? $"{player} got into bed." : $"{player} got out of bed.", characterKey: key));
            if (!changes.GearChanged) continue;
            var loadout = ReadVisibleLoadout(peer);
            current.Record(new RavenObservation(at, "PlayerEquipmentChanged", player,
                $"{player}'s visible equipment changed.", loadout.Names, key, loadout.Slots, loadout.Mechanics));
        }
        playerWatch.Retain(connected);
    }

    private void CaptureBossSignal(Action capture)
    {
        try { capture(); }
        catch (Exception error)
        {
            if (reportedBossError) return;
            reportedBossError = true;
            Logger.LogWarning($"Ravens boss milestone capture: {error.GetBaseException().Message}");
        }
    }

    private void QueueBossReveal(long requester, RavenBossSignals.Boss boss)
    {
        var network = ZNet.instance;
        if (network == null || !network.IsServer()) return;
        var peer = network.GetPeer(requester);
        if (peer == null || !peer.IsReady() || peer.m_characterID.IsNone() || string.IsNullOrWhiteSpace(peer.m_playerName)) return;
        string player = peer.m_playerName;
        if (IsMuted(player)) return;
        var key = CharacterKey(peer.m_socket.GetHostName(), player);
        if (key != null) QueueBossMilestone(boss, player, key);
    }

    private void QueueBossMilestone(RavenBossSignals.Boss boss, string? player = null, string? key = null)
    {
        var network = ZNet.instance;
        if (network == null || !network.IsServer()) return;
        var world = ZNet.GetWorldIfIsHost();
        if (world == null || world.m_uid == 0) return;
        if (pendingBosses.Any(entry => entry.World == world.m_uid && entry.Boss == boss && entry.Key == key)) return;
        if (pendingBosses.Count >= 128) pendingBosses.Dequeue();
        pendingBosses.Enqueue((world.m_uid, boss, player, key));
    }

    private void QueueBossEncounter(RavenBossSignals.Boss boss, ZDOID instance)
    {
        var world = ZNet.GetWorldIfIsHost();
        if (world == null || world.m_uid == 0) return;
        if (pendingEncounters.Count >= 32) pendingEncounters.Dequeue();
        bool repeat = ZoneSystem.instance?.GetGlobalKey(boss.DefeatKey) == true;
        pendingEncounters.Enqueue((world.m_uid, boss, instance, repeat));
    }

    private void SendBossReport(RavenJournal journal, RavenBossSignals.Boss boss, string realm,
        (RavenObservation Observation, string Report) milestone, Action<string> send, bool repeat = false)
    {
        string route = milestone.Observation.Route;
        if (!bossCardsEnabled || route == "PlayerBossReveal")
        {
            RavenChatter.ReportMilestone(journal, milestone.Observation, milestone.Report, chatter, send);
            return;
        }
        var card = RaidCards.ForBoss(boss, realm, route == "BossFirstDefeat", repeat);
        RavenChatter.ReportMilestone(journal, milestone.Observation, milestone.Report, chatter, text =>
        {
            int start = milestone.Report.Length + 2;
            card.Exchange = text.StartsWith(milestone.Report + "\n\n", StringComparison.Ordinal) && text.Length > start
                ? text.Substring(start) : null;
            var previous = RaidCards.Current;
            RaidCards.Current = card;
            try { send(text); }
            finally { RaidCards.Current = previous; }
        });
    }

    private bool ReportBossMilestones(ZNet network, RavenJournal current, long worldId, Action<string> send)
    {
        bool reported = false;
        string realm = network.GetWorldName();
        while (pendingEncounters.Count != 0)
        {
            var entry = pendingEncounters.Dequeue();
            if (entry.World != worldId || !announcedEncounters.Add(entry.Instance)) continue;
            SendBossReport(current, entry.Boss, realm, RavenBossSignals.DescribeEncounter(realm, entry.Boss, entry.Repeat), send, entry.Repeat);
            reported = true;
        }
        while (pendingBosses.Count != 0)
        {
            var entry = pendingBosses.Dequeue();
            if (entry.World != worldId ||
                !current.BossMilestones.Remember(entry.Key ?? WorldMilestones, entry.Boss.DefeatKey)) continue;
            var milestone = RavenBossSignals.Describe(realm, entry.Boss, entry.Player, entry.Key);
            SendBossReport(current, entry.Boss, realm, milestone, send);
            reported = true;
        }
        // Loading a world restores its keys without firing the gameplay RPC. Remember those silently.
        var zones = ZoneSystem.instance;
        if (reportBossDefeats && !bossBaselineReady && zones != null)
        {
            foreach (var boss in RavenBossSignals.Bosses)
                if (zones.GetGlobalKey(boss.DefeatKey)) current.BossMilestones.Remember(WorldMilestones, boss.DefeatKey);
            bossBaselineReady = true;
        }
        return reported;
    }

    private void UpdateMemory(ZNet network, float now)
    {
        RefreshReportSettings(now);
        knowledge?.Tick(DateTimeOffset.UtcNow);
        var world = ZNet.GetWorldIfIsHost();
        if (world == null) return;
        long worldId = world.m_uid;
        if (worldId == 0) return;
        if ((!atlasWritten || !equipmentWritten) && referenceDirectory != null && now >= nextAtlasAttempt)
        {
            nextAtlasAttempt = now + 15f;
            bool reload = false;
            if (!atlasWritten && ZNetScene.instance != null && RandEventSystem.instance != null)
            {
                atlasWritten = VanillaBestiary.Capture(referenceDirectory, ZNetScene.instance, message => Logger.LogInfo(message));
                reload = atlasWritten;
            }
            if (!equipmentWritten)
            {
                equipmentWritten = VanillaEquipment.Capture(referenceDirectory, message => Logger.LogInfo(message));
                reload |= equipmentWritten;
            }
            if (reload) knowledge?.LoadAtlas();
        }
        if (journalEnabled && journalDirectory != null && (journal == null || journalWorldId != worldId))
        {
            if (journal != null) chatter?.Flush();
            journal?.Flush();
            journal = new RavenJournal(journalDirectory, worldId, journalCapacity, warning => Logger.LogWarning(warning));
            dialogueAudit ??= new RavenDialogueAudit(journalDirectory, relayStamp, warning => Logger.LogWarning(warning));
            realmMap = new RavenRealmMap(journalDirectory, worldId, warning => Logger.LogWarning(warning))
            {
                AddDialogue = (observation, report, send) => RavenChatter.ReportObservation(observation, report, chatter, send)
            };
            if (chatter != null) chatter.RealmMap = realmMap;
            journalWorldId = worldId;
            bossBaselineReady = false;
            portalTravel = new RavenPortalTravel();
            playerWatch.Clear();
            announcedEncounters.Clear();
        }
        journalHost = network;
        if (journal != null && now >= nextPlayerWatch)
        {
            nextPlayerWatch = now + 1f;
            SamplePlayerState(network, journal, now);
        }
        if (journal != null && realmMap != null && ZDOMan.instance != null && ZoneSystem.instance != null)
            realmMap.Tick(ZDOMan.instance, network.GetWorldName(), now, journal, reportMapUpdates ? milestoneSender : null);
        if (journal != null && milestoneSender != null && (reportBiomes || reportPortals) && now >= nextTravelSample)
        {
            nextTravelSample = now + (reportPortals ? 1f : 3f);
            bool sampleBiomes = reportBiomes && now >= nextBiomeSample;
            if (sampleBiomes) nextBiomeSample = now + 3f;
            SampleTravel(network, journal, milestoneSender, now, sampleBiomes);
        }
        int players = ready.Count + (!network.IsDedicated() && Player.m_localPlayer != null ? 1 : 0);
        var environment = EnvMan.instance;
        bool raidActive;
        lock (RaidLock) raidActive = ReferenceEquals(raidHost, network) && phase is "Start" or "Paused" or "Resumed";
        bool sessionBoundary = journal != null && milestoneSender != null &&
            ReportBossMilestones(network, journal, worldId, milestoneSender);
        foreach (var observation in TakeObservations(network))
        {
            if (observation.Route == "RealmSleepStart" && reportSleep && journal != null && milestoneSender != null)
            {
                var heading = $"💤 **{Voice.Escape(network.GetWorldName(), 80)}** is sleeping. The night is passing.";
                RavenChatter.ReportMilestone(journal, observation, heading, chatter, milestoneSender);
            }
            else
            {
                journal?.Record(observation);
            }
            sessionBoundary |= observation.Route is "PlayerJoin" or "PlayerFirstJoin" or "PlayerLeave" or "PlayerFirstLeave"
                or "ServerStart" or "ServerStop" or "ServerShutdown";
        }
        if (sessionBoundary || now >= nextJournalSave)
        {
            nextJournalSave = now + 10f;
            journal?.Flush();
            dialogueAudit?.Flush();
        }
        chatter?.Tick(network.GetWorldName(), players, ReadDay(),
            environment == null ? "unknown" : EnvMan.IsDay() ? "daylight" : "night", raidActive, now, journal, knowledge,
            () => ReadQuietPlayers(network));
    }

    private static RavenObservation[] TakeObservations(ZNet network)
    {
        lock (observations)
        {
            if (observations.Count == 0) return Array.Empty<RavenObservation>();
            var events = observations.Where(entry => ReferenceEquals(entry.Host, network)).Select(entry => entry.Event).ToArray();
            observations.Clear();
            return events;
        }
    }

    private static bool IsMuted(string name)
    {
        if (connectorConfig == null) return true;
        var configType = connectorConfig.GetType();
        var names = AccessTools.Property(configType, "MutedPlayers")?.GetValue(connectorConfig) as List<string>;
        var pattern = AccessTools.Property(configType, "MutedPlayersRegex")?.GetValue(connectorConfig)
            as System.Text.RegularExpressions.Regex;
        return names == null || pattern == null || names.Contains(name) || pattern.IsMatch(name);
    }

    private void CheckEmote(ZNetPeer peer)
    {
        var player = ZDOMan.instance?.GetZDO(peer.m_characterID);
        if (player == null) return;
        string action = player.GetString(ZDOVars.s_emote, "");
        string name = peer.m_playerName;
        if (!emotes.Changed(peer.m_uid, name, player.GetInt(ZDOVars.s_emoteID, 0), action, DateTimeOffset.UtcNow)) return;
        if (IsMuted(name)) return;
        string? line = Voice.Emote(name, action, icons);
        if (line != null) emoteSender!.Invoke(null, new object[] { line });
    }

    private readonly RavenAnnouncementHold announcementHold = new();
    private ConfigEntry<int>? muninHudSeconds;

    private void DeliverAnnouncements(string directory)
    {
        float now = Time.realtimeSinceStartup;
        foreach (string path in Directory.EnumerateFiles(directory, "*.tell").Take(8))
        {
            var claimed = Path.ChangeExtension(path, ".processing");
            try { File.Move(path, claimed); }
            catch (FileNotFoundException) { continue; }
            try
            {
                if (new FileInfo(claimed).Length > 2048) continue;
                var request = RavenDelivery.Read(File.ReadAllLines(claimed, Utf8), relayStamp,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (request == null) continue;

                var router = ZRoutedRpc.instance;
                string result = request.Resolve(ready, ZRoutedRpc.Everybody, out long recipient);
                if (result == "accepted")
                {
                    if (router == null)
                    {
                        result = "unavailable";
                    }
                    else
                    {
                        string message = request.HudMessage(out bool centered);
                        var position = centered ? MessageHud.MessageType.Center : MessageHud.MessageType.TopLeft;
                        router.InvokeRoutedRPC(recipient, "ShowMessage", (int)position, message);
                        if (centered)
                        {
                            IEnumerable<long> recipients = request.Target.Length == 0 ? ready.Keys : new[] { recipient };
                            announcementHold.Replace(recipients, request.Speaker == "Munin" ? message : null, now,
                                muninHudSeconds?.Value ?? RavenAnnouncementHold.DefaultSeconds);
                        }
                    }
                }
                WriteAtomic(Path.ChangeExtension(path, ".sent"), result);
                if (request.Speaker == "Munin")
                    Logger.LogInfo("Munin HUD " + (request.Target.Length == 0 ? "say" : "tell") + ": " + result);
            }
            finally { File.Delete(claimed); }
        }

        var activeRouter = ZRoutedRpc.instance;
        if (activeRouter != null)
        {
            announcementHold.Refresh(now, ready.ContainsKey, (recipient, message) =>
                activeRouter.InvokeRoutedRPC(recipient, "ShowMessage", (int)MessageHud.MessageType.Center, message));
        }
    }

    private static void WriteAtomic(string path, string content)
    {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, content, Utf8);
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }

    private void OnDestroy()
    {
        journalEnabled = false;
        var listener = chatter;
        chatter = null;
        listener?.Dispose();
        dialogueAudit?.Flush();
        knowledge?.Dispose();
        if (journalHost is not null && journal != null)
        {
            foreach (var observation in TakeObservations(journalHost)) journal.Record(observation);
            journal.Flush();
        }
        lock (observations) observations.Clear();
        if (stateFile != null && snapshot.session == relayStamp && File.Exists(stateFile))
        {
            try { File.Delete(stateFile); }
            catch (IOException) { }
        }
    }
}

[Serializable]
public sealed class ScoutSnapshot
{
    public string world = "";
    public int players;
    public string[] names = Array.Empty<string>();
    public string raid = "";
    public string phase = "";
    public long updated;
    public string session = "";
}
