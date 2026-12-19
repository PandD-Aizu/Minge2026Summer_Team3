"""Build the CampStage replacement house with Blender, then export a textured FBX

Run: blender --background --factory-startup --python SourceAssets/CampHouse/build_house.py
Outputs use project-relative paths; the existing Unity scene is never edited
"""

import json
import math
import random
import shutil
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector


PROJECT = Path(__file__).resolve().parents[2]
OUTPUT = PROJECT / "Assets/_Project/Graphics/3DModel/CampHouse"
SOURCE = PROJECT / "SourceAssets/CampHouse"
PREVIEW = PROJECT / "Artifacts/CampHouse"
RNG = random.Random(131)
GROUPS = {"Body": [], "Roof": [], "Door": []}


def material(name, texture=None, color=(1, 1, 1, 1), roughness=0.9):
    """Create a matte material with an optional point-filtered wood texture

    Arguments are its export name, image filename, RGBA tint and surface roughness
    Returns the Blender material, for example material('Wood', 'WallWood.png')
    """
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    shader = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    shader.inputs["Base Color"].default_value = color
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Metallic"].default_value = 0
    if texture:
        image = bpy.data.images.load(str(OUTPUT / "Textures" / texture), check_existing=True)
        node = mat.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = image
        node.interpolation = "Closest"
        mat.node_tree.links.new(node.outputs["Color"], shader.inputs["Base Color"])
    return mat


def uv_project(obj):
    """Map each face using its dominant normal, keeping wall grain vertical

    obj is a newly created mesh; updates its first UV layer without changing geometry
    Example: uv_project(wall_board)
    """
    for layer in list(obj.data.uv_layers):
        obj.data.uv_layers.remove(layer)
    uv = obj.data.uv_layers.new(name="UVMap")
    offset = RNG.randrange(0, 16) / 16
    for face in obj.data.polygons:
        normal = face.normal
        for loop_index in face.loop_indices:
            p = obj.data.vertices[obj.data.loops[loop_index].vertex_index].co
            if abs(normal.z) > 0.8:
                u, v = p.x * 0.32, p.y * 0.28
            elif abs(normal.y) > 0.6:
                u, v = p.x * 0.32, p.z * 0.22
            else:
                u, v = p.y * 0.32, p.z * 0.22
            uv.data[loop_index].uv = (u + offset, v)


def finish(obj, group, mat, bevel=0.008):
    """Assign UVs and material, bevel hard edges, and register the finished part

    group selects Body, Roof or Door; returns the same mesh object
    Example: finish(part, 'Body', wood)
    """
    obj.data.materials.append(mat)
    uv_project(obj)
    if bevel:
        modifier = obj.modifiers.new("Small edge wear", "BEVEL")
        modifier.width = bevel
        modifier.segments = 1
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=modifier.name)
    GROUPS[group].append(obj)
    return obj


def box(name, center, size, group, mat, bevel=0.008):
    """Create a closed wooden block using its center and full XYZ dimensions

    group and mat control export grouping and appearance; returns the new object
    Example: box('Post', (0, 0, 1), (.2, .2, 2), 'Body', trim)
    """
    bpy.ops.mesh.primitive_cube_add(size=1, location=center)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(obj, group, mat, bevel)


def prism(name, points, front, back, group, mat, bevel=0.006):
    """Extrude an XZ polygon between two Y coordinates as a closed solid

    points are ordered XZ pairs; returns the mesh assigned to group and mat
    Example: prism('Gable', [(-2, 3), (2, 3), (0, 5)], -2, -1.8, 'Body', wood)
    """
    vertices = [(x, y, z) for y in (front, back) for x, z in points]
    count = len(points)
    faces = [tuple(reversed(range(count))), tuple(range(count, count * 2))]
    faces += [(i, (i + 1) % count, (i + 1) % count + count, i + count) for i in range(count)]
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return finish(obj, group, mat, bevel)


