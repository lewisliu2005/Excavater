# 把 CAT 323D 的 .blend 轉成 Unity 可用的 FBX：
#   Root ─ Undercarriage（底盤、履帶）
#        └ Upper（上機體，迴旋中心）─ Boom（大臂）─ Stick（小臂）─ Bucket（挖斗）
#   油壓缸（Damped Track）保持獨立物件，名稱加上 AIM_目標名稱，讓 Unity 端改用 AimConstraint
import bpy, bmesh, mathutils, sys, json

args = sys.argv[sys.argv.index('--') + 1:]
OUT = args[0]
TARGET_TRIS = int(args[1]) if len(args) > 1 else 140000
INFO = OUT.replace('.fbx', '_info.json')

sc = bpy.context.scene
objs = {o.name: o for o in sc.objects}

def anc(o, name):
    while o:
        if o.name == name: return True
        o = o.parent
    return False

def group(o):
    if anc(o, 'Plane.022') or anc(o, 'Armature') or anc(o, 'Armature.004'): return 'Bucket'
    if anc(o, 'Plane.019'): return 'Stick'
    if anc(o, 'Plane.018'): return 'Boom'
    if anc(o, 'Cylinder.020'): return 'Upper'
    return 'Undercarriage'

# ---------- 關節中心（世界座標，Blender 單位為公尺） ----------
arm = objs['Armature']
bucket_pin = arm.matrix_world @ arm.data.bones['Bone'].head_local
pivots = {
    'Upper': objs['Cylinder.020'].matrix_world.translation.copy(),
    'Boom': objs['Plane.018'].matrix_world.translation.copy(),
    'Stick': objs['Plane.019'].matrix_world.translation.copy(),
    'Bucket': bucket_pin.copy(),
}
# 旋轉限制（弧度，Blender 物件本地 X 軸）
limits = {}
for n, g in [('Plane.018', 'Boom'), ('Plane.019', 'Stick'), ('Armature.004', 'Bucket')]:
    for c in objs[n].constraints:
        if c.type == 'LIMIT_ROTATION' and c.use_limit_x: limits[g] = [c.min_x, c.max_x]

# ---------- 降低細分、曲線轉網格 ----------
for o in sc.objects:
    for m in getattr(o, 'modifiers', []):
        if m.type == 'SUBSURF':
            m.levels = 0
            m.render_levels = 0
    if o.type == 'CURVE':
        o.data.resolution_u = 3
        o.data.bevel_resolution = 1

# Damped Track：記錄「誰對準誰」
aims = {}
for o in sc.objects:
    for c in o.constraints:
        if c.type == 'DAMPED_TRACK' and c.target:
            aims[o.name] = (c.target.name, c.track_axis)
aim_related = set(aims.keys()) | set(t for t, _ in aims.values())

