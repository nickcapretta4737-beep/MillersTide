"""blender -b --factory-startup --disable-autoexec -P tools/turret/export.py -- <zip> [--preview]"""
import math
from pathlib import Path
import struct
import sys
from zipfile import ZipFile
import bpy
from mathutils import Vector, Matrix

project = Path(__file__).resolve().parents[2]
out = project / 'Mod/GameData/Worlds/MillerTide/Turret'
work = project / 'obj/Turret'
work.mkdir(parents=True, exist_ok=True)
args = sys.argv[sys.argv.index('--') + 1:]
fbx = work / 'turret.fbx'
with ZipFile(args[0]) as archive:
    fbx.write_bytes(archive.read('source/sung may da animetion.fbx'))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(fbx), use_image_search=False, use_anim=False)
scene = bpy.context.scene
frame, housing, wired, wreck = 1, 2, 4, 8
all_stages = frame | housing | wired | wreck
pieces = []
body, carbon, metal, orange, brass, ceramic = range(6)

# Use the rest pose, without the FBX's unrelated looping pan and recoil.
# Leave a gap between two of the five mounting feet for the front connector.
for name, stages in [('9_L', all_stages), ('8_L', frame | housing | wired),
                     ('7_L', housing | wired), ('7_L.001', wired)]:
    ob = bpy.data.objects[name]
    ob.parent = None
    ob.matrix_world = (Matrix.Translation((0, 0, -.94 + .07889342 * .44))
                       @ Matrix.Rotation(math.radians(28 if name == '9_L' else 0), 4, 'Z')
                       @ Matrix.Scale(.44, 4))
    pieces.append((ob, body, stages))


def part(name, color, stages, bevel=0):
    ob = bpy.context.object
    ob.name = name
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if bevel:
        mod = ob.modifiers.new('Edge', 'BEVEL')
        mod.width, mod.segments, mod.harden_normals = bevel, 2, True
        bpy.ops.object.modifier_apply(modifier=mod.name)
    pieces.append((ob, color, stages))
    return ob


def box(name, center, size, color, stages=wired, bevel=0, turn=0):
    bpy.ops.mesh.primitive_cube_add(size=1, location=center)
    bpy.context.object.scale = size
    ob = part(name, color, stages, bevel)
    ob.rotation_euler.z = turn
    return ob


def cylinder(name, center, radius, depth, color, stages=wired, sides=16, axis='Z'):
    bpy.ops.mesh.primitive_cylinder_add(vertices=sides, radius=radius, depth=depth, location=center,
                                        rotation=(math.pi / 2 if axis == 'Y' else 0, 0, 0))
    part(name, color, stages)


# Coordinates in metres from the structure's centre, Z up in Blender.
cylinder('Bearing plate', (0, 0, -.97), .464, .06, carbon, all_stages, 24)
for n in range(5):
    angle = math.radians(54 + 72*n)
    x, y = math.cos(angle), math.sin(angle)
    box('Mounting shoe', (.586*x, .586*y, -.97), (.407, .236, .06), carbon, all_stages, .009, angle)
    for s in (-1, 1):
        cylinder('Foot bolt', (.754*x - s*.093*y, .754*y + s*.093*x, -.936),
                 .016, .022, metal, all_stages, 6)

# Recessed power console, protected rocker and two cable clamps. Native
# small-grid centres are at +0.50 and +1.00. Their cable joins at +0.75.
box('Feed channel', (0, .477, -.893), (.258, .257, .191), carbon, housing | wired, .019)
box('Input panel', (0, .601, -.839), (.343, .166, .322), metal, housing | wired, .015)
box('Bezel', (0, .685, -.831), (.309, .026, .274), carbon, bevel=.01)
box('Power', (0, .703, -.775), (.194, .051, .098), orange, bevel=.008)
for s in (-1, 1):
    box('Rocker guard', (s*.128, .709, -.775), (.027, .064, .14), metal, bevel=.005)
    cylinder('Fastener', (s*.128, .698, -.887), .011, .01, brass, sides=6, axis='Y')
    box('Clip', (s*.068, .718, -.963), (.043, .081, .071), orange, bevel=.006)
    box('Clip foot', (s*.068, .719, -.98), (.031, .083, .037), carbon, bevel=.004)
    for i in range(3):
        box('Cooling fin', (s*.173, .597, -.74-i*.036), (.018, .108, .018), carbon, bevel=.004)
for x in (-.052, 0, .052):
    box('Grip', (x, .73, -.775), (.009, .006, .064), carbon, bevel=.002)
box('Power label', (0, .702, -.873), (.105, .008, .065), ceramic, bevel=.003)
for pts in [[(-.006, .026), (.018, .026), (-.006, -.007), (-.021, -.007)],
            [(.008, .007), (.021, .007), (-.013, -.026), (-.006, -.007)]]:
    mesh = bpy.data.meshes.new('Lightning')
    mesh.from_pydata([(x, .707, -.873+z) for x,z in pts], [], [[0, 1, 2, 3]])
    symbol = bpy.data.objects.new('Lightning', mesh)
    scene.collection.objects.link(symbol)
    pieces.append((symbol, carbon, wired))
for pos, radius, depth, color in [(.7, .035, .043, metal), (.72, .034, .025, carbon),
                                  (.731, .033, .012, brass), (.744, .032, .016, carbon),
                                  (.751, .025, .006, brass), (.755, .019, .004, carbon)]:
    cylinder('Cable gland', (0, pos, -.965), radius, depth, color, axis='Y')
bpy.context.view_layer.update()

# One vertex stream shared by the build stages, one index list per finish and
# stage mask. Swap Y and Z and reverse winding for Unity's coordinate system.
vertices, groups = {}, {}
for ob, color, stages in pieces:
    mesh = ob.data
    mesh.calc_loop_triangles()
    uv = mesh.uv_layers.active
    transform = ob.matrix_world
    normal = transform.to_3x3().inverted().transposed()
    indices = groups.setdefault((stages, color), [])
    for tri in mesh.loop_triangles:
        for loop in reversed(tri.loops):
            v = transform @ mesh.vertices[mesh.loops[loop].vertex_index].co
            n = (normal @ mesh.corner_normals[loop].vector).normalized()
            tex = uv.data[loop].uv if uv else (0, 0)
            data = struct.pack('<8f', *v.xzy, *n.xzy, *tex)
            indices.append(vertices.setdefault(data, len(vertices)))

assert len(vertices) < 65536 and len(groups) < 32
with (out / 'Defense.mesh').open('wb') as file:
    file.write(struct.pack('<4sHH', b'MTD1', len(vertices), len(groups)))
    file.writelines(vertices)
    for (mask, slot), indices in groups.items():
        file.write(struct.pack('<BBI', mask, slot, len(indices)))
        file.write(struct.pack(f'<{len(indices)}H', *indices))
print('Exported', len(vertices), 'vertices', sum(map(len, groups.values()))//3, 'triangles', flush=True)
if '--preview' in args:
    exec((Path(__file__).parent / 'preview.py').read_text(encoding='utf8'))
