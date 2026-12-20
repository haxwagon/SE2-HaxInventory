"""Write SE2 geometry, material references and collision from the assembled manager."""
from pathlib import Path
import bpy, json, uuid, struct

root=Path(__file__).resolve().parents[1]
project=next((root/'Mod').glob('*/*.vrgproj'))
assets=project.parent/'Assets'
namespace=uuid.UUID(json.loads(project.read_text())['$Value']['ProjectID']['Guid'])
materials={
 'PaintedMetalColorable':'be89c5c3-25ce-42e9-93f9-72ba32c3d8a7',
 'PaintedMetalDarker':'cb933a73-bce4-4224-a7d8-c5083935dac8',
 'PaintedMetalGrey':'9db1117a-b2a1-4fa1-a536-19a35139c3fc',
 'PaintedMetalYellow':'d74fe97a-dbf1-4b0f-8e1b-90f6fa3b1b27',
 'Rubber':'ea603341-6e46-42f7-afae-ce60b8848ec5',
 'PlasticWhite':'37d1248f-e8e7-4932-8bcd-68fe5492fff3',
 'BrushedMetal':'0c3be477-8bff-4e2c-8a0e-d7d842905ae9',
 'EmissiveGreen':'78f2cbaa-112e-4068-99e7-c146d4da58f2'}
def identity(key):return str(uuid.uuid5(namespace,key))
def write(path,doc):path.write_text(json.dumps(doc,indent=2)+'\n',encoding='utf8')
def metadata(path):
    uid=identity(path.relative_to(assets).as_posix())
    write(Path(str(path)+'.meta'),{'$Bundles':{'System.Runtime':'1.0.0.0','VRage':'4.1.1.97'},'$Type':'VRage:Keen.VRage.ContentPipeline.Metafiles.MetaData','$Value':{'AssetID':uid,'InternalItems':[]}})
    return '{G}'+uid
def collision(path,boxes):
    blob=bytearray()
    bodies={'physicsMaterials':[{'staticFriction':.5,'dynamicFriction':.5,'restitution':0}]}
    shapes={'colliders':[]}
    extensions={'MSFT_collision_primitives':shapes,'MSFT_rigid_bodies':bodies}
    doc={'asset':{'version':'2.0'},'extensionsUsed':list(extensions),'extensions':extensions,
         'scene':0,'scenes':[{'nodes':list(range(len(boxes)))}],'nodes':[],'meshes':[],'accessors':[],'bufferViews':[]}
    for i,(position,size) in enumerate(boxes):
        x,y,z=[n/2 for n in size]
        corners=[(a,b,c) for c in (-z,z) for a,b in [(-x,-y),(x,-y),(x,y),(-x,y)]]
        indices=[0,2,1,0,3,2,4,5,6,4,6,7]
        for j in range(4):
            k=(j+1)%4
            indices.extend((j,k,k+4,j,k+4,j+4))
        for pt in corners:blob.extend(struct.pack('<3f',*pt))
        blob.extend(struct.pack('<36H',*indices))
        doc['bufferViews'].extend([{'buffer':0,'byteOffset':len(blob)-168,'byteLength':96,'target':34962},
                                   {'buffer':0,'byteOffset':len(blob)-72,'byteLength':72,'target':34963}])
        doc['accessors'].extend([{'bufferView':i*2,'componentType':5126,'count':8,'type':'VEC3','min':[-x,-y,-z],'max':[x,y,z]},
                                 {'bufferView':i*2+1,'componentType':5123,'count':36,'type':'SCALAR'}])
        doc['meshes'].append({'name':'Section'+str(i),'primitives':[{'attributes':{'POSITION':i*2},'indices':i*2+1}]})
        shapes['colliders'].append({'collisionSystems':['System_0'],'collideWithSystems':['System_0'],'convex':{'mesh':i}})
        doc['nodes'].append({'mesh':i,'name':'Collision_'+str(i),'translation':position,
            'extensions':{'MSFT_rigid_bodies':{'rigidBody':{'inverseMass':1},'collider':i,'physicsMaterial':0}}})
    binary=path.with_suffix('.bin')
    binary.write_bytes(blob)
    doc['buffers']=[{'byteLength':len(blob),'uri':binary.name}]
    write(path,doc)
    metadata(binary)
    return metadata(path)
def geometry(folder,key,vertices,faces,slots):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh=bpy.data.meshes.new('Fracture_01')
    mesh.from_pydata(vertices,[],faces)
    mesh.update()
    obj=bpy.data.objects.new('Fracture_01',mesh)
    bpy.context.collection.objects.link(obj)
    used=sorted(set(slots))
    for name in used:mesh.materials.append(bpy.data.materials.new(name))
    uv=mesh.uv_layers.new(name='UVMap')
    for face,name in zip(mesh.polygons,slots):
        face.material_index=used.index(name)
        axis=max(range(3),key=lambda i:abs(face.normal[i]))
        for j in face.loop_indices:
            pos=mesh.vertices[mesh.loops[j].vertex_index].co
            uv.data[j].uv=(pos[(axis+1)%3],pos[(axis+2)%3])
    fbx=folder/(key+'.fbx')
    bpy.ops.export_scene.fbx(filepath=str(fbx),object_types={'MESH'},use_mesh_modifiers=False,bake_anim=False,
        axis_forward='-Z',axis_up='Y',apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',use_tspace=True)
    print(key,len(faces),'triangles',len(used),'materials')
    zero=dict(X=0,Y=0,Z=0)
    return {'AssetReference':metadata(fbx),'UsedMaterials':used,
            'Transformations':{'Translation':zero,'Rotation':zero,'Scale':1}}

def build(folder,key,variants,boxes):
    levels=[geometry(folder,key+(f'_LOD{i}' if i else ''),*data) for i,data in enumerate(variants)]
    used=sorted({m for level in levels for m in level['UsedMaterials']})
    collider=collision(folder/(key+'_collision.gltf'),boxes)
    model=folder/(key+'.model')
    write(model,{'$Bundles':{'System.Runtime':'1.0.0.0','VRage':'4.1.1.97'},'$Type':'VRage:Keen.VRage.ContentPipeline.Models.ModelAssetData','$Value':{
      'MaterialAssignments':[{'MaterialName':s,'MaterialReference':materials[s]} for s in used],
      'MaterialStateOverrides':[],'GeometryAssets':levels,
      'SuggestedModelSize':None,'CollisionShapesAsset':{'AssetReference':collider,'GroupsByFracture':[]}}})
    print(key,metadata(model),len(boxes),'colliders')
