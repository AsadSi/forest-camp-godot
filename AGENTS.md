# Working on Forest Camp (for AI agents and humans)

First-person horror in **Godot 4.8 (.NET) and C#** with one stalker, Antler Hollow. The level, sounds and most models are built from code. Read `README.md` for the game itself.

## Commands

Run `export DOTNET_ROOT=/opt/homebrew/opt/dotnet/libexec` first.

| What | Command |
|---|---|
| Build C# | `dotnet build` |
| Import assets (after adding or changing models) | `godot-mono --headless --path . --import` |
| Self-test (must pass before every commit) | `godot-mono --headless --path . -- --selftest` |
| One screenshot | `godot-mono --path . -- --screenshot=/abs/out.png --shot-delay=90 [--cam=x,y,z,tx,ty,tz]` |
| Bot playthrough (all keys, ladder, pier, escape; screenshots + log in `screenshots/autoplay/`) | `godot-mono --path . -- --autoplay --autoplay-speed=2` |
| Test field (Antler Hollow next to a 1.75 m person on a 1 m grid; Tab = night lighting) | `godot-mono --path . res://scenes/TestField.tscn` |
| Lineup heights in the camp (prints `LINEUP name: x m`) | `godot-mono --path . -- --screenshot=/abs/out.png --shot-delay=120 --shot-keys=4 --shot-mode=lineup --cam=0,1.3,53.5,0,1.3,44` |
| Play | `godot-mono --path .` |
| Rebuild generated models | `blender -b --factory-startup --python tools/blender/build_props.py` (also `build_monsters.py`, `convert_models.py`) |

## How to work

1. **Small steps.** Change one feature, build, test, commit. Don't let half-finished work pile up.
2. **Check in three layers.** Everything checkable goes in `scripts/Tools/SelfTest.cs`. Every rule you're given ("trees sit on the ground", "chases are slower than a sprint") becomes a self-test check, not a note. Then **look** at a screenshot. The owner plays the game for feel; tests miss things like floating characters.
3. **Fix bugs with a test first.** Reproduce the bug as a failing self-test check, then fix it.
4. **Read before guessing.** Look up engine behaviour (Godot docs, the plugin source, the Unity reference in `~/Documents/code/stalker-game`) instead of trial and error.

## Godot MCP (live editor)

`.mcp.json` connects to the **Godot AI** plugin (`addons/godot_ai`, MIT). The Godot editor must be open (`godot-mono --editor --path .`). Use it to:
- run the game and read errors (`game_manage`, `logs_read`)
- send key and mouse input to the running game and take screenshots of it (`game_manage` input ops, `editor_screenshot`)
- inspect the scene tree while the game runs

Write `.cs` files directly; use MCP for running, input and looking. MCP doesn't report C# compile errors, so run `dotnet build` yourself.

## Blender MCP (live Blender)

`.mcp.json` also connects to **MCP for Blender** (`mcp-for-blender` 2.6.7; its add-on is installed and enabled in Blender 5.3). To use it, open Blender, press N in the 3D view, open the **MCP for Blender** tab and click **Start MCP Server** (port 9876, localhost only). It can run any Python inside Blender, so save your Blender work first. Use it to inspect and fix models; keep the repeatable steps in `tools/blender/*.py`.

## Rules

- **Licences.** Downloaded models are CC BY: every one must be credited in `README.md`. `assets/LocalOnly/` holds old local-only models; it is git-ignored, unused, and must **never** be committed. Never use anything from `~/Documents/3D Models/3 Copyrighted`.
- **Commits.** Small, clear messages. **No co-author, "Generated with" or AI attribution lines.** Push only when the owner asks.
- **Look.** Keep the night bright enough to see. The owner chooses monster looks and art style from reference images; propose, don't decide.
- **Speed.** The stalker's chase (including its bursts) must stay clearly slower than the player's sprint (6.4 m/s).
- Note anything that could be a good first contribution to Godot in `GODOT-CONTRIBUTION-IDEAS.md`.

## Layout

```
scripts/Level/      level built from code (LevelBuilder, Terrain, Layout, Door, Ladder, GroundSnap, ModelUtil, Characters, TestField)
scripts/Player/     player, flashlight, controls
scripts/Creatures/  Creature (the stalker's AI)
scripts/Game/       GameManager, pickups, gate
scripts/Audio/      SoundSynth (all sounds generated in code), Sfx
scripts/UI/         title, HUD, pause, end screen, tension effect
scripts/Tools/      SelfTest, ScreenshotTool
tools/blender/      model build and conversion scripts
addons/godot_ai/    Godot AI editor plugin (third party, MIT)
```
