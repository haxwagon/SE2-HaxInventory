const fs=require("node:fs"),p=require("node:path"),assert=require("node:assert/strict")
const root=p.resolve(__dirname,"..")
const project="HaxInventory",expected=2
const read=file=>JSON.parse(fs.readFileSync(file,"utf8").replace(/^\uFEFF/,"")).$Value
const folder=p.join(root,"Mod",project), assets=p.join(folder,"Assets")
const vrg=read(p.join(folder,project+".vrgproj"))
assert.equal(vrg.Type,"Mod")
assert.equal(vrg.Name,project)
assert.deepEqual(vrg.ProjectDependencies.map(x=>x.Guid),["56dacb76-e25e-468a-9432-21964a9a0569"])
assert.equal(read(assets+".meta").InternalItems[0].DefinitionSetName,"World")
const ids=new Set([vrg.ProjectID.Guid])
const blocks=fs.readdirSync(assets,{withFileTypes:true}).filter(x=>x.isDirectory())
assert.equal(blocks.length,expected)
const labels=JSON.parse(fs.readFileSync(p.join(assets,project+".loc-texts"),"utf8"))
const group=read(p.join(assets,"InventoryManager","InventoryManager_Group.def"))
assert(labels[group.Name])
for(const {name} of blocks){
 const blockdir=p.join(assets,name)
 function load(part){
   const file=p.join(blockdir,name+"_"+part+(["Group","Kind"].includes(part)?".def":".partialdef"))
   const doc=read(file)
   const value=doc.Manipulator??doc
   assert.equal(value.Guid,read(file+".meta").AssetID)
   assert(!ids.has(value.Guid));ids.add(value.Guid)
   if(doc.Manipulator){
     assert.equal(doc.PartialDefinitionKind,"Copy")
     assert.notEqual(doc.BaseDefinition,value.Guid)
   }
   return value
 }
 const kind=load("Kind"),def=load("Block"),bind=load("Binding")
 const model=load("Model")
 assert.equal(labels[group.Name],"Hax Inventory Manager")
 assert(fs.readFileSync(p.join(root,"Plugin/Game/CargoScan.cs"),"utf8").includes(def.Guid))
 assert.equal(JSON.parse(fs.readFileSync(p.join(blockdir,name+"_Model.partialdef"))).$Value.BaseDefinition,"f104e970-bdcc-4a09-892d-8cc96e039998")
 // The manager has a single rigid collider. SE2 rejects inherited breakable
 // prefabs at world load, even if the SDK built the geometry successfully.
 const fractureSlot="bc5652a0-1296-4040-adc3-a2b9c35d5afc"
 const ref=file=>"{G}"+read(p.join(blockdir,file+".meta")).AssetID
 assert.equal(def.UIData.Icon,ref(name+"_Icon.png"))
 const geo="Geometry/"+name
 assert.equal(model.Model,ref(geo+".model"))
 assert.deepEqual(model.BuildProgressModels.map(x=>x.Value.Model),[model.Model])
 const asset=read(p.join(blockdir,geo+".model"))
 assert.deepEqual(asset.GeometryAssets.map(x=>x.AssetReference),
   ["","_LOD1","_LOD2","_LOD3"].map(tag=>ref(geo+tag+".fbx")))
 assert.equal(asset.CollisionShapesAsset.AssetReference,ref(geo+"_collision.gltf"))
 const body=JSON.parse(fs.readFileSync(p.join(blockdir,geo+"_collision.gltf")))
 assert.deepEqual(body.nodes.map(n=>n.translation),[[.125,.125,.125]])
 const [x,y]=name==="InventoryBoard"?[.75,.5]:[.25,.25]
 assert.deepEqual(body.accessors[0].min,[-x,-y,-.25])
 assert.deepEqual(body.accessors[0].max,[x,y,.25])
 const dummies=model.Dummies.Changed.map(c=>c.Value)
 assert(dummies.every(d=>d.SupportingFracture===null))
 const ports=dummies.filter(d=>d.Type==="29d45e5b-2ddf-4ba5-9031-885260550947")
 assert.deepEqual(ports.map(d=>d.Transform.Transform.Position),
   [{X:.125,Y:.125,Z:.375},{X:.125-x,Y:.125,Z:.125},{X:.125+x,Y:.125,Z:.125},
    {X:.125,Y:.125+y,Z:.125},{X:.125,Y:.125-y,Z:.125}])
 for(const port of ports)assert.deepEqual(port.Scale,{X:.5,Y:.5,Z:.05})
 assert.equal(dummies.filter(d=>d.Type==="b15d441f-88d0-4722-a377-7adfd75579e7").length,1)
 assert.equal(def.BlockKind,kind.Guid)
 assert.equal(def.UIData.Name,kind.Name)
 assert(labels[def.UIData.Name] && labels[kind.Description])
 assert.equal(kind.BlockGroups[0].Value,group.Guid)
 assert.equal(group.Subcategories[0].Value,"09a848b8-022f-4069-b5c5-27be95ab9a82")
 for(const side of ["Server","Client"]){
   const prefab=load(side),comp=load(side+"Composition")
   const changes=comp.Components.Changed
   assert.equal(prefab._entity.Definition,comp.Guid)
   assert(changes.some(change=>change.Value.Definition===def.Guid && comp.Components.Keys[change.Index]))
   assert(changes.some(change=>change.Value.Definition===model.Guid && comp.Components.Keys[change.Index]))
   for(const table of [comp.Components,prefab._entity.ObjectBuilders]){
     assert(!table.Keys.includes(fractureSlot))
     assert.deepEqual(table.Removed,[fractureSlot])
     assert(table.Keys.includes("60e7c36a-2b7a-4a26-bf52-3bf6a5278d7e")) // conveyor
   }
   assert.deepEqual(comp.TagSlots.RemovedKeys.slice().sort(),["BreakableBlockComponent","IBlockPhysicsColliderProvider","IIntegrityModifier","IMountPointModifier","PhysicsColliderProvider"])
   const component=key=>changes.find(c=>comp.Components.Keys[c.Index]===key)?.Value.Definition
   assert.equal(component("d358358e-30b3-484a-b8b8-2e5568c7298b"),model.Guid)
   assert.equal(component("91e12dcf-837b-4bec-8269-cf48c52a1e1f"),def.Guid)
   if(side==="Server"){
     assert.equal(bind.ServerComposite,comp.Guid)
     assert(fs.readFileSync(p.join(root,"Plugin/Game/ProfileSave.cs"),"utf8").includes(comp.Guid))
     assert.equal(component("890eced6-417c-4097-a79b-a3a2f085713e"),"ea51881b-d3df-428b-9321-19ca4b06887a")
   }
   else assert.equal(bind.ClientPrefab,prefab.Guid)
 }
 console.log("PASS",name,"menu, block, binding, models")
}
// Enforce the boundary between a controller and the ordinary cargo it scans.
const game=name=>fs.readFileSync(p.join(root,"Plugin/Game",name+".cs"),"utf8")
const panel=game("BlockSection"), controls=game("InventoryControls"), manager=game("Manager")
const cargo=game("CargoScan"), plugin=[panel,controls,manager,cargo,game("ProductionAdapter"),game("Hooks")].join("\n")
assert(!/GetAsyncKeyState|PluginKeys|DrawHUDMarkers|GPSMarkerRenderSessionComponent|CargoScan\.Aim|Left Alt|Keyboard::/.test(plugin))
assert(panel.includes("BlockControlsScreen") && panel.includes("CargoScan.IsManager"))
assert(manager.includes("TryGetEntity(panel.Id,null)") && manager.includes("CargoScan.IsManager(block.Definition.Guid)"))
assert(cargo.includes("!IsManager(block.Definition.Guid)") && cargo.includes("ResourceElectricity") && cargo.includes("GridIsTurnedOn"))
for(const action of ["Enable","Production","Craft","Panel","AutoCraft","Tags","Target","Import","Push","Edit","Assign"])
 assert(controls.includes("Send(Order."+action),action+" missing inline control")
assert(!/Scan cargo|Start sorting|Stop sorting/.test(controls))
assert(!/Choose storage|Apply to container|Input\("Exact item name"|Input\("Item name"|Manager on  ·/.test(controls))
assert.equal(controls.match(/"Apply rules"/g).length,1)
assert(controls.includes("ItemPicker(production") && controls.includes("ItemPicker(reserves"))
assert(controls.includes("state.LastScan") && controls.includes('state.Enabled?"On":"Off"'))
assert(!/AutoPull:true|!bridge.Profile.AutoPull/.test(game("Logistics")))
assert(game("ProfileSave").includes('"OnAddedToScene"'))
assert(manager.includes("manager.next=now+2000") && manager.includes("scan.SameScope(selected)"))
assert(!game("Indicator").includes("MeshBuilder") && game("PanelRenderer").includes("ThirdPersonCharacter"))
console.log("PASS both manager variants, inspector, server identity and power checks, no shortcut or HUD control path")

