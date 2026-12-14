"""Build a game-ready split-firewood pile in an isolated Blender background process

Run blender --background --factory-startup --python SourceAssets/Campfire/build_campfire.py
The FBX and atlas go under Assets, while the editable blend and preview stay outside it
"""

import json
import math
import random
import struct
import zlib
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix, Vector


PROJECT = Path(__file__).resolve().parents[2]
ASSET = PROJECT / "Assets/_Project/Graphics/3DModel/Campfire"
SOURCE = PROJECT / "SourceAssets/Campfire"
REVIEW = PROJECT / "Artifacts/Campfire"
RNG = random.Random(7304)
VERTICES, FACES, UVS = [], [], []


def png_chunk(kind, data):
    """Encode one PNG chunk with a CRC, used by the original procedural atlas"""
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xffffffff)


def make_atlas(path):
    """Write a 256px atlas with bark, split wood, end grain and charred bark tiles

    path is the new asset filename; no existing images or external textures are used
    """
    size = 256
    rows = bytearray()
    for py in range(size):
        rows.append(0)
        y = size - 1 - py
        for x in range(size):
            tile_x, tile_y = x // 128, y // 128
            u, v = (x % 128) / 127, (y % 128) / 127
            noise = RNG.uniform(-3.5, 3.5)
            grain = math.sin(v * 87 + math.sin(u * 12) * 0.65)
            fine = math.sin(v * 183 + u * 3)
            if tile_y == 0 and tile_x == 0:
                stripe = -18 if grain < -0.83 else 0
                fleck = 6 if math.sin(v * 23 + u * 4) > .6 else 0
                shade = stripe + grain * 5 + fine * 2 + fleck + noise
                base = (99, 59, 33)
            elif tile_y == 0:
                shade = grain * 6 + fine * 2 + noise
                if abs(math.sin(v * 19 + math.sin(u * 7) * .14)) < .035:
                    shade -= 19
                base = (166, 119, 69)
            elif tile_x == 0:
                dx, dy = (u - .5) * 2, (v - .5) * 2
                angle = math.atan2(dy, dx)
                radius = math.hypot(dx * .98, dy * 1.03)
                rings = math.sin(radius * 31 + math.sin(angle * 3) * .5 + math.sin(angle * 7) * .2)
                shade = noise + rings * 5 - (20 if rings > .72 else 0)
                if radius < .13:
                    shade -= 18
                for crack in (-2.3, -.35, 1.45):
                    delta = abs(math.atan2(math.sin(angle - crack), math.cos(angle - crack)))
                    if .3 < radius < 1.0 and delta < .018 + radius * .009:
                        shade -= 55
                base = (190, 145, 87)
            else:
                shade = grain * 4 + noise - (9 if grain < -.8 else 0)
                base = (49, 38, 29)
            rows.extend(max(0, min(255, round(c + shade))) for c in base)
    header = struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0)
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", header)
                     + png_chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + png_chunk(b"IEND", b""))


def atlas_uv(tile, u, v):
    """Map a 0..1 coordinate into an atlas tile with a four-pixel bleed margin"""
    x, y = ((0, 0), (1, 0), (0, 1), (1, 1))[tile]
    return ((x + .03 + .94 * u) / 2, (y + .03 + .94 * v) / 2)


def face(indices, coordinates):
    """Append one polygon and its per-corner UVs to the single export mesh"""
    FACES.append(indices)
    UVS.append(coordinates)