def beam(name, start, end, width, depth, group, mat):
    """Create a beam along two XYZ endpoints and return its mesh

    width and depth are local cross-section dimensions, for example a roof fascia
    Example: beam('Rafter', (0, 0, 4), (2, 0, 3), .15, .15, 'Roof', trim)
    """
    direction = Vector(end) - Vector(start)
    obj = box(name, (Vector(start) + Vector(end)) * 0.5,
              (width, depth, direction.length), group, mat)
    obj.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()
    return obj


def join_group(name, root, pivot=(0, 0, 0)):
    """Merge one export group and place its origin at the supplied pivot

    root is the exported parent; pivot is in Blender world units
    Returns the merged mesh, for example join_group('Door', root, hinge_position)
    """
    bpy.ops.object.select_all(action="DESELECT")
    objects = GROUPS[name]
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.object.join()
    obj = bpy.context.object
    obj.name = name
    bpy.context.scene.cursor.location = pivot
    bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    obj.parent = root
    return obj


def aim(obj, target):
    """Point the local negative Z axis of a camera or light toward target XYZ

    Mutates rotation only and returns nothing, for example aim(camera, (0, 0, 3))
    """
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def build():
    """Build and export the house, verify mesh topology, then render a preview

    Takes no arguments; writes FBX, editable blend source and validation JSON
    Example: build()
    """
    OUTPUT.mkdir(parents=True, exist_ok=True)
    (OUTPUT / "Textures").mkdir(exist_ok=True)
    PREVIEW.mkdir(parents=True, exist_ok=True)
    textures = PROJECT / "Assets/_Project/Graphics/Environment/Props"
    for original, output in [("home_sokumen.png", "WallWood.png"),
                             ("yane_sokumen.png", "RoofWood.png")]:
        shutil.copyfile(textures / original, OUTPUT / "Textures" / output)

    # Work only in a separate factory-startup Blender process
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1
    wood = material("CampHouse_WallWood", "WallWood.png")
    roof_wood = material("CampHouse_RoofWood", "RoofWood.png")
    trim = material("CampHouse_Trim", color=(0.135, 0.095, 0.066, 1))
    iron = material("CampHouse_Iron", color=(0.038, 0.030, 0.025, 1), roughness=0.72)

    root = bpy.data.objects.new("CampHouse", None)
    scene.collection.objects.link(root)
    root["front"] = "Blender -Y / Unity +Z"
    root["description"] = "CampStage wooden house, base-center origin, no interior"

    # Solid wall backing closes every plank seam; front has a real door aperture
    half = 2.5
    ridge = 7.25
    roof_half = 3.85
    slope = 0.70
    wall_top = ridge - half * slope
    door_half = 0.78
    door_top = 3.15
    for side in (-1, 1):
        box("Side wall backing", (side * 2.40, 0, wall_top / 2),
            (.20, 5, wall_top), "Body", wood)
    box("Back wall backing", (0, 2.40, wall_top / 2), (4.6, .20, wall_top), "Body", wood)
    for side in (-1, 1):
        width = half - door_half
        box("Front wall beside door", (side * (half + door_half) / 2, -2.40, wall_top / 2),
            (width, .20, wall_top), "Body", wood)
    box("Front lintel backing", (0, -2.40, (wall_top + door_top) / 2),
        (2 * door_half, .20, wall_top - door_top), "Body", wood)
    box("Closed underside", (0, 0, .05), (4.8, 4.8, .10), "Body", trim)
    box("Closed ceiling", (0, 0, wall_top - .05), (4.8, 4.8, .10), "Body", wood)

    # Individual low-poly boards add depth without relying on a flat facade image
    count = 20
    board_width = 5 / count
    for side in (-1, 1):
        for i in range(count):
            along = -half + (i + .5) * board_width
            box("Side vertical plank", (side * 2.505, along, wall_top / 2),
                (.075, board_width - .009, wall_top), "Body", wood, .004)
    for back in (False, True):
        y = 2.505 if back else -2.505
        for i in range(count):
            x0 = -half + i * board_width + .004
            x1 = x0 + board_width - .008
            z0 = 0 if back or x1 <= -door_half or x0 >= door_half else door_top
            # Trim the two opening-edge boards exactly to the jambs
            if not back and x0 < -door_half < x1:
                box("Opening left edge", ((x0 - door_half) / 2, y, door_top / 2),
                    (-door_half - x0, .075, door_top), "Body", wood, .003)
            if not back and x0 < door_half < x1:
                box("Opening right edge", ((door_half + x1) / 2, y, door_top / 2),
                    (x1 - door_half, .075, door_top), "Body", wood, .003)
            top0 = ridge - abs(x0) * slope
            top1 = ridge - abs(x1) * slope
            prism("Continuous facade plank", [(x0, z0), (x1, z0), (x1, top1), (x0, top0)],
                  y - .04, y + .04, "Body", wood, .004)
        prism("Closed gable backing", [(-half, wall_top), (half, wall_top), (0, ridge)],
              y - .015, y + .015, "Body", wood, .001)

    # Corner posts, low sill and recessed door casing retain a restrained silhouette
    for x in (-2.48, 2.48):
        for y in (-2.48, 2.48):
            box("Corner post", (x, y, wall_top / 2), (.19, .19, wall_top + .025), "Body", trim)
    for y in (-2.53, 2.53):
        if y < 0:
            for side in (-1, 1):
                box("Front sill", (side * 1.67, y, .13), (1.78, .13, .22), "Body", trim)
        else:
            box("Back sill", (0, y, .13), (5.07, .13, .22), "Body", trim)
    for x in (-2.53, 2.53):
        box("Side sill", (x, 0, .13), (.13, 5.07, .22), "Body", trim)
    for side in (-1, 1):
        box("Door jamb", (side * .85, -2.555, 1.63), (.17, .20, 3.26), "Body", trim)
    box("Door header", (0, -2.555, 3.28), (1.87, .20, .18), "Body", trim)
    box("Threshold", (0, -2.48, .055), (1.60, .30, .11), "Body", trim)

    # The roof is two closed sloped slabs with boards and complete fascia underneath
    roof_y = 2.87
    roof_thickness = .16
    for side in (-1, 1):
        outer = side * roof_half
        eave = ridge - roof_half * slope
        polygon = [(0, ridge - roof_thickness), (outer, eave - roof_thickness),
                   (outer, eave), (0, ridge)]
        prism("Solid roof slab", polygon, -roof_y, roof_y, "Roof", roof_wood, .008)
        # Boards run from ridge to eave; seams are shallow and never penetrate the slab
        for i in range(23):
            y0 = -roof_y + i * (2 * roof_y / 23) + .004
            y1 = -roof_y + (i + 1) * (2 * roof_y / 23) - .004
            outer_top = eave + .033 + RNG.uniform(-.004, .004)
            prism("Roof surface board", [(0, ridge), (outer, eave),
                  (outer, outer_top), (0, ridge + .033)], y0, y1, "Roof", roof_wood, .003)
        for y in (-roof_y - .018, roof_y + .018):
            beam("Gable fascia", (0, y, ridge - .035), (outer, y, eave - .035),
                 .15, .17, "Roof", trim)
        box("Eave fascia", (outer, 0, eave - .07), (.14, 2 * roof_y + .15, .22), "Roof", trim)
    box("Ridge cap", (0, 0, ridge + .035), (.17, 2 * roof_y + .17, .14), "Roof", roof_wood)

    # Door geometry and hardware share a hinge-side origin for future animation
    box("Door solid backing", (0, -2.345, 1.60), (1.50, .16, 3.02), "Door", wood)
    for i in range(6):
        x = -.75 + (i + .5) * .25
        box("Door vertical plank", (x, -2.435, 1.60), (.243, .035, 3.0), "Door", wood, .003)
    box("Handle backplate", (-.55, -2.468, 1.61), (.10, .025, .37), "Door", iron, .008)
    for z in (1.49, 1.73):
        box("Handle bracket", (-.55, -2.51, z), (.035, .085, .035), "Door", iron, .006)
    box("Handle grip", (-.55, -2.56, 1.61), (.045, .045, .28), "Door", iron, .012)
    for z in (.67, 2.57):
        box("Hinge leaf", (.64, -2.47, z), (.20, .025, .085), "Door", iron, .005)
        box("Hinge barrel", (.755, -2.45, z), (.065, .065, .14), "Door", iron, .01)

    body = join_group("Body", root)
    roof = join_group("Roof", root)
    door = join_group("Door", root, (.755, -2.345, .09))
    door["hinge_axis"] = "Local Z in Blender, local Y in Unity"
    door["opening_example"] = "Rotate local Y by 80 degrees in Unity"
    meshes = [body, roof, door]

    # Validate the actual export meshes, including UV coverage and closed components
    report = {"units": "meters", "parts": [], "textures": ["WallWood.png", "RoofWood.png"]}
    for obj in meshes:
        obj.data.calc_loop_triangles()
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        non_manifold = sum(not edge.is_manifold for edge in bm.edges)
        volume = bm.calc_volume(signed=True)
        bm.free()
        item = {"name": obj.name, "vertices": len(obj.data.vertices),
                "triangles": len(obj.data.loop_triangles), "non_manifold_edges": non_manifold,
                "signed_volume": volume, "uv_layers": len(obj.data.uv_layers),
                "origin": list(obj.location), "materials": [m.name for m in obj.data.materials]}
        assert non_manifold == 0, item
        assert volume > 0 and item["uv_layers"] == 1, item
        report["parts"].append(item)
    report["triangles"] = sum(p["triangles"] for p in report["parts"])
    (PREVIEW / "mesh_validation.json").write_text(json.dumps(report, indent=2), encoding="utf-8")

    # Export only the house, with relative external texture references and no rig/lights
    bpy.ops.object.select_all(action="DESELECT")
    for obj in [root] + meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(filepath=str(OUTPUT / "CampHouse.fbx"), use_selection=True,
                             object_types={"EMPTY", "MESH"}, global_scale=1,
                             apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True,
                             mesh_smooth_type="FACE", use_mesh_modifiers=True,
                             add_leaf_bones=False, bake_anim=False, path_mode="RELATIVE")
    for image in bpy.data.images:
        if image.source == "FILE":
            image.filepath = bpy.path.relpath(image.filepath, start=str(SOURCE))
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE / "CampHouse.blend"))

    # Studio-only preview camera and lights are not included in the exported model
    bpy.ops.object.camera_add(location=(11, -16, 10.2))
    camera = bpy.context.object
    aim(camera, (0, 0, 3.65))
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 11.8
    scene.camera = camera
    for location, energy, size in [((2, -9, 13), 1900, 8), ((-8, -2, 8), 1400, 7), ((5, 7, 11), 2200, 6)]:
        bpy.ops.object.light_add(type="AREA", location=location)
        light = bpy.context.object
        light.data.energy = energy
        light.data.shape = "DISK"
        light.data.size = size
        aim(light, (0, 0, 3.5))
    scene.world.use_nodes = True
    background = next(n for n in scene.world.node_tree.nodes if n.type == "BACKGROUND")
    background.inputs["Color"].default_value = (.17, .21, .25, 1)
    background.inputs["Strength"].default_value = .7
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 32
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1200
    scene.render.resolution_y = 1200
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = str(PREVIEW / "CampHouse_Preview.png")
    bpy.ops.render.render(write_still=True)
    print("CAMP_HOUSE_RESULT " + json.dumps(report))


if __name__ == "__main__":
    build()
