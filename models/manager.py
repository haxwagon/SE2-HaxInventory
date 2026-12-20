"""Generate the 50 cm controller in Blender. All profiles are specified in mm."""
import bpy, sys, math
from pathlib import Path
from mathutils import Vector
sys.path.insert(0,str(Path(__file__).parent))
import sdk

bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
board="--board" in sys.argv
key="InventoryBoard" if board else "InventoryManager"
dest=sdk.assets/key
dest.mkdir(exist_ok=True)
source=sdk.root/'models'
rig=source/'blocks'/key
rig.mkdir(exist_ok=True,parents=True)
def finish(name,rgb,metal=.45,rough=.34,light=0):
    m=bpy.data.materials.new(name)
    m.diffuse_color=(*rgb,1)
    m.use_nodes=True
    nodes=m.node_tree.nodes
    shader=nodes.get("Principled BSDF")
    for label,value in [('Base Color',(*rgb,1)),('Metallic',metal),('Roughness',rough),
                        ('Emission Color',(*rgb,1)),('Emission Strength',light)]:
        shader.inputs[label].default_value=value
    if metal and not light:
        noise=nodes.new('ShaderNodeTexNoise')
        noise.inputs['Scale'].default_value=220
        noise.inputs['Detail'].default_value=3
        tex=nodes.new('ShaderNodeTexCoord')
        bump=nodes.new('ShaderNodeBump')
        bump.inputs['Strength'].default_value=.19
        bump.inputs['Distance'].default_value=.00032
        for a,b in [(tex.outputs['Object'],noise.inputs['Vector']),(noise.outputs['Fac'],bump.inputs['Height']),
                    (bump.outputs['Normal'],shader.inputs['Normal'])]:
            m.node_tree.links.new(a,b)
    return m

white=finish('PaintedMetalColorable',(.67,.70,.74))
grey=finish('PaintedMetalGrey',(.225,.251,.292))
dark=finish('PaintedMetalDarker',(.051,.064,.084))
rubber=finish('Rubber',(.009,.015,.022),0,.57)
gold=finish('PaintedMetalYellow',(.99,.54,.019),.32)
trim=finish('BrushedMetal',(.43,.47,.52),.84)
ink=finish('PlasticWhite',(.85,.9,.95),.05)
green=finish('EmissiveGreen',(.10,1,.45),0,.28,1.4)

# Each panel uses a right-handed local frame, depth positive towards the viewer.
def point(u,v,d):
    if board:d+=dict(left=500,right=500,top=250,base=250).get(side,0)
    return Vector({'front':(u,-d,v),'back':(-u,d,v),'top':(u,v,d),'base':(u,-v,-d),
                   'left':(-d,-u,v),'right':(d,u,v)}[side])*.001

def part(name,verts,faces,mat):
    geo=bpy.data.meshes.new(name)
    geo.from_pydata(verts,[],faces)
    geo.materials.append(mat)
    geo.update()
    scene.collection.objects.link(bpy.data.objects.new(name,geo))

def outline(w,h,c):
    a,b=w/2,h/2
    assert 0<c<min(a,b)
    return [(-a+c,-b),(a-c,-b),(a,-b+c),(a,b-c),(a-c,b),(-a+c,b),(-a,b-c),(-a,-b+c)]

def profile(name,mat,x,y,levels,ring=False):
    verts=[point(x+u,y+v,d) for d,profile in levels for u,v in profile]
    n=len(levels[0][1])
    faces=[]
    for i in range(len(levels) if ring else len(levels)-1):
        a=i*n
        b=(a+n)%len(verts)
        for j in range(n):
            k=(j+1)%n
            faces.append((a+j,a+k,b+k,b+j))
    if not ring:
        faces.extend([tuple(reversed(range(n))),tuple(range(len(verts)-n,len(verts)))])
    part(name,verts,faces,mat)

def plate(mat,x,y,w,h,c,lo,hi,b=0,name="Cover"):
    levels=[(lo,outline(w,h,c))]
    if b:
        assert hi-b>lo
        levels.append((hi-b,outline(w,h,c)))
    levels.append((hi,outline(w-2*b,h-2*b,max(.15,c-b*.59))))
    profile(name,mat,x,y,levels)

def rim(mat,x,y,levels,name="Surround"):
    profile(name,mat,x,y,[(d,outline(w,h,c)) for d,w,h,c in levels],True)

