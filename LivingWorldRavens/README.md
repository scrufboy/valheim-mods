# Living World Ravens

Hugin and Munin are dedicated-server commentators for Valheim. Their reports run through the existing Discord Connector and can include locally generated Ollama dialogue. The Connector carries the regular reports. Illustrated raid and death cards accompany those reports. Boss encounter starts and first world defeats have their own cards.

## Version 0.6.21

- 31 event categories × 50 complete Hugin and Munin pairs = 1,550 authored exchanges across 36 routes.
- 16 rotating Connector categories × 50 variants = 800 authored report variants on the verified 0.6.21 configuration.
- The shout renderer alternates 50 first-shout headings and 50 regular-shout headings. It retains the player's quoted words and makes them bold.
- Ollama selects one authored pair to guide each eligible reply. The review log records the example ID, model tag, and outcome. The report still has an authored fallback.
- The selected Ollama model tag reloads from the config file for subsequent requests. An in-flight generation keeps its original tag.

## Build and check

A local Valheim dedicated server installation with BepInEx and the compatible Discord Connector build supplies the runtime dependencies. Use the .NET SDK and PowerShell 7. Set `$game` to the dedicated server directory.

```powershell
dotnet build .\Bridge\LwcRavens.csproj -c Release "-p:GamePath=$game"
$dll = '.\Bridge\bin\Release\netstandard2.1\LwcRavens.dll'
.\Reference\Test-BanterBank.ps1 -GamePath $game -RavenDll $dll
.\Reference\Test-BossCards.ps1 -GamePath $game -RavenDll $dll
.\Reference\Test-PortalTravel.ps1 -GamePath $game -RavenDll $dll
```

For an offline gallery, run `Reference/Replay-RavenEvents.ps1` with the same game and DLL paths. The remaining checks in `Reference` cover biome check-ins, boss milestones, review logging, the in-game announcement HUD, the realm map, and the game atlas.

## Update an existing installation

Stop the dedicated server and back up the existing Ravens and Connector files first. Replace the Ravens plugin DLL in its BepInEx plugin folder. Retain the Connector plugin, webhook settings, journal and artwork. `extend-phrases.py` takes an existing message config and a separate output path. Use `--additions Reference/RavenConnectorExpansion.txt` to append the authored expansion while keeping each existing variant. The total depends on the message config you start with.

Ollama is configured in the Ravens BepInEx config. With the integration enabled, saving a new `[Ollama]` model tag selects it on the same Ollama service for the next generation. Use `Reference/Review-RavenDialogue.ps1` to compare observed examples and model outcomes after a play session.

## Verification

The 0.6.21 server installation was backed up and verified on disk. Offline tests cover report rotation, exact shout text, portal attribution, raid and boss cards, and fallback when an Ollama model is unavailable. Joining the server and observing a new portal report and Xbox shout are the remaining live checks.

This repository contains buildable source, authored dialogue, tests and project card artwork. Server credentials, installed configurations, journals, game binaries, and extracted game data stay on the local system.

See [dialogue authoring](Reference/RavenDialogueAuthoring.md) for cue semantics, editorial corrections and the review log.
