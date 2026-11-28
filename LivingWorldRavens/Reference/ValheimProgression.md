# Valheim progression and achievements

The local devkit identifies itself as Valheim **1.0.20** in `Version.CurrentVersion`. Devin’s Realm last reported **1.0.31** in BepInEx. The local identifiers below describe the 1.0.20 source and localization export. Steam lists 53 achievements. The export contains 55 English achievement name keys, which may include entries outside a current platform catalog. Use live evidence for announcements. Iron Gate fixed two achievement checks in 1.0.31 while retaining network compatibility with 1.0.30. [Valheim on Steam](https://store.steampowered.com/app/892970/Valheim/) · [Iron Gate 1.0.31 notes](https://www.valheimgame.com/news/hotfix-1-0-31/)

## Personal achievements | achievement | achievements | trophy unlock | unlock

Valheim evaluates achievement requirements against a player profile. The client may then show a popup and call its platform achievement service. A realm flag, death, arrival, or kill-credit entry can inform the birds about that event. A personal unlock needs a verified account-specific result and permission to share it. Pre-1.0 history and achievement eligibility can differ from what the journal remembers. [Iron Gate 1.0 FAQ](https://www.valheimgame.com/support/valheim-1-0-faq/)

## Forsaken progression | progression | boss progression | world progression | forsaken

Keep the revealed location, active encounter, confirmed creature death, first realm defeat, and personal unlock distinct. A progression flag says the realm now has that milestone. Player kill credit can be shared. Neither identifies the last hit or establishes who gained the drop. In advice, Eikthyr’s hard antler can lead to a pickaxe and the Elder’s key can open Swamp crypts. [Iron Gate progression notes](https://www.valheimgame.com/support/getting-ready-for-the-ashlands/)

## Kill credit | enemy kill | boss kill | contribution | last hit

The devkit separates general participation from last-hit stats. The game’s `RPC_RegisterKill` receives enemy name, boss index, modifiers, attacker count and cheat state. The bridge’s `PlayerKillCredit` is a server-issued credit for a named character. Several players may receive credit for one defeat. Use a verified death cue for “fell,” and keep who dealt the last blow, loot and the player’s lifetime total open.

## Guardian powers | guardian power | trophy stone | forsaken power | power activation

A boss trophy, a world defeat, a power selected at a stone, and a power used are different steps. The devkit has distinct selection and use counters for each Forsaken power. The current Ravens journal supplies a first realm defeat or a kill credit when observed. A claim that a named player mounted the trophy or activated Eikthyr’s movement power needs its own signal.

## Biome and exploration | explore | exploration | no map | compendium | personal map

A biome sample can tell the birds where a character is now. The realm’s first recorded visit supports a welcome to that biome. The player's map fog, known-biome set, lore entries, directional exploration counters and no-map challenges belong to their own progress. Shared cartography is a separate source for what was shared. A map pin cannot establish which areas the player uncovered.

## Construction and attribution | building | builds | piece placed | builder | comfort

The devkit distinguishes total builds, eligible pieces, build categories, height, village points and comfort. A placed world object may retain creator metadata, but ownership can change and that metadata alone gives no full placement history. A held hammer can prompt a question. Use an attributable construction event for a named builder and a verified profile result for the personal construction or comfort achievement.

## Crafting and upgrades | crafting | crafted | upgrades | artisan | blacksmith | forge

A recipe, an available crafting station, a crafted item, an upgrade and a finish-all-recipes achievement are separate facts. The devkit tracks craft and upgrade activity as well as item-specific crafting. Valheim 1.0.31 changed unlock behavior for The Artisan and The Master Chef. Word advice around the player’s options and name a craft or unlock only when the game reports it. [Iron Gate 1.0.31 notes](https://www.valheimgame.com/news/hotfix-1-0-31/)

## Food, comfort and rest | meal | food eaten | sleep | rested | gourmet

Food changes the character’s health, stamina or eitr budget according to the food. Rested concerns recovery, and comfort can extend its duration. Getting into bed, starting a realm sleep skip, eating and receiving a food-related achievement are distinct events. The server can report the bed or realm sleep signal when observed. The owning player’s profile supplies exact food consumption and unlock checks.

## Gathering and farming | farming | harvest | pickable | honey | mining | trees

The game tracks separate categories for picking, harvesting, mining and tree work. A resource node or plant disappearing does not identify its harvest method or who received the item. The ravens can give regional or tool advice. Use an attributable harvest or pickup observation before crediting a character, and keep the individual achievement separate.

## Sailing and fishing | sailing | fishing | helm | ship | fish | leviathan

Passenger distance and time at the helm are different. The devkit also separates a hooked, lost and caught fish, and stores fish tier in the player’s stat groups. A character seen by a boat or on the water has no verified helm or catch credit. Sea conditions belong in a call only when observed. Suggestions about a route, rowing, bait or keeping enough stamina can remain advice.

## Skills and survival | skills | skill level | survival streak | death cause

Skills and consecutive survival records belong to the character’s own progress. A world day, save, connection time or current realm observation alone cannot establish a personal streak or skill increase. A death event supports a factual fallen call, while the cause, recovery, and progress toward a cause-specific achievement need separate evidence.

## World rules and eligibility | difficulty | world modifiers | eligibility | cheat flag

World settings change some mechanics such as portals, death penalties, crafting, building and event rates. Achievement eligibility also depends on the player and world state. Use the mod’s available rules only as context for decisions. Leave personal eligibility open unless verified by the achievement system. Iron Gate describes different effects for cheats, some items and Hammer Mode. [Iron Gate 1.0 FAQ](https://www.valheimgame.com/support/valheim-1-0-faq/)

### Exact realm flag map

The current bridge maps the following world keys to first-defeat observations. The string can be a world flag even when it is absent from the devkit’s `GlobalKeys` enum. Localization keys and platform achievement IDs belong to different namespaces.

| Boss | Bridge progression key | Devkit achievement name key |
| --- | --- | --- |
| Eikthyr | `defeated_eikthyr` | `ach_boss1eikthyr` |
| The Elder | `defeated_gdking` | `ach_boss2elder` |
| Bonemass | `defeated_bonemass` | `ach_boss3bonemass` |
| Moder | `defeated_dragon` | `ach_boss4moder` |
| Yagluth | `defeated_goblinking` | `ach_boss5yagluth` |
| The Queen | `defeated_queen` | `ach_boss6queen` |
| Fader | `defeated_fader` | `ach_boss7fader` |
| Kall Fimbulbringer | `defeated_frozenking_p3` | `ach_boss8frozenking` |

### Remaining achievement localization identifiers

These 47 keys plus the eight in the map cover all 55 devkit English name keys, excluding description keys. The category descriptions are a lookup aid. The export does not establish current shipped platform registration or all unlock thresholds.

| Subject | Devkit localization identifiers |
| --- | --- |
| Arrival and death | `ach_arrived`, `ach_firstdeath`, `ach_deathbyobliterator`, `ach_deathbytree`, `ach_deathbytreeall`, `ach_deathbyalltypes` |
| Boss and encounter challenges | `ach_allbossesunarmed`, `ach_allbosses`, `ach_allminibosses`, `ach_allbossesnormal`, `ach_allbosseshard`, `ach_multiplayerboss`, `ach_soloboss`, `ach_kingsqueens` |
| Creature and trophy collections | `ach_killallcreatures`, `ach_killallcreatureshard`, `ach_findalltrophies` |
| Building and comfort | `ach_buildhouse`, `ach_buildvillage`, `ach_buildhigh`, `ach_buildhighworld`, `ach_grindcomfort`, `ach_allbuildpieces`, `ach_grindbuild` |
| Food and harvesting | `ach_grindcook`, `ach_grindharvest`, `ach_grindforager`, `ach_grindhoney`, `ach_grindeat`, `ach_allfoodcooked`, `ach_allfoodeaten`, `ach_grindtrees` |
| Crafting and named gear | `ach_builddyrnwyn`, `ach_allweaponcraft`, `ach_allitemcraft` |
| Exploration and survival | `ach_grinddays`, `ach_explorensew`, `ach_explorensewnomap`, `ach_grindtreasure` |
| Ocean, fishing and sailing | `ach_sailedge`, `ach_grindleviathan`, `ach_grindfish`, `ach_bigfish`, `ach_grindsail`, `ach_grindsailhelm` |
| Meta progression | `ach_childofodin`, `ach_everyachievement` |

### Evidence index

- Devkit `csharp/assembly_valheim` files `Version.cs`, `Achievement.cs`, `Achievements.cs`, `AchievementList.cs`, `PlayerProfile.cs`, `PlayerStatType.cs`, `GlobalKeys.cs`, `Game.cs`, `Player.cs`, `Character.cs`, `Piece.cs`, and `Skills.cs`. The achievement object exposes a separate `m_id` and per-platform internal IDs. The local source shows how checks work but does not certify the live catalog assets.
- Devkit `ValheimProject/ExportedProject/Assets/Resources/localization.txt`, lines for the 55 `ach_*` name keys. For a current public platform list and player-visible requirements, see [Steam’s Valheim achievements](https://steamcommunity.com/achievements/892970).
- Server evidence comes from the current Raven hook and journal, plus the installed server version in BepInEx. The eight world keys are read from `RavenBossSignals.cs`.
