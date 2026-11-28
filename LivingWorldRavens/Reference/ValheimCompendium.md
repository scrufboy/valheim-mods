# Valheim compendium and discovery signals

These notes map the private Valheim 1.0.20 devkit to the Raven journal. The local token index lists localization IDs for research and lookup. It contains no game text or player history. [Token index](ValheimCodexTokens-devkit-1.0.20.json)

## compendium | known texts | lore | runestone

The inventory Compendium has three generated entries plus the character's saved known texts. Its generated entries are Message Log, Active Effects, and Stats. Known texts are keyed by label and appear in alphabetical topic order. Reading a runestone can add a known text when the inscription has a configured label. A raven interaction can also add a labeled text. A second interaction with the same label does not add it again. The known-text dictionary is serialized with the character. The existence of a runestone or a lore key supports a discussion of its subject. Saying someone read it requires evidence from that character's actual interaction or save.

Devkit provenance uses `InventoryGui.cs` `OnOpenTexts`, `TextsDialog.cs` `UpdateTextsList`, `RuneStone.cs` `Interact`, `Raven.cs` `Talk` and `Player.cs` `AddKnownText`, `Save` and `Load`. The inventory button and the generated entries use `$inventory_texts`, `$inventory_logs`, `$inventory_activeeffects` and `$inventory_stats`. `$inventory_logs_new` is a notification, and `$inventory_selectedgp` labels the active-effects entry's guardian-power subsection.

## message log | player profile | active effects | stats

The Message Log shows the owning client's HUD history with a default cap of 50 entries. The Active Effects page is produced from current HUD effects and the selected guardian power. The Stats page uses the local player profile and groups recorded figures by difficulty. These panels cover different time ranges and scopes. A dedicated-server Raven journal can describe what its own hooks observed, including server-issued kill credits. The local HUD message log, private status icons, and profile totals require a separate verified source from the owning client.

Devkit provenance uses `MessageHud.cs` `AddLog` and `GetLog`, `TextsDialog.cs` `AddLog`, `AddActiveEffects` and `AddStats`, and `PlayerProfile.cs`.

## skills | trophies | character collections

The Skills and Trophies panels have their own inventory entry points. Skills display values from the local character. Trophies use the local character's recorded trophy list and look up icons and descriptions in the item catalog. A known creature, a kill credit, and a collected trophy are distinct records. The server can mention the creature the game actually credited and discuss its potential rewards as reference facts. A trophy collection claim needs an observed pickup or character source.

Devkit provenance uses `InventoryGui.cs` `OnOpenSkills`, `OnOpenTrophies` and `UpdateTrophyList`, `SkillsDialog.cs` and `Player.cs` `GetTrophies`.

## Hugin | Munin | tutorial | guide point

Hugin and Munin can offer contextual guidance through tutorial triggers and in-world guide points. Tutorial selection checks configured triggers, eligibility, and the player's seen-tutorial state. Watching an eligible event is enough to offer an original hint about it. The Ravens need a specific interaction or save record to claim a player saw a tutorial or added its text to the Compendium. A tutorial, its topic label and its displayed body can have separate localization IDs. The catalog totals count keys, so a three-part topic does not represent three distinct lessons.

Devkit provenance uses `Tutorial.cs` `ShowText`, `Raven.cs` `RavenText` and `Talk`, `GuidePoint.cs`, and `Player.cs` `ShowTutorial` and `HaveSeenTutorial`.

## biome | PlayerBiome | PlayerBiomeReturn | PlayerBiomeCheckIn

The nine single-value biomes in the devkit's biome enum are Meadows, Swamp, Mountain, Black Forest, Plains, Ashlands, Deep North, Ocean, and Mistlands. The file also retains additional biome localization labels that should not be counted as active enum biomes. The game derives the base name from the enum and can apply a sector's alternate name, prefix or suffix. The owning character saves the specific discovered sector names. A synchronized position lets Ravens report a biome and its own first or returning observation per world. It does not establish the client's first-ever discovery, the exact local discovery banner, or a profile milestone.

Devkit provenance uses `Heightmap.cs` `Biome`, `BiomeSector.cs` `GetName`, and `Player.cs` `UpdateBiome` and `AddKnownBiome`. Nine enum keys are `$biome_meadows`, `$biome_swamp`, `$biome_mountain`, `$biome_blackforest`, `$biome_plains`, `$biome_ashlands`, `$biome_deepnorth`, `$biome_ocean` and `$biome_mistlands`. The catalog also contains `$biome_forest`, `$biome_heath`, `$biome_edge` and `$biome_darklands`.

## location discovery | landmarks

A location can carry its own discovery label. The owning player checks the location at their position, records the label in seen-tutorial state, and can show a discovery message. A named landmark is a different observation from being in its biome, and an index of prefab labels only establishes which places exist. A realm can use landmark lore when the cue or a player supplies a credible name.

Devkit provenance uses `Location.cs` `m_discoverLabel` and `Player.cs` `UpdateBiome` and `AddKnownLocationName`.

## dream | RealmSleepStart | RealmSleepEnd

Dream IDs index possible text shown by the sleeping client's UI. A realm sleep skip lets the Ravens describe the world advancing toward morning. The synchronized in-bed flag can establish that a particular avatar was in bed at the instant sampled. Sleep gives no evidence of a specific dream, the mood it describes, or who opted out. Use dream themes as lore or speculation and keep the event statement tied to the sleep signal.

Devkit provenance uses `DreamTexts.cs`, `SleepText.cs`, `Game.cs` and `ZDOVars.cs` `s_inBed`. `s_sleeping` is a distinct key and should be interpreted through the owner of the relevant state.

## eligibility | recipe | technique | tools | equipment | PlayerEquipmentChanged

Vanilla reference data can describe conditions for a craft, tool use, an approach to a biome, and lore related to a known subject. The player's known material, recipe and station collections are character data. Synchronized hand and armor slots establish visible equipment; a held hammer cannot establish construction, nor does a shield establish combat. Treat local item discovery, craft completion, skill changes, and exact active effects as requiring their own observations.

Devkit provenance uses `Player.cs` known collections and player serialization, `InventoryGui.cs` crafting criteria, and `ZDOVars.cs` keys such as `s_leftItem`, `s_rightItem` and `s_chestItem`.

## localization catalog | token counts

The verified base source is `ValheimProject/ExportedProject/Assets/Resources/localization.txt` inside the private devkit. CSV parsing counted 5,611 keyed rows, including 144 unique lore keys, 165 tutorial keys, 39 dream keys, and 13 biome labels. The bundled JSON exports those four families and six relevant inventory UI IDs. The same Resources folder contains localization files for Ashlands, Deep North, the Bog Witch, celebration and combat updates, captions, platform-specific text, consoles, and warrior titles. Availability of a localization key is catalog evidence. Player enrollment is separate and is only established by a verified in-game event or character record.
