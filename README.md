# Forest Camp

A short first-person horror game made with **Godot 4.8** and **C#**. It's night in the forest around an abandoned summer camp. Find the four keys, open the gate and get out, while **Antler Hollow** stalks you.

Antler Hollow moves in jerky, stop-motion bursts, hears you sprint and spots your light. It **cannot move while your flashlight is on it**, but the battery runs down. Every key you pick up makes it faster and sharper. It's always slower than your sprint, so it only catches you if you're careless.

## How to play

- The keys are on a cabin porch, at the end of the pier, by the old bus and at the top of the watchtower.
- With all four, the gate in the north fence opens. Walk through it to escape.
- Spare batteries lie by the campfire and inside the cabins.
- Crouching is slow but quiet. Sprinting is fast but loud and uses stamina.
- You can swim in the lake (swim into the bank to climb out) and climb the watchtower ladder. Antler Hollow can do neither.

| Key | Action |
|---|---|
| WASD / arrows | Move |
| Mouse | Look |
| Shift | Sprint |
| Ctrl / C | Crouch |
| F | Flashlight |
| E | Open or close a door |
| W / S at the ladder | Climb up / down (face the ladder) |
| Esc | Pause |
| R | Restart after escaping or being caught |

## Running it

Needs Godot 4.8 (.NET build) and the .NET SDK.

```bash
godot-mono --path .
```

Automated checks (movement, swimming, ladder, doors, keys, gate, batteries, the stalker's senses, freezing in the light, catching, restart):

```bash
godot-mono --headless --path . -- --selftest
```

A bot that plays the whole game and saves screenshots and a log to `screenshots/autoplay/`:

```bash
godot-mono --path . -- --autoplay --autoplay-speed=2
```

A flat test field to look at Antler Hollow up close (Tab switches to the game's night lighting):

```bash
godot-mono --path . res://scenes/TestField.tscn
```

See `AGENTS.md` for every command, the test workflow and the project rules.

## How it is built

- **Level:** `scripts/Level/LevelBuilder.cs` builds the camp from code when the game starts: terrain, lake, pier, fence and gate, cabins, bus, watchtower, campfire and about 900 trees. `Terrain.SampleHeight` returns the exact height of the ground triangles, so every tree and building sits on the ground. The navigation mesh is baked at start-up.
- **Stalker:** `scripts/Creatures/Creature.cs` is a state machine (patrol, investigate, chase, search) that walks the navigation mesh, with sight and hearing that grow with every key.
- **Sound:** `scripts/Audio/SoundSynth.cs` makes every sound in code (wind, footsteps, bone clicks, the gate creak, the chase sting, the heartbeat), so there are no audio files.
- **Models:** Antler Hollow, the dead trees and the low-poly pines are built by Python scripts for Blender in `tools/blender/`. `convert_models.py` turns the downloaded scenery into `.glb` files.

## Credits

These scenery models are used under [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/). Their textures were scaled down to at most 1024 px:

- "[Pine Tree - PS1 Low Poly](https://sketchfab.com/3d-models/pine-tree-ps1-low-poly-d71ceeb303644e649d09fe8038aa5e47)" by [Wersaus33](https://sketchfab.com/wersaus33)
- "[Worn Shed PBR Game-Ready](https://sketchfab.com/3d-models/worn-shed-pbr-game-ready-be6edd62e55a4f9a99da940fc164a5b9)" by [donnichols](https://sketchfab.com/donnichols)
- "[Abandoned School Bus - Rusty Low Poly bus](https://sketchfab.com/3d-models/abandoned-school-bus-rusty-low-poly-bus-3711f6512b5d4a8fb15c6a6a1ffb1dfc)" by [nyronix](https://sketchfab.com/nyronix)
- "[Wooden Watchtower](https://sketchfab.com/3d-models/wooden-watchtower-6ae46294301a480c8c6d4968ec2cdb76)" by [MaX3Dd](https://sketchfab.com/MaX3Dd)
- "[Simple Wooden Pier or Dock](https://sketchfab.com/3d-models/simple-wooden-pier-or-dock-5bf117cb734a46559d10971c3098165c)" by [Jungle Jim](https://sketchfab.com/jungle_jim)

The `addons/godot_ai` editor plugin is [Godot AI](https://github.com/hi-godot/godot-ai) (MIT licence, included in its folder). It lets AI assistants drive the editor during development and isn't part of the game.

Everything else (code, Antler Hollow, dead trees and low-poly pines, sounds, level) was made for this project.