def screw(x,y,d,r=6):
    def circle(r,n=10):
        return [(r*math.cos(2*math.pi*i/n),r*math.sin(2*math.pi*i/n)) for i in range(n)]
    profile("Counterbore",rubber,x,y,[(d-.5,circle(r)),(d+.4,circle(r))])
    profile("Cap",trim,x,y,[(d+.27,circle(r*.8)),(d+1.15,circle(r*.68))])
    profile("Hex socket",rubber,x,y,[(d+1,circle(r*.37,6)),(d+1.38,circle(r*.37,6))])

def print_shape(mat,x,y,d,pts,name="Marking"):
    # The game culls back faces. Wind mirrored and sloped marks outwards.
    if sum(p[0]*q[1]-q[0]*p[1] for p,q in zip(pts,pts[1:]+pts[:1]))<0:
        pts=pts[::-1]
    part(name,[point(x+u,y+v,d) for u,v in pts],[tuple(range(len(pts)))],mat)

def stripe(mat,x,y,w,h,d,slant=0):
    a,b=w/2,h/2
    print_shape(mat,x,y,d,[(-a-slant,-b),(a-slant,-b),(a+slant,b),(-a+slant,b)])

def label(text,mat,x,y,d,width,height):
    curve=bpy.data.curves.new(text,'FONT')
    curve.body=text
    curve.align_x='CENTER'
    curve.align_y='CENTER'
    curve.resolution_u=3
    curve.space_character=1.13
    curve.offset=.009
    ob=bpy.data.objects.new(text,curve)
    scene.collection.objects.link(ob)
    bpy.context.view_layer.update()
    source=ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh=source.to_mesh()
    xs=[p.co.x for p in mesh.vertices]
    ys=[p.co.y for p in mesh.vertices]
    def center(val,axis):
        return (val-min(axis))/(max(axis)-min(axis))-.5
    verts=[point(x+width*center(v.co.x,xs),y+height*center(v.co.y,ys),d) for v in mesh.vertices]
    triangles=[list(t.vertices) if t.normal.z>0 else list(reversed(t.vertices)) for t in mesh.loop_triangles if t.area>1e-10]
    source.to_mesh_clear()
    part(text,verts,triangles,mat)
    bpy.data.objects.remove(ob,do_unlink=True)

side='front'
if board:
    plate(dark,0,0,1444,944,63,-224,217,9,'Chassis')
    rim(white,0,0,[(177,1426,926,60),(222,1438,938,62),(247,1494,994,70),
                    (247,1310,797,46),(231,1280,767,39),(177,1280,767,39)],'Armoured bezel')
    plate(rubber,0,0,1315,808,43,204,232,8,'Display well')
    rim(trim,0,0,[(224,1290,780,37),(236,1270,760,30),(236,1256,746,24),
                   (226,1242,732,21)],'Screen lip')
    plate(dark,0,444,825,88,21,240,249,3,'ID rail')
    label('INVENTORY   /   OPERATIONS',ink,0,444,249.7,666,43)
    for s in [-1,1]:
        for k in range(3):
            stripe(gold,s*(465+k*37),444,22,46,247.6,10)
        for t in [-1,1]:
            screw(610*s,440*t,247,12)
            for i in range(4):
                plate(dark,695*s,(210+i*45)*t,48,15,5,244,249,1,'Vent')
        plate(grey,475*s,-442,231,56,12,241,249,4,'Retainer')
        stripe(rubber,475*s,-442,152,16,249.6)
    plate(dark,0,-443,578,67,15,240,248,2,'Unit plate')
    for i in range(16):
        stripe(green if i<2 else grey,-246+i*33,-443,23,24,249)
    side='back'
    for s in [-1,1]:
        plate(white,s*472,0,418,902,43,214,250,12,'Access door')
        for t in [-1,1]:
            screw(s*474,t*373,248.5,9)
        for k in range(8):
            plate(rubber,s*472,-147+k*42,300,23,7,247,249,1,'Cooling slot')