# ---------- 簡化材質 ----------
def make_mat(name, color, metal=0.0, rough=0.5, alpha=1.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Base Color'].default_value = color
    b.inputs['Metallic'].default_value = metal
    b.inputs['Roughness'].default_value = rough
    if alpha < 1.0:
        b.inputs['Alpha'].default_value = alpha
        m.blend_method = 'BLEND'
    m.diffuse_color = color
    return m

M = {
    'Paint': make_mat('CAT_Paint', (0.55, 0.03, 0.03, 1), 0.1, 0.35),
    'Black': make_mat('CAT_Black', (0.03, 0.03, 0.03, 1), 0.0, 0.6),
    'Metal': make_mat('CAT_Metal', (0.45, 0.45, 0.47, 1), 0.8, 0.45),
    'Chrome': make_mat('CAT_Chrome', (0.85, 0.85, 0.87, 1), 1.0, 0.15),
    'Glass': make_mat('CAT_Glass', (0.05, 0.08, 0.1, 1), 0.0, 0.05, 0.6),
    'Track': make_mat('CAT_Track', (0.07, 0.07, 0.07, 1), 0.3, 0.7),
}

def map_mat(name, group_name):
    n = (name or '').lower()
    if 'glass' in n: return M['Glass']
    if 'black' in n or n == 'plastic' or 'plastic_2' in n: return M['Black']
    if 'clearcoat' in n: return M['Black']
    if 'brushed' in n: return M['Metal']
    if 'anisotropy' in n: return M['Track'] if group_name == 'Undercarriage' else M['Chrome']
    return M['Paint']

# ---------- 套用修改器、轉成網格（世界座標） ----------
dg = bpy.context.evaluated_depsgraph_get()
parts = []  # (group, name, mesh(world space), is_aim, origin_world)
for o in list(sc.objects):
    if o.type not in ('MESH', 'CURVE'): continue
    if o.hide_render or o.hide_get(): continue
    e = o.evaluated_get(dg)
    try:
        me = bpy.data.meshes.new_from_object(e, preserve_all_data_layers=False, depsgraph=dg)
    except Exception:
        continue
    if len(me.polygons) == 0: continue
    me.transform(o.matrix_world)
    g = group(o)
    for i, slot in enumerate(o.material_slots):
        if i < len(me.materials): me.materials[i] = map_mat(slot.material.name if slot.material else '', g)
    if len(me.materials) == 0: me.materials.append(map_mat('', g))
    parts.append((g, o.name, me, o.name in aim_related, o.matrix_world.translation.copy()))

tris_of = lambda me: sum(len(p.vertices) - 2 for p in me.polygons)

# ---------- 履帶鏈節（面實例）：先把單片減面，再依每個實例位置複製 ----------
def low_poly_copy(src_obj, target_tris):
    e = src_obj.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(e, depsgraph=dg)
    t = tris_of(me)
    if t > target_tris:
        tmp = bpy.data.objects.new('tmp_dec', me)
        sc.collection.objects.link(tmp)
        mod = tmp.modifiers.new('dec', 'DECIMATE')
        mod.ratio = target_tris / t
        bpy.context.view_layer.update()
        dg2 = bpy.context.evaluated_depsgraph_get()
        me2 = bpy.data.meshes.new_from_object(tmp.evaluated_get(dg2), depsgraph=dg2)
        bpy.data.objects.remove(tmp)
        me = me2
    return me

instancers = [o for o in sc.objects if o.instance_type == 'FACES' and o.children]
templates = {}
for inst_obj in instancers:
    for ch in inst_obj.children:
        lp = low_poly_copy(ch, 70)
        for i, slot in enumerate(ch.material_slots):
            if i < len(lp.materials): lp.materials[i] = M['Track']
        if len(lp.materials) == 0: lp.materials.append(M['Track'])
        templates[ch.name] = lp
track_count = 0
for inst in dg.object_instances:
    if not inst.is_instance or inst.object is None: continue
    src = inst.object.original
    if src.name not in templates: continue
    me = templates[src.name].copy()
    me.transform(inst.matrix_world.copy())
    parts.append(('Undercarriage', src.name + '_inst', me, False, mathutils.Vector((0, 0, 0))))
    track_count += 1
print('TRACK LINK INSTANCES', track_count)

total = sum(tris_of(p[2]) for p in parts)
print('TRIS BEFORE DECIMATE', total)

# ---------- 建立新場景並組裝 ----------
new = bpy.data.scenes.new('Export')
bpy.context.window.scene = new

def empty(name, loc, parent=None):
    e = bpy.data.objects.new(name, None)
    new.collection.objects.link(e)
    e.location = loc
    if parent:
        e.parent = parent
        e.matrix_parent_inverse = parent.matrix_world.inverted()
    bpy.context.view_layer.update()
    return e

root = empty('CAT323D', (0, 0, 0))
under = empty('Undercarriage', (0, 0, 0), root)
upper = empty('Upper', pivots['Upper'], root)
boom = empty('Boom', pivots['Boom'], upper)
stick = empty('Stick', pivots['Stick'], boom)
bucket = empty('Bucket', pivots['Bucket'], stick)
gobj = {'Undercarriage': under, 'Upper': upper, 'Boom': boom, 'Stick': stick, 'Bucket': bucket}

# 駕駛視點：駕駛室（Plane.007）外框中心、座椅高度
cab = objs['Plane.007']
cab_e = cab.evaluated_get(dg)
cmn = mathutils.Vector((1e9, 1e9, 1e9)); cmx = -cmn
for c in cab_e.bound_box:
    w = cab.matrix_world @ mathutils.Vector(c)
    cmn = mathutils.Vector(map(min, cmn, w)); cmx = mathutils.Vector(map(max, cmx, w))
eye = mathutils.Vector(((cmn.x + cmx.x) / 2, (cmn.y + cmx.y) / 2 + 0.1 * (cmx.y - cmn.y), cmn.z + 0.62 * (cmx.z - cmn.z)))
empty('CabEye', eye, upper)
print('CAB BOUNDS', [round(v, 2) for v in cmn], [round(v, 2) for v in cmx], 'EYE', [round(v, 2) for v in eye])

# 一般零件依群組合併；油壓缸保留獨立物件（原點不變）
merged = {}
for g, name, me, is_aim, origin in parts:
    if is_aim:
        me.transform(mathutils.Matrix.Translation(-origin))
        tgt = aims.get(name)
        oname = f'AIM_{name}__{tgt[0]}' if tgt else f'PART_{name}'
        ob = bpy.data.objects.new(oname, me)
        new.collection.objects.link(ob)
        ob.location = origin
        parent = gobj[g]
        ob.parent = parent
        ob.matrix_parent_inverse = parent.matrix_world.inverted()
    else:
        merged.setdefault(g, []).append(me)

for g, meshes in merged.items():
    bm = bmesh.new()
    mats = []
    for me in meshes:
        idx_map = []
        for m in me.materials:
            if m not in mats: mats.append(m)
            idx_map.append(mats.index(m))
        tmp = bmesh.new(); tmp.from_mesh(me)
        for f in tmp.faces: f.material_index = idx_map[f.material_index] if f.material_index < len(idx_map) else 0
        tmp_me = bpy.data.meshes.new('tmp'); tmp.to_mesh(tmp_me); tmp.free()
        bm.from_mesh(tmp_me)
    out = bpy.data.meshes.new(g + '_Mesh')
    bm.to_mesh(out); bm.free()
    for m in mats: out.materials.append(m)
    piv = gobj[g].matrix_world.translation
    out.transform(mathutils.Matrix.Translation(-piv))
    ob = bpy.data.objects.new(g + '_Mesh', out)
    new.collection.objects.link(ob)
    ob.parent = gobj[g]
    ob.matrix_parent_inverse = mathutils.Matrix.Identity(4)
    ob.location = (0, 0, 0)

bpy.context.view_layer.update()

# ---------- 減面 ----------
meshes = [o for o in new.objects if o.type == 'MESH']
total = sum(tris_of(o.data) for o in meshes)
ratio = min(1.0, TARGET_TRIS / max(1, total))
print('TRIS JOINED', total, 'ratio', round(ratio, 3))
if ratio < 1.0:
    for o in meshes:
        t = tris_of(o.data)
        if t < 300: continue
        mod = o.modifiers.new('dec', 'DECIMATE')
        mod.ratio = max(ratio, 300.0 / t) if t * ratio < 300 else ratio
        bpy.context.view_layer.objects.active = o
        with bpy.context.temp_override(object=o, active_object=o):
            bpy.ops.object.modifier_apply(modifier='dec')
for o in meshes:
    o.data.shade_flat() if hasattr(o.data, 'shade_flat') else None
total = sum(tris_of(o.data) for o in meshes)
print('TRIS FINAL', total, 'objects', len(meshes))

# ---------- 輸出 ----------
bpy.ops.object.select_all(action='DESELECT')
for o in new.objects: o.select_set(True)
bpy.ops.export_scene.fbx(filepath=OUT, use_selection=True, object_types={'EMPTY', 'MESH'},
                         apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y',
                         use_mesh_modifiers=False, mesh_smooth_type='FACE', add_leaf_bones=False,
                         bake_anim=False, path_mode='STRIP')
info = {
    'pivots': {k: list(v) for k, v in pivots.items()},
    'limits_rad': limits,
    'aims': {f'AIM_{k}__{v[0]}': v[0] for k, v in aims.items()},
    'tris': total,
}
json.dump(info, open(INFO, 'w'), indent=1)
print('EXPORTED', OUT)
