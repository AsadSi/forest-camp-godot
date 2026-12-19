"""
Builds the forest props in the same faceted silhouette style as the creatures.

Run from the repo root:
    blender -b --factory-startup --python Tools/Blender/build_props.py

Exports Assets/Art/Props/PineA.fbx, PineB.fbx, PineC.fbx and DeadTree.fbx.
Each tree's origin is at the base of the trunk; trunks are ~0.3 m wide so the
Unity builder can add a matching capsule collider.
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

OUT_DIR = os.path.join(os.getcwd(), "assets", "models", "generated")
COLORS = {"Needles": (0.02, 0.03, 0.025, 1), "Bark": (0.035, 0.026, 0.02, 1), "DeadWood": (0.06, 0.055, 0.05, 1)}


def mat(name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = COLORS[name]
    bsdf.inputs["Roughness"].default_value = 1.0
    return m


def obj_from(bm, name, mats):
    mesh = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    for m in mats:
        mesh.materials.append(mat(m))
    for p in mesh.polygons:
        p.use_smooth = False
    o = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(o)
    return o


def cone(bm, base, top, r1, r2, seg, mat_index, rng=None, jitter=0.0):
    base, top = Vector(base), Vector(top)
    d = top - base
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=seg, radius1=r1, radius2=r2, depth=d.length)
    rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    bmesh.ops.transform(bm, matrix=Matrix.Translation((base + top) / 2) @ rot, verts=res["verts"])
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mat_index
    if jitter and rng:
        for v in res["verts"]:
            v.co += Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))) * jitter
    return res["verts"]


def tier(bm, z, radius, height, seg, rng):
    """One drooping, ragged layer of branches: the rim is pulled down and pushed in/out at random."""
    verts = cone(bm, (0, 0, z), (0, 0, z + height), radius, 0.0, seg, 0)
    for v in verts:
        if v.co.z < z + 0.01:  # rim / cap ring
            r = Vector((v.co.x, v.co.y, 0)).length
            if r > 0.01:
                k = rng.uniform(0.75, 1.25)
                v.co.x *= k
                v.co.y *= k
                v.co.z -= rng.uniform(0.15, 0.55) * radius * 0.5  # droop


def pine(name, seed, height, tiers):
    rng = random.Random(seed)
    bm = bmesh.new()
    cone(bm, (0, 0, 0), (0, 0, height * 0.9), 0.17, 0.05, 6, 1, rng, 0.01)   # trunk
    base = height * 0.22
    for i in range(tiers):
        t = i / max(1, tiers - 1)
        r = (1.9 - 1.35 * t) * rng.uniform(0.9, 1.1)
        z = base + (height - base - 1.2) * t
        tier(bm, z, r, r * 1.25, rng.choice((7, 8, 9)), rng)
    return obj_from(bm, name, ["Needles", "Bark"])


def dead_tree(name, seed):
    rng = random.Random(seed)
    bm = bmesh.new()
    h = 5.5
    cone(bm, (0, 0, 0), (0.15, 0.1, h), 0.2, 0.04, 6, 0, rng, 0.015)
    for i in range(9):
        z = 1.6 + i * 0.42
        a = rng.uniform(0, math.tau)
        length = (1.6 - i * 0.12) * rng.uniform(0.6, 1.1)
        start = (0.15 * z / h, 0.1 * z / h, z)
        end = (start[0] + math.cos(a) * length, start[1] + math.sin(a) * length, z + rng.uniform(-0.4, 0.6))
        cone(bm, start, end, 0.05, 0.008, 4, 0)
    return obj_from(bm, name, ["DeadWood"])


def export(obj, filename):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    os.makedirs(OUT_DIR, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT_DIR, filename), use_selection=True, export_format="GLB", export_yup=True)


for fname, make in (("PineA.glb", lambda: pine("PineA", 11, 8.5, 5)),
                    ("PineB.glb", lambda: pine("PineB", 12, 7.0, 4)),
                    ("PineC.glb", lambda: pine("PineC", 13, 10.0, 6)),
                    ("DeadTree.glb", lambda: dead_tree("DeadTree", 14))):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    export(make(), fname)
    print("exported", fname)
