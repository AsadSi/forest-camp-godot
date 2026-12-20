# Forest Camp (Godot)

A first-person survival horror game made with **Godot 4.8** and **C#**. You are in a night forest around an abandoned summer camp. Collect the four keys, open the gate and escape, while creatures hunt you.

This is a complete, compact port of the Unity version. It includes four keys and batteries, working cabin doors, swimming, a climbable watchtower, four distinct creatures, Alleyana's companionship and hints, synthesized sound, and title/pause/end screens.

## Controls

- **WASD / arrows:** move; **Shift:** sprint; **Ctrl / C:** crouch
- **F:** flashlight; **E:** open or close a nearby door
- **W / S at the ladder:** hold to climb up or down; release to stop; W at the top steps onto the floor
- **Esc:** pause; **R:** restart after escaping or being caught

## Running it

Needs Godot 4.8 (.NET build) and the .NET SDK.

```bash
godot-mono --path .
```

Automated checks (movement, trees, pickups, gate and escape, doors, ladder, navigation, creature speed limits and catching):

```bash
godot-mono --headless --path . -- --selftest
```

Screenshot of one frame (optionally from a camera position and target):

```bash
godot-mono --path . -- --screenshot=/tmp/shot.png --cam=0,14,32,0,0,-6
```

The screenshot helper also accepts `--shot-delay=60`, `--shot-keys=N`, `--shot-mode=title|cabin|tower|companion|dock|win|lost`, and `--shot-focus="The Watcher"` for repeatable visual checks.

## Working on it

See `AGENTS.md` for commands, the test workflow and project rules (AI assistants read it too).

## How it is built

- **Level:** `scripts/Level/LevelBuilder.cs` builds the camp from code when the game starts: terrain, lake, pier, fence and gate, cabins, bus, watchtower, campfire and about 900 trees. `Terrain.SampleHeight` returns exactly the height of the ground triangles, so every tree and building sits on the ground.
- **Models:** `tools/blender/convert_models.py` turns the downloaded models into `.glb` files. `build_props.py` and `build_monsters.py` make the dead trees, low-poly pines and Antler Hollow.

```bash
blender -b --factory-startup --python tools/blender/convert_models.py
```

## Credits

These models are used under [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/):

- "[Pine Tree - PS1 Low Poly](https://sketchfab.com/3d-models/pine-tree-ps1-low-poly-d71ceeb303644e649d09fe8038aa5e47)" by [Wersaus33](https://sketchfab.com/wersaus33)
- "[Worn Shed PBR Game-Ready](https://sketchfab.com/3d-models/worn-shed-pbr-game-ready-be6edd62e55a4f9a99da940fc164a5b9)" by [donnichols](https://sketchfab.com/donnichols)
- "[Abandoned School Bus - Rusty Low Poly bus](https://sketchfab.com/3d-models/abandoned-school-bus-rusty-low-poly-bus-3711f6512b5d4a8fb15c6a6a1ffb1dfc)" by [nyronix](https://sketchfab.com/nyronix)
- "[Wooden Watchtower](https://sketchfab.com/3d-models/wooden-watchtower-6ae46294301a480c8c6d4968ec2cdb76)" by [MaX3Dd](https://sketchfab.com/MaX3Dd)
- "[Simple Wooden Pier or Dock](https://sketchfab.com/3d-models/simple-wooden-pier-or-dock-5bf117cb734a46559d10971c3098165c)" by [Jungle Jim](https://sketchfab.com/jungle_jim)
- "[3D Anime Character girl for Blender](https://sketchfab.com/3d-models/3d-anime-character-girl-for-blender-906b6874327844de9f794c7986127f3f)" by [CGBlender](https://sketchfab.com/CGBlender) (The Watcher)
- "[Miss Galaxy](https://sketchfab.com/3d-models/none-32ca79bf7c4043dcbc36d28b22436303)" by [Loves_Art](https://sketchfab.com/Loves_Art) (The Drowned)

Textures were scaled down to at most 1024 px.

**Not in this repository:** the zombie ("[Polyart Zombies with Animations Free Pack](https://sketchfab.com/3d-models/polyart-zombies-with-animations-free-pack-d9bcfdd88f5348549bc947226af7c314)" by [denysalmaral](https://sketchfab.com/denysalmaral), Sketchfab Standard licence) and Alleyana's model. Put `Zombie.fbx` (with `world_people_colors.png`) in `assets/LocalOnly/Zombie/` and `Alleyana.fbx` with its textures in `assets/LocalOnly/Alleyana/`; Godot imports the FBX files directly. Without them the game still runs: a simple built-in figure stands in for the zombie and the anime girl model for Alleyana.

The `addons/godot_ai` editor plugin is [Godot AI](https://github.com/hi-godot/godot-ai) (MIT licence, included in its folder); it lets AI assistants drive the editor during development and isn't part of the game.

Everything else (code, Antler Hollow, dead trees and low-poly pines, sounds, level) was made for this project.