else:
    side='front'
    plate(dark,0,0,444,444,47,-221,221,9,'Chassis')
    # Split white casting and deeply stepped terminal face.
    rim(white,0,0,[(179,423,423,41),(221,437,437,45),(235,461,461,48),(249,466,466,49),
                   (249,401,401,42),(241,385,385,37),(202,385,385,37),(202,425,425,45),
                   (179,411,411,43)],"Armoured bezel")
    plate(rubber,0,0,394,394,39,212,236,5,'Terminal seal')
    plate(grey,0,0,375,375,35,226,240,5,'Recessed console')
    plate(dark,0,105,359,143,29,234,242,3,'ID rail')
    label('INVENTORY',ink,0,148,242.7,200,25)
    stripe(gold,0,125,301,3,242.65)
    for s in (-1,1):
        for sy in (-1,1):
            screw(166*s,214*sy,248.6,7)
            stripe(dark,214*s,sy*1.7,34,3,249.35)
        for i in range(3):
            stripe(gold, s*(119+13*i),148,8,22,242.65,5)
        plate(rubber,214*s,0,22,93,8,246,249.25,1,'Latch recess')
        plate(trim,214*s,0,14,60,4,248,249.7,0,'Locking tab')
        stripe(rubber,214*s,0,12,4,249.9)
    plate(rubber,0,15,358,211,22,233,243,3,'Display well')
    rim(trim,0,15,[(240,357,211,22),(244,351,205,20),(244,341,195,17),
                   (241,336,190,15),(237,336,190,15),(237,357,211,22)],'Screen lip')
    # An isometric parcel with a tape band, alongside an itemized manifest.
    for xsign,mat in [(-1,ink),(1,grey)]:
        pts=[(3,-5),(63,26),(63,-41),(3,-73)]
        print_shape(mat,-82,28,243.7,[(xsign*x,y) for x,y in pts])
    print_shape(white,-82,28,243.7,[(0,2),( -63,34),(0,65),(63,34)])
    print_shape(gold,-82,28,244,[(-43,20),(21,52),(42,42),(-22,9)])
    print_shape(gold,-82,28,244,[(-43,-14),(-22,-25),(-22,4),(-43,15)])
    stripe(dark,-96,-23,14,4,244)
    stripe(grey,4,16,2,131,243.5)
    for i,w in enumerate([80,56,93,72]):
        z=71-i*37
        stripe(green,30,z,11,11,244)
        stripe(ink,49+w/2,z+2,w,6,244)
        stripe(grey,49+w*.29,z-8,w*.58,3,244)
    plate(dark,0,-134,348,74,19,235,242,3,'Keypad')
    for i in range(4):
        u=-126+43*i
        plate(rubber,u,-134,39,44,7,240,245,2,'Switch boot')
        plate(grey,u,-134,33,36,5,242,248,2,'Function key')
        stripe(ink,u,-134,14,3,248.6)
        if i%2: stripe(ink,u,-134,3,14,248.7)
    for i in range(24):
        stripe(ink,53+4*i,-128,1+(i*i%5)*.45,18,243)
    label('IM  050',ink,99,-151,243,85,10)
    for s in (-1,1):
        for i in range(6):
            plate(rubber,s*(23+i*20),-215,10,16,3,247,249.72,0,'Speaker')
# In both variants the front is the only non-conveyor face.
for side in ['back','base','top','left','right']:
    plate(dark,0,0,475,475,64,199,231,6,'Conveyor socket')
    rim(white,0,0,[(222,472,472,62),(238,472,472,62),(248,452,452,55),
                  (248,436,436,53),(243,426,426,49),(222,426,426,49)],'Flange')
    rim(gold,0,0,[(225,422,422,49),(245,422,422,49),(249.5,412,412,46),
                  (249.5,374,374,39),(242,362,362,35),(225,362,362,35)],'Port lip')
    for s in [-1,1]:
        plate(grey,0,s*89,348,170,32,229,237,4,'Conveyor shutter')
        plate(dark,0,s*34,287,58,16,233,241,3,'Clamping bar')
        plate(gold,0,s*31,257,39,13,238,247,4,'Conveyor jaw')
        plate(rubber,0,s*119,185,49,14,235,240,2,'Handle recess')
        plate(trim,0,s*119,159,35,11,237,244,3,'Handle')
        for t in [-1,1]:
            screw(127*t,105*s,237,7)
            plate(dark,193*t,111*s,17,13,3,248,250,0,'Port index')
bpy.context.view_layer.update()
# Preserve the port color and parcel silhouette down to the third level.
levels=[([],[],[]) for _ in range(4)]
housing={'Chassis','Armoured bezel','Access door','Flange','Conveyor socket'}
mid=housing|{'Port lip','Conveyor shutter','Conveyor jaw','Display well','Recessed console',
             'Service recess','Marking','ID rail','Keypad','Panel gasket'}
near=mid|{'Unit plate','Thermal break','Screen lip'}
def material_at(index,mat):
    if index==0:return mat
    if mat in (ink.name,green.name,trim.name):return white.name
    return dark.name if mat==rubber.name else mat

