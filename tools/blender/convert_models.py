"""
Converts the downloaded models in ~/Documents/3D Models/1 In the game (and the local-only
FBX files in assets/LocalOnly) into .glb files that Godot imports directly.
Textures bigger than MAX_TEX are scaled down to keep the repository small.

Run from the project root:
    blender -b --factory-startup --python tools/blender/convert_models.py
"""
import os
import bpy

ROOT = os.getcwd()
SRC = os.path.expanduser("~/Documents/3D Models/1 In the game")
MAX_TEX = 1024

# (source file, extra texture folder or None, output .glb)
JOBS = [
    ("pine_tree_-_ps1_low_poly/scene.gltf", None, "assets/models/scenery/Pine.glb"),
    ("worn_shed_pbr_game-ready/scene.gltf", None, "assets/models/scenery/Shed.glb"),
    ("abandoned_school_bus_-_rusty_low_poly_bus/scene.gltf", None, "assets/models/scenery/Bus.glb"),
    ("wooden_watchtower/scene.gltf", None, "assets/models/scenery/Watchtower.glb"),
    ("simple_wooden_pier_or_dock/scene.gltf", None, "assets/models/scenery/Pier.glb"),
    ("miss-galaxy/source/Catwalk Walk Forward HighKnees.fbx", "miss-galaxy/textures", "assets/models/creatures/MissGalaxy.glb"),
    ("3d-anime-character-girl-for-blender/source/3D Anime Character girl full.blend",
     "3d-anime-character-girl-for-blender/textures", "assets/models/creatures/AnimeGirl.glb"),
    # Local-only: licence does not allow sharing these files (git-ignored).
    (os.path.join(ROOT, "assets/LocalOnly/Zombie/Zombie.fbx"), os.path.join(ROOT, "assets/LocalOnly/Zombie"),
     "assets/LocalOnly/Zombie/Zombie.glb"),
    (os.path.join(ROOT, "assets/LocalOnly/Alleyana/Alleyana.fbx"), os.path.join(ROOT, "assets/LocalOnly/Alleyana"),
     "assets/LocalOnly/Alleyana/Alleyana.glb"),
]


def load(path):
    if path.endswith(".blend"):
        bpy.ops.wm.open_mainfile(filepath=path)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        if path.endswith(".fbx"):
            bpy.ops.import_scene.fbx(filepath=path)
        else:
            bpy.ops.import_scene.gltf(filepath=path)


def relink_and_shrink(tex_dir):
    for img in bpy.data.images:
        if img.source != "FILE":
            continue
        if tex_dir and not img.has_data:
            candidate = os.path.join(tex_dir, os.path.basename(bpy.path.abspath(img.filepath)))
            if os.path.exists(candidate):
                img.filepath = candidate
                img.reload()
        if img.has_data and max(img.size) > MAX_TEX:
            f = MAX_TEX / max(img.size)
            img.scale(int(img.size[0] * f), int(img.size[1] * f))
            img.pack()


def main():
    for src, tex, out in JOBS:
        src_path = src if os.path.isabs(src) else os.path.join(SRC, src)
        if not os.path.exists(src_path):
            print("skipped (missing)", src_path)
            continue
        tex_dir = None if tex is None else (tex if os.path.isabs(tex) else os.path.join(SRC, tex))
        load(src_path)
        relink_and_shrink(tex_dir)
        out_path = os.path.join(ROOT, out)
        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        bpy.ops.export_scene.gltf(filepath=out_path, export_format="GLB", export_yup=True,
                                  export_image_format="JPEG", export_animations=True)
        print("exported", out, round(os.path.getsize(out_path) / 1e6, 1), "MB")


main()