def log(center, length, radius, yaw, roll=0, charred=False):
    """Create one closed D-section split log with beveled ends and mapped cut faces

    center is XYZ in metres, yaw and roll are degrees, and charred darkens the bark
    Returns no object; geometry is appended to the combined export mesh
    """
    transform = Matrix.Rotation(math.radians(yaw), 4, 'Z') @ Matrix.Rotation(math.radians(roll), 4, 'X')
    start = len(VERTICES)
    angles = [math.radians(27 - i * 39) for i in range(7)]
    # The last side is a broad split surface, with bark on the curved exterior
    cross = [(math.cos(a), math.sin(a)) for a in angles]
    sections = [(-.5, .90), (-.474, 1.0), (0.04, 1.035), (.474, .98), (.5, .88)]
    jitter = [RNG.uniform(.96, 1.04) for _ in cross]
    for axis, taper in sections:
        for i, (y, z) in enumerate(cross):
            point = Vector((axis * length, y * radius * taper * jitter[i], z * radius * taper * jitter[i]))
            VERTICES.append(tuple(transform @ point + Vector(center)))
    count = len(cross)
    for section in range(len(sections) - 1):
        for i in range(count):
            j = (i + 1) % count
            tile = 1 if i == count - 1 else (3 if charred else 0)
            u0, u1 = sections[section][0] + .5, sections[section + 1][0] + .5
            v0, v1 = i / count, (i + 1) / count
            if tile == 1:
                v0, v1 = .1, .9
            face((start + section * count + i, start + (section + 1) * count + i,
                  start + (section + 1) * count + j, start + section * count + j),
                 [atlas_uv(tile, u0, v0), atlas_uv(tile, u1, v0),
                  atlas_uv(tile, u1, v1), atlas_uv(tile, u0, v1)])
    for side, section in ((-1, 0), (1, len(sections) - 1)):
        axis, taper = sections[section]
        point = transform @ Vector((axis * length, 0, -.12 * radius)) + Vector(center)
        hub = len(VERTICES)
        VERTICES.append(tuple(point))
        for i in range(count):
            j = (i + 1) % count
            indices = (hub, start + section * count + i, start + section * count + j)
            a, b = cross[i], cross[j]
            coordinates = [atlas_uv(2, .5, .44), atlas_uv(2, .5 + a[0] * .47, .5 + a[1] * .47),
                           atlas_uv(2, .5 + b[0] * .47, .5 + b[1] * .47)]
            if side < 0:
                indices, coordinates = indices[::-1], coordinates[::-1]
            face(indices, coordinates)


