"""Run as part of export.py --preview. Preview and thumbnail use the exported model."""
scene.render.engine = 'CYCLES'
scene.cycles.samples = 10
scene.cycles.max_bounces = 4
scene.cycles.use_denoising = True
scene.world = bpy.data.worlds.new('Studio')
scene.world.color = (.18, .22, .25)
scene.render.image_settings.file_format = 'PNG'
scene.render.image_settings.color_mode = 'RGBA'
scene.view_settings.view_transform = 'AgX'
scene.view_settings.look = 'AgX - Medium High Contrast'


def material(name, rgb, metallic, roughness):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    shader = mat.node_tree.nodes['Principled BSDF']
    shader.inputs['Base Color'].default_value = (*[(c/255.)**2.2 for c in rgb], 1)
    shader.inputs['Metallic'].default_value = metallic
    shader.inputs['Roughness'].default_value = roughness
    return mat


def texture(name, linear=False):
    tex = tree.nodes.new('ShaderNodeTexImage')
    tex.image = bpy.data.images.load(str(out / name))
    if linear:
        tex.image.colorspace_settings.name = 'Non-Color'
        tex.image.alpha_mode = 'CHANNEL_PACKED'
    return tex


paints = [material('Turret', (255, 255, 255), .32, .52),
          material('Graphite', (30, 42, 56), .26, .72),
          material('Steel', (126, 151, 167), .6, .47),
          material('Switch', (250, 106, 20), .09, .64),
          material('Copper', (198, 100, 52), .58, .35),
          material('Ceramic', (228, 230, 216), .16, .57)]
tree = paints[0].node_tree
shader = tree.nodes['Principled BSDF']
link = tree.links.new
link(texture('Albedo.jpg').outputs[0], shader.inputs['Base Color'])
mask = texture('Metallic.png', True)
split = tree.nodes.new('ShaderNodeSeparateColor')
link(mask.outputs[0], split.inputs[0])
link(split.outputs[0], shader.inputs['Metallic'])
invert = tree.nodes.new('ShaderNodeMath')
invert.operation = 'SUBTRACT'
invert.inputs[0].default_value = 1
link(mask.outputs[1], invert.inputs[1])
link(invert.outputs[0], shader.inputs['Roughness'])
normal_map = tree.nodes.new('ShaderNodeNormalMap')
link(texture('Normal.png', True).outputs[0], normal_map.inputs['Color'])
link(normal_map.outputs[0], shader.inputs['Normal'])
for ob, color, stages in pieces:
    ob.hide_render = (stages & wired) == 0
    ob.data.materials.clear()
    ob.data.materials.append(paints[color])


def point(obj, target):
    obj.rotation_euler = (Vector(target)-obj.location).to_track_quat('-Z', 'Y').to_euler()


def light(pos, tint, energy, size):
    bpy.ops.object.light_add(type='AREA', location=pos)
    ob = bpy.context.object
    ob.data.color, ob.data.energy, ob.data.size = tint, energy, size
    point(ob, (0, 0, -.5))


light((2, 2, 4), (1, .92, .80), 380, 3)
light((-2, -3, 2), (.6, .76, 1), 450, 2)
light((-2, 3, 1), (.81, .89, 1), 115, 2)
light((3, -2, .7), (1, .62, .37), 155, 1)
bpy.ops.object.camera_add(location=(2.35, 3.55, .98))
scene.camera = camera = bpy.context.object
point(camera, (0, 0, -.488))
camera.data.type = 'ORTHO'


def render(path, scale, w, h):
    camera.data.ortho_scale = scale
    scene.render.resolution_x, scene.render.resolution_y = w, h
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)


scene.render.film_transparent = True
render(out / 'Icon.png', 1.97, 192, 192)
scene.render.film_transparent = False
bpy.ops.mesh.primitive_plane_add(size=80, location=(0, 0, -1.001))
bpy.context.object.data.materials.append(material('Deck', (51, 63, 78), .25, .65))
render(work / 'Turret.png', 2.35, 1200, 940)