for obj in scene.objects:
    mesh=obj.data
    name=obj.name.split('.')[0]
    coords=[]
    for v in mesh.vertices:
        x,y,z=v.co
        assert abs(x)<(.750001 if board else .250001) and abs(y)<.250001 and abs(z)<(.500001 if board else .250001),(obj.name,v.co)
        # FBX converts (X,Y,Z) to (X,Z,-Y). The terminal faces local -Z.
        coords.append((.125-x,-.125-y,.125+z))
    for i,(verts,faces,slots) in enumerate(levels[:2]):
        if i and name not in near-{'Conveyor shutter','Conveyor jaw','Screen lip'}:continue
        if i and name=='Marking' and max(obj.dimensions)<.04:continue
        start=len(verts)
        verts.extend(coords)
        for tri in mesh.loop_triangles:
            assert tri.area>1e-14,(obj.name,tri.area)
            faces.append(tuple(start+j for j in tri.vertices))
            slots.append(material_at(i,obj.active_material.name))

# At distance use one closed octagonal prism. In the penultimate model
# make the major panels part of the silhouette, with no overlapping decals.
def far_level(level,panels):
    verts,faces,slots=level
    def polygon(points,mat):
        start=len(verts)
        for x,y,z in points:
            verts.append((.125-x*.001,-.125-y*.001,.125+z*.001))
        for i in range(1,len(points)-1):
            faces.append((start,start+i,start+i+1))
            slots.append(mat.name)
    def face(edge,normal,colors):
        last=edge
        for scale,mat in colors:
            inner=[normal+(v-normal)*scale for v in edge]
            for i in range(len(edge)):
                polygon([last[i-1],last[i],inner[i],inner[i-1]],mat)
            last=inner
        polygon(last,dark if colors else white)
    section=outline(1500,1000,48) if board else outline(500,500,48)
    front=[Vector((x,-250,z)) for x,z in section]
    back=[Vector((x,250,z)) for x,z in section]
    face(front,Vector((0,-250,0)),[(.80,white)] if panels else [])
    port=[(.86,white),(.73,gold)] if panels else []
    face(back[::-1],Vector((0,250,0)),port)
    for i in range(8):
        j=(i+1)%8
        edge=[front[i],back[i],back[j],front[j]]
        bands=port if i%2==0 else []
        face(edge,sum(edge,Vector())/4,bands)
far_level(levels[2],True)
far_level(levels[3],False)
for level,budget in zip(levels,[10000,1999,399,32]):
    assert len(level[1])<=budget,(len(level[1]),budget)

scene.render.engine='CYCLES'
scene.cycles.samples=16
scene.cycles.use_denoising=True
scene.render.resolution_x=scene.render.resolution_y=1000
scene.render.resolution_percentage=100
scene.render.image_settings.file_format='PNG'
scene.world=bpy.data.worlds.new('Softbox')
scene.world.color=(.24,.28,.36)
scene.view_settings.look='AgX - Medium High Contrast'
scene.render.use_stamp=False
for direction,power,color in [((-.7,-1,1.4),4,(1,.92,.82)),((1,.4,.6),3,(.78,.9,1)),((0,1,-.6),2,(.95,.98,1))]:
    bpy.ops.object.light_add(type='SUN')
    l=bpy.context.object
    l.rotation_euler=(-Vector(direction)).to_track_quat('-Z','Y').to_euler()
    l.data.energy=power
    l.data.color=color
    l.data.angle=.24
bpy.ops.object.camera_add()
scene.camera=cam=bpy.context.object
cam.data.type='ORTHO'
cam.data.ortho_scale=1.89 if board else .819
def view(axis):
    cam.location=Vector(axis)
    cam.rotation_euler=(-cam.location).to_track_quat('-Z','Y').to_euler()
def render(path,size,samples):
    scene.render.resolution_x=scene.render.resolution_y=size
    scene.cycles.samples=samples
    scene.render.filepath=str(path)
    bpy.ops.render.render(write_still=True)
view((.74,-1.45,.74))
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(rig/(key+'.blend')),compress=True)
if '--export-only' not in sys.argv:
    render(source/(key+'.png'),1000,18)
    view((1.04,1.4,-.83))
    render(source/(key+'-ports.png'),880,12)
view((.62,-1.45,.69))
scene.render.film_transparent=True
scene.render.image_settings.color_mode='RGBA'
icon=dest/(key+'_Icon.png')
render(icon,200,10)
print('Icon',sdk.metadata(icon))
folder=dest/'Geometry'
folder.mkdir(exist_ok=True)
sdk.metadata(folder)
sdk.build(folder,key,levels,[([.125]*3,[1.5,1,.5] if board else [.5]*3)])
