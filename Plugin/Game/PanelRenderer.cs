using HaxInventory.Core;
using Keen.VRage.Core;
using Keen.VRage.Core.Render;
using Keen.VRage.Core.Render.Data;
using Keen.VRage.Core.Render.Materials;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.Data.VertexFormat;
using Keen.VRage.Render.EngineComponents;
using Keen.VRage.Render.Materials.Templates;

namespace HaxInventory.Game;

// Keep the display attached to the grid. Its vertices never contain camera or world coordinates.
internal sealed class PanelRenderer(RootEntity root,bool board) : IDisposable
{
    internal RootEntity Root { get; }=root;
    internal bool Used;
    // Use the stock self-lit material directly for text and the endpoints of the scale.
    static readonly Guid White=new("8ffced10-c911-4a5a-921f-075ee31ca2cc"),
        Green=new("78f2cbaa-112e-4068-99e7-c146d4da58f2"),
        Red=new("a68b9acc-bcaa-4023-9a26-10df67be55ca"),
        Dim=new("d2648963-ef2b-442d-af7b-ee3d79dad677"),
        Colorable=new("5ca7a862-77ab-45eb-982c-16c384abe801");
    const RenderFlags Flags=RenderFlags.Visible|RenderFlags.IsBlockGrid|RenderFlags.ThirdPersonCharacter;
    readonly List<PanelRect> frame=new();
    readonly Layer[] layers=Enum.GetValues<Ink>().Select(color=>new Layer(color)).ToArray();
    RelativeTransform lastPose;
    long next;
    public void Dispose(){foreach(var layer in layers)layer.Dispose();}

    internal void Update(RelativeTransform pose,long now,LightState? state)
    {
        if(!lastPose.Equals(in pose)){
            lastPose=pose;
            foreach(var layer in layers)if(layer.Part.IsValid)layer.Part.UpdateTransform(pose);
        }
        if(now<next)return;
        next=now+150;
        PanelLayout.Paint(frame,board,now,state);
        foreach(var layer in layers)layer.Pending.Clear();
        foreach(var rect in frame)layers[(int)rect.Color].Pending.Add(rect);
        foreach(var layer in layers)layer.Sync(Root,pose,board?-.111f:-.1205f);
    }

    // Keep unchanged text and lights resident, even during the transfer animation.
    sealed class Layer(Ink ink) : IDisposable
    {
        internal ModelEntity Part;
        RuntimeModel model;
        internal List<PanelRect> Pending=new();
        List<PanelRect> current=new();

        public void Dispose(){
            if(Part.IsValid)Part.Dispose();
            Part=default;
            if(model.IsValid)model.Dispose(immediate:false);
            model=default;
            current.Clear();
        }
        internal void Sync(RootEntity parent,RelativeTransform pose,float z){
            if(current.SequenceEqual(Pending))return;
            if(Pending.Count==0){Dispose();return;}
            var contracts=RenderEngineComponent.Instance.RenderContracts;
            var replacement=Create(contracts,Pending,z,ink);
            try{
                if(Part.IsValid)Part.UpdateModel(replacement);
                else{
                    Part=contracts.CreateModelEntity("HaxInventory display",replacement,pose,parent,Flags);
                    if(ink is Ink.Amber or Ink.Blue){
                        var tint=ink==Ink.Amber?new ColorHSV(.105f,.94f,1,1):new ColorHSV(.56f,.74f,1,1);
                        Part.SetEntityCustomData(new ColoringCustomData{PrimaryColoringHSV=tint});
                    }
                }
            }catch{
                if(Part.IsValid)Part.Dispose();
                Part=default;
                replacement.Dispose(immediate:false);
                throw;
            }
            if(model.IsValid)model.Dispose(immediate:false);
            model=replacement;
            (current,Pending)=(Pending,current);
        }
    }

    static RuntimeModel Create(RenderContracts contracts,List<PanelRect> rects,float z,Ink ink)
    {
        var id=ink switch{Ink.White=>White,Ink.Red=>Red,Ink.Green=>Green,Ink.Dim=>Dim,_=>Colorable};
        if(!DefinitionManager.Instance.TryGetDefinition<MaterialDefinition>(id,out var material))
            throw new InvalidOperationException("Missing display material for "+ink);
        int vertices=rects.Count*4,indices=rects.Count*6;
        var mesh=new RuntimeMeshData<VertexFormatPositionUV0Packed,VertexFormatNormalTangentPacked,VertexFormatNull>(
            "HaxInventory pixels",vertices,indices,vertices);
        try{
            mesh.VertexStream0.SetCount(vertices);
            mesh.VertexStream1.SetCount(vertices);
            mesh.Indices.SetCount(indices);
            mesh.SubParts.SetCount(1);
            mesh.AABB=new BoundingBox(new Vector3(-.625f,-.375f,z-.001f),new Vector3(.875f,.625f,z+.001f));
            var normal=new VertexFormatNormalTangentPacked(new Vector3(0,0,-1),new Vector4(-1,0,0,1));
            for(int i=0;i<rects.Count;i++){
                var r=rects[i];
                int a=i*4,k=i*6;
                mesh.VertexStream0[a]=new(new Vector3(r.Right,r.Top,z),new Vector2(0,0));
                mesh.VertexStream0[a+1]=new(new Vector3(r.Left,r.Top,z),new Vector2(1,0));
                mesh.VertexStream0[a+2]=new(new Vector3(r.Left,r.Bottom,z),new Vector2(1,1));
                mesh.VertexStream0[a+3]=new(new Vector3(r.Right,r.Bottom,z),new Vector2(0,1));
                for(int j=0;j<4;j++)mesh.VertexStream1[a+j]=normal;
                mesh.Indices[k]=a;mesh.Indices[k+1]=a+1;mesh.Indices[k+2]=a+2;
                mesh.Indices[k+3]=a;mesh.Indices[k+4]=a+2;mesh.Indices[k+5]=a+3;
            }
            mesh.SubParts[0]=new IRuntimeMeshData.SubPart{Name=StringId.Get("Display"),IndexStart=0,
                IndicesCount=indices,Material=material,CullingCone=BackfaceCullingCone.CullNone};
            return contracts.CreateRuntimeModel(mesh,RenderRuntimeDataType.Unknown);
        }catch{mesh.Dispose();throw;}
    }
}
