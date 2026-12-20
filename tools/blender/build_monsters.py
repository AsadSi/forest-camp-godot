"""
Builds Antler Hollow as a low-poly, flat-shaded model and exports it as glTF (.glb).
(The other creatures are downloaded, rigged models: see Assets/Art/Characters.)

Run from the repo root:
    blender -b --factory-startup --python Tools/Blender/build_monsters.py

Every creature is a hierarchy of parts whose origins sit at their joints
(Neck, ShoulderL/R, HipL/R, ...). Unity swings these parts procedurally
(see MonsterAnimator.cs), so no skeleton or animation clips are needed.
Models face -Y in Blender, which the exporter turns into +Z (forward) in Unity.
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

OUT_DIR = os.path.join(os.getcwd(), "assets", "models", "generated")

# Palette of the silhouette style. Names matter: Unity maps materials by name.
PALETTE = {
    "Silhouette": (0.012, 0.013, 0.017, 1),  # near black body
    "Rag": (0.03, 0.025, 0.02, 1),           # rotted cloth
    "Mask": (0.36, 0.34, 0.31, 1),           # pale blank face
    "Bone": (0.58, 0.54, 0.46, 1),
    "Pale": (0.36, 0.40, 0.38, 1),           # waterlogged skin
    "Hair": (0.006, 0.007, 0.008, 1),
    "Bark": (0.03, 0.022, 0.016, 1),
    "Antler": (0.18, 0.16, 0.13, 1),
    "Eye": (1.0, 0.55, 0.15, 1),             # glowing ember eyes
}


# ---------------------------------------------------------------- helpers

def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name):
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = PALETTE[name]
    bsdf.inputs["Roughness"].default_value = 0.9
    if name == "Eye":
        bsdf.inputs["Emission Color"].default_value = PALETTE[name]
        bsdf.inputs["Emission Strength"].default_value = 4.0
    return mat


class Part:
    """A mesh object whose origin is the joint it rotates around."""

    def __init__(self, name, joint, parent=None):
        self.bm = bmesh.new()
        self.name = name
        self.joint = Vector(joint)
        self.parent = parent
        self.mats = []

    def _mat_index(self, mat):
        if mat not in self.mats:
            self.mats.append(mat)
        return self.mats.index(mat)

    def _add(self, geom_verts, mat, jitter, rng):
        idx = self._mat_index(mat)
        verts = [v for v in geom_verts if isinstance(v, bmesh.types.BMVert)]
        faces = {f for v in verts for f in v.link_faces}
        for f in faces:
            f.material_index = idx
        if jitter > 0:
            for v in verts:
                v.co += Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))) * jitter

    def limb(self, a, b, r1, r2, mat="Silhouette", seg=6, jitter=0.0, rng=None):
        """Tapered cylinder from point a to point b (world space)."""
        a, b = Vector(a), Vector(b)
        d = b - a
        res = bmesh.ops.create_cone(self.bm, cap_ends=True, segments=seg, radius1=r1, radius2=r2, depth=d.length)
        rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
        m = Matrix.Translation((a + b) / 2 - self.joint) @ rot
        bmesh.ops.transform(self.bm, matrix=m, verts=res["verts"])
        self._add(res["verts"], mat, jitter, rng or random.Random(0))

    def blob(self, center, size, mat="Silhouette", seg=8, rings=6, jitter=0.0, rng=None, rot=(0, 0, 0)):
        """Squashed low-poly sphere."""
        res = bmesh.ops.create_uvsphere(self.bm, u_segments=seg, v_segments=rings, radius=1.0)
        m = (Matrix.Translation(Vector(center) - self.joint)
             @ Matrix.Rotation(rot[2], 4, "Z") @ Matrix.Rotation(rot[1], 4, "Y") @ Matrix.Rotation(rot[0], 4, "X")
             @ Matrix.Diagonal(Vector(size)).to_4x4())
        bmesh.ops.transform(self.bm, matrix=m, verts=res["verts"])
        self._add(res["verts"], mat, jitter, rng or random.Random(0))

    def box(self, center, size, mat="Silhouette", rot=(0, 0, 0), taper=1.0):
        """Box, optionally tapered toward +Z (taper = top size / bottom size)."""
        res = bmesh.ops.create_cube(self.bm, size=1.0)
        for v in res["verts"]:
            if v.co.z > 0:
                v.co.x *= taper
                v.co.y *= taper
        m = (Matrix.Translation(Vector(center) - self.joint)
             @ Matrix.Rotation(rot[2], 4, "Z") @ Matrix.Rotation(rot[1], 4, "Y") @ Matrix.Rotation(rot[0], 4, "X")
             @ Matrix.Diagonal(Vector(size)).to_4x4())
        bmesh.ops.transform(self.bm, matrix=m, verts=res["verts"])
        self._add(res["verts"], mat, 0, None)

    def build(self, collection):
        mesh = bpy.data.meshes.new(self.name)
        self.bm.normal_update()
        self.bm.to_mesh(mesh)
        self.bm.free()
        for m in self.mats:
            mesh.materials.append(material(m))
        for p in mesh.polygons:
            p.use_smooth = False  # faceted look
        obj = bpy.data.objects.new(self.name, mesh)
        collection.objects.link(obj)
        obj.location = self.joint
        return obj


def assemble(name, parts):
    """parts: list of Part. Parent each to its .parent (by name), keeping world positions."""
    col = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(col)
    root = bpy.data.objects.new(name, None)
    col.objects.link(root)
    objs = {}
    for p in parts:
        objs[p.name] = (p.build(col), p.parent)
    bpy.context.view_layer.update()
    for pname, (obj, parent) in objs.items():
        par = objs[parent][0] if parent else root
        obj.parent = par
        obj.matrix_parent_inverse = par.matrix_world.inverted()  # keep the part where it is
    bpy.context.view_layer.update()
    return root


def export(root, filename):
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for c in root.children_recursive:
        c.select_set(True)
    bpy.context.view_layer.update()
    os.makedirs(OUT_DIR, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT_DIR, filename), use_selection=True, export_format="GLB", export_yup=True)


# ---------------------------------------------------------------- creatures
# Coordinates: Z up, character faces -Y, X = its left/right (+X = character's left side).

def antler_hollow():
    """A simple, solid silhouetted figure with a deer skull and broad antlers."""
    hip, shoulder = 1.3, 2.2
    body = Part("Body", (0, 0, hip))
    body.blob((0, 0, 1.75), (0.38, 0.24, 0.67), seg=10, rings=6)
    body.blob((0, 0, 2.18), (0.47, 0.25, 0.25), seg=10, rings=6)
    body.blob((0, 0, 1.22), (0.28, 0.2, 0.25), seg=8, rings=6)
    body.limb((0, 0, 2.25), (0, 0, 2.5), 0.11, 0.09, seg=8)

    head = Part("Head", (0, 0, 2.45), "Body")
    head.blob((0, -0.04, 2.67), (0.2, 0.23, 0.28), "Mask", seg=10, rings=6)
    head.blob((0, -0.25, 2.56), (0.13, 0.25, 0.12), "Mask", seg=8, rings=6)
    for s in (1, -1):
        head.blob((s * 0.1, -0.235, 2.72), (0.055, 0.035, 0.06), "Silhouette", seg=8, rings=4)
        head.blob((s * 0.1, -0.267, 2.72), (0.018, 0.012, 0.018), "Eye", seg=6, rings=4)
        # Thick main branches and two short tines keep the silhouette readable.
        head.limb((s * 0.1, 0, 2.84), (s * 0.3, 0.02, 3.18), 0.055, 0.035, "Antler", seg=6)
        head.limb((s * 0.3, 0.02, 3.18), (s * 0.47, 0.03, 3.42), 0.035, 0.012, "Antler", seg=6)
        head.limb((s * 0.25, 0.02, 3.1), (s * 0.48, -0.02, 3.2), 0.032, 0.012, "Antler", seg=6)
        head.limb((s * 0.36, 0.025, 3.29), (s * 0.3, 0.06, 3.5), 0.025, 0.008, "Antler", seg=6)

    parts = [body, head]
    for side, s in (("L", 1), ("R", -1)):
        arm = Part("Arm" + side, (s * 0.38, 0, shoulder), "Body")
        arm.limb((s * 0.38, 0, shoulder), (s * 0.52, 0.02, 1.55), 0.1, 0.075, seg=8)
        arm.limb((s * 0.52, 0.02, 1.55), (s * 0.46, -0.1, 0.98), 0.075, 0.05, seg=8)
        arm.blob((s * 0.46, -0.1, 0.91), (0.075, 0.08, 0.13), seg=8, rings=4)

        leg = Part("Leg" + side, (s * 0.17, 0, hip), "Body")
        leg.limb((s * 0.17, 0, 1.3), (s * 0.22, -0.04, 0.7), 0.13, 0.095, seg=8)
        leg.limb((s * 0.22, -0.04, 0.7), (s * 0.22, 0.03, 0.14), 0.095, 0.065, seg=8)
        leg.blob((s * 0.22, -0.08, 0.1), (0.12, 0.22, 0.1), "Bark", seg=8, rings=4)
        parts += [arm, leg]
    return assemble("AntlerHollow", parts)


def main():
    builders = {"AntlerHollow.glb": antler_hollow}
    for filename, fn in builders.items():
        reset_scene()
        root = fn()
        export(root, filename)
        print("exported", filename)


main()