def material(name, color, texture=None):
    """Create a matte shader material, optionally using the original point-filtered atlas"""
    result = bpy.data.materials.new(name)
    result.use_nodes = True
    shader = next(n for n in result.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    shader.inputs["Base Color"].default_value = (*color, 1)
    shader.inputs["Roughness"].default_value = .95
    if texture:
        node = result.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = bpy.data.images.load(str(texture))
        node.interpolation = "Closest"
        result.node_tree.links.new(node.outputs["Color"], shader.inputs["Base Color"])
    return result


def aim(obj, point):
    """Aim a camera or studio light at the supplied XYZ point"""
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat('-Z', 'Y').to_euler()


def main():
    """Build, validate and export the pile, then render an isolated three-quarter preview"""
    for path in (ASSET / "Textures", SOURCE, REVIEW):
        path.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    scene.unit_settings.system = 'METRIC'
    scene.unit_settings.scale_length = 1.0
    atlas_path = ASSET / "Textures/CampfireWood.png"
    make_atlas(atlas_path)

    # Three crossed courses of firewood leave a small pocket for a future flame effect
    log((0, -.235, .145), 1.12, .145, -7, -4)
    log((0, .235, .145), 1.08, .145, 8, 5)
    log((-.245, -.01, .325), 1.04, .135, 82, -8)
    log((.245, .01, .325), 1.08, .135, 98, 9)
    log((-.025, -.105, .49), .88, .112, -13, -8)
    log((.025, .135, .49), .91, .112, 16, 10)
    log((.025, 0, .245), .64, .065, 44, 18, True)
    # Small split kindling adds irregularity without introducing rocks or flame geometry
    for center, length, yaw in [((.13, -.36, .032), .4, 22), ((-.19, .32, .031), .33, -30),
                                ((.36, .16, .037), .34, 62)]:
        log(center, length, .032, yaw, 8)

    # Normalize the lowest vertex to the ground while keeping the centre at the interaction origin
    ground = min(v[2] for v in VERTICES)
    vertices = [(x, y, z - ground) for x, y, z in VERTICES]
    mesh = bpy.data.meshes.new("Campfire_Wood_Mesh")
    mesh.from_pydata(vertices, [], FACES)
    mesh.update()
    layer = mesh.uv_layers.new(name="UVMap")
    for polygon, coordinates in zip(mesh.polygons, UVS):
        for loop, coordinate in zip(polygon.loop_indices, coordinates):
            layer.data[loop].uv = coordinate
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    non_manifold = sum(not e.is_manifold for e in bm.edges)
    volume = bm.calc_volume(signed=True)
    bm.to_mesh(mesh)
    bm.free()
    mesh.calc_loop_triangles()
    assert non_manifold == 0 and volume > 0
    obj = bpy.data.objects.new("Campfire_Wood", mesh)
    scene.collection.objects.link(obj)
    obj.data.materials.append(material("Campfire_Wood", (1, 1, 1), atlas_path))
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    report = {"vertices": len(mesh.vertices), "triangles": len(mesh.loop_triangles),
              "non_manifold_edges": non_manifold, "volume_m3": volume,
              "materials": len(mesh.materials), "uv_layers": len(mesh.uv_layers),
              "size_metres": [max(v[i] for v in vertices) - min(v[i] for v in vertices) for i in range(3)]}
    (REVIEW / "mesh_validation.json").write_text(json.dumps(report, indent=2), encoding="utf-8")

    # Validate exporter enums against this installed Blender before using Unity's Y-up convention
    properties = bpy.ops.export_scene.fbx.get_rna_type().properties
    assert '-Z' in {e.identifier for e in properties['axis_forward'].enum_items}
    assert 'Y' in {e.identifier for e in properties['axis_up'].enum_items}
    bpy.ops.export_scene.fbx(filepath=str(ASSET / "CampfireWood.fbx"), use_selection=True,
                             object_types={'MESH'}, axis_forward='-Z', axis_up='Y',
                             apply_unit_scale=True, bake_space_transform=True,
                             use_mesh_modifiers=True, mesh_smooth_type='FACE', bake_anim=False,
                             path_mode='RELATIVE', add_leaf_bones=False)

    # The editable source contains just the asset; the studio is created after saving it
    for image in bpy.data.images:
        if image.source == 'FILE':
            image.filepath = bpy.path.relpath(image.filepath, start=str(SOURCE))
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE / "Campfire.blend"))
    bpy.ops.mesh.primitive_plane_add(size=200)
    plane = bpy.context.object
    plane.name = "Studio_Only_Floor"
    plane.location.z = -.008
    plane.data.materials.append(material("Studio_Only", (.11, .13, .145)))
    bpy.ops.object.camera_add(location=(1.8, -2.45, 1.8))
    camera = bpy.context.object
    aim(camera, (0, 0, .27))
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = 1.85
    scene.camera = camera
    for position, power, size in [((0, -2, 3), 420, 3), ((2, 1, 2), 250, 2)]:
        bpy.ops.object.light_add(type='AREA', location=position)
        light = bpy.context.object
        light.data.energy = power
        light.data.shape = 'DISK'
        light.data.size = size
        aim(light, (0, 0, .2))
    scene.world = bpy.data.worlds.new("Preview World")
    scene.world.use_nodes = True
    background = next(n for n in scene.world.node_tree.nodes if n.type == 'BACKGROUND')
    background.inputs['Color'].default_value = (.15, .17, .20, 1)
    background.inputs['Strength'].default_value = .4
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.render.resolution_x = scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = 'AgX'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.filepath = str(REVIEW / "Campfire_Preview.png")
    bpy.ops.render.render(write_still=True)
    print("CAMPFIRE_COMPLETE " + json.dumps(report))


if __name__ == "__main__":
    main()
