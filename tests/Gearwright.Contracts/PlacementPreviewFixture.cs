using System;
using System.Collections.Generic;
using Gearwright.Foundry;
using Gearwright.Hydraulics;
using Gearwright.Jonas;
using Gearwright.Rendering;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

/// <summary>Drive the client's normal selection, rendering and cache lifecycle without a GPU.</summary>
internal static class PlacementPreviewFixture
{
    internal static void Run(Action<bool,string> check)
    {
        var anchor = new BlockPos(10,10,10);
        var hit = new BlockSelection { Position=anchor, Face=BlockFacing.UP, HitPosition=new(.5,1,.5) };
        var entity = new EntityPlayer();
        entity.Pos.SetPos(10.5,10,7);
        var slot = new DummySlot();
        var inventory = Stub.Create<IPlayerInventoryManager>((m,_)=>m.Name=="get_ActiveHotbarSlot" ? slot : null);
        var player = Stub.Create<IClientPlayer>((m,_)=>m.Name switch {
            "get_Entity"=>entity, "get_InventoryManager"=>inventory, "get_CurrentBlockSelection"=>hit, _=>null });
        var table = new BlockJonasComparator { Code=new("gearwright:jonas-comparator-north"), BlockId=123,
            BlockBehaviors=[], Variant=new(new Dictionary<string,string> { ["facing"]="north" }),
            Attributes=JsonObject.FromJson("""{"tablePlacementShape":"gearwright:block/jonas/comparator-empty"}""") };
        var copper = new BlockFluidPipe { Code=new("gearwright:fluid-pipe-copper"), BlockId=124, BlockBehaviors=[] };
        var bronze = new BlockIrrigatorPipe { Code=new("gearwright:irrigator-pipe-bronze"), BlockId=125, BlockBehaviors=[] };
        var air = new Block { Replaceable=10000 };
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        BlockEntityFluidPipe? pipe = null;
        var channel=new BlockCastingChannel { Code=new("gearwright:casting-channel-gutter-north"), BlockId=126,
            BlockBehaviors=[],Variant=new(new Dictionary<string,string> { ["facing"]="north",["style"]="gutter" }) };
        CastingChannel? gutter=null;
        var mold=new Vintagestory.GameContent.BlockEntityIngotMold { Pos=anchor.SouthCopy() };
        Set(mold,"Block",new Vintagestory.GameContent.BlockIngotMold { Code=new("game:ingotmold-blue-fired") });
        int writes=0, notifications=0, draws=0, uploads=0, lines=0, registered=0;
        long clock=100;
        BlockPos? denied=null;
        var claims=Stub.Create<ILandClaimAPI>((m,a)=>{
            if (m.Name=="TestAccess") return Equals(denied,a![1]) ? (EnumWorldAccessResponse)99 : EnumWorldAccessResponse.Granted;
            if (m.Name=="TryAccess") { if (Equals(denied,a![1])) notifications++; return true; }
            return null;
        });
        var blocks = Stub.Create<IBlockAccessor>((m,a)=>{
            if (m.Name=="SetBlock") writes++;
            bool atPipe = pipe!=null && Equals(anchor,a?[0]);
            bool atGutter = gutter!=null && Equals(anchor,a?[0]);
            return m.Name switch {
                "GetBlockEntity" when atGutter => gutter, "GetBlock" when atGutter => channel,
                "GetBlockEntity" when gutter!=null && Equals(mold.Pos,a?[0]) => mold,
                "GetBlockEntity" => atPipe ? pipe : null, "GetBlock" => atPipe ? copper : air,
                "IsValidPos" or "IsSideSolid" => true, "GetChunkAtBlockPos" => chunk, _=>null };
        });
        var world = Stub.Create<IClientWorldAccessor>((m,a)=>m.Name switch {
            "get_BlockAccessor"=>blocks, "get_Claims"=>claims, "get_Player"=>player, "get_Side"=>EnumAppSide.Client,
            "get_ElapsedMilliseconds"=>clock, "GetIntersectingEntities"=>Array.Empty<Entity>(),
            "GetBlock" when Equals(a![0],table.Code)=>table, _=>null });
        var events = Stub.Create<IClientEventAPI>((m,_)=>{
            if (m.Name=="RegisterRenderer") registered++;
            if (m.Name=="UnregisterRenderer") registered--;
            return null;
        });
        Vec4f? tint=null;
        var shader=Stub.Create<IStandardShaderProgram>((m,a)=>{
            if (m.Name=="set_RgbaTint") tint=(Vec4f)a![0]!;
            return null;
        });
        var render=Stub.Create<IRenderAPI>((m,_)=>{
            if (m.Name=="RenderLine") lines++;
            if (m.Name=="RenderMultiTextureMesh") draws++;
            if (m.Name=="UploadMultiTextureMesh") { uploads++; return new MultiTextureMeshRef([],[]); }
            return m.Name switch { "PreparedStandardShader"=>shader,
                "get_CameraMatrixOriginf" or "get_CurrentProjectionMatrix"=>Mat4f.Create(), _=>null };
        });
        var asset=Stub.Create<IAsset>((m,_)=>m.Name=="ToObject" ? new Shape() : null);
        var assets=Stub.Create<IAssetManager>((m,_)=>m.Name=="TryGet" ? asset : null);
        var tess=Stub.Create<ITesselatorAPI>((m,a)=>{
            if (m.Name=="TesselateShape") a![2]=new MeshData(4,6);
            return null;
        });
        var client=Stub.Create<ICoreClientAPI>((m,_)=>m.Name switch {
            "get_World"=>world, "get_Event"=>events, "get_Render"=>render, "get_Assets"=>assets,
            "get_Tesselator"=>tess, "get_Side"=>EnumAppSide.Client, _=>null });
        using (var preview = new PlacementPreview())
        {
            preview.StartClientSide(client);
            void Show()
            {
                draws=lines=0;
                tint=null;
                preview.OnRenderFrame(.016f,EnumRenderStage.AfterOIT);
                preview.OnRenderFrame(.016f,EnumRenderStage.AfterFinalComposition);
            }
            slot.Itemstack=new ItemStack(table);
            Show(); Show();
            check(draws==1 && uploads==1 && tint is { W: >0 and <1 } && tint.Y>tint.X,
                "Valid comparator ghost draws one translucent mesh, reused across frames");
            denied=anchor.EastCopy().UpCopy();
            clock+=150;
            Show();
            check(draws==1 && tint!=null && tint.X>tint.Y && notifications==0,
                "Claimed upper corner gets a red preview without sending access errors");
            denied=null;
            slot.Itemstack=new ItemStack(copper);
            Show();
            check(draws==7 && tint!=null && tint.Y>tint.X,"Copper preview draws the hub plus six arms or caps");
            slot.Itemstack=new ItemStack(bronze);
            Show();
            check(draws==5 && tint!=null && tint.Y>tint.X,"Irrigator preview includes both ends and planned ceiling hangers");
            pipe=new BlockEntityFluidPipe { Api=client, Pos=anchor };
            Set(pipe,"Block",copper);
            pipe.ConfigurePlacedPort(BlockFacing.EAST);
            hit.SelectionBoxIndex=1;
            slot.Itemstack=new ItemStack(new Item { Code=new("game:wrench-copper") });
            Show();
            check(lines==1 && draws==1 && tint!=null && tint.X>tint.Y,"Wrench minus and red sleeve mark the selected arm");
            entity.Controls.ShiftKey=true;
            Show();
            check(lines==2 && draws==1 && tint!=null && tint.Y>tint.X && !pipe.IsPortEnabled(BlockFacing.WEST),
                "Sneak immediately previews the opposite port with a plus and leaves it closed");
            denied=anchor;
            clock+=150;
            Show();
            check(lines==2 && tint!=null && tint.X>tint.Y && tint.Y>tint.Z && notifications==0,
                "A denied wrench edit becomes an amber cross without claim notifications");
            denied=null;
            pipe=null;
            entity.Controls.ShiftKey=false;
            hit.SelectionBoxIndex=0;
            slot.Itemstack=new ItemStack(channel);
            Show();
            check(draws==5 && tint!=null && tint.Y>tint.X,"The gutter ghost draws its center and four side fittings");
            gutter=new CastingChannel { Api=client, Pos=anchor };
            Set(gutter,"Block",channel);
            hit.Face=BlockFacing.SOUTH;
            slot.Itemstack=new ItemStack(new Item { Code=new("game:wrench-copper") });
            Show();
            check(draws==3 && lines==2 && !gutter.Has(BlockFacing.SOUTH) && tint!=null && tint.Y>tint.X,
                "Wrench previews the new arm, gate and short lip together over a real mold");
            entity.Controls.ShiftKey=true;
            Show();
            check(draws==1 && lines==1 && gutter.Has(BlockFacing.NORTH) && tint!=null && tint.X>tint.Y,
                "Sneak previews removal of the opposite gutter arm without changing its layout");
            slot.Itemstack=null;
            Show();
            check(draws==0 && lines==0 && writes==0,"Stowing the tool clears the overlay and no preview places blocks");
        }
        check(registered==0,"Both preview passes unregister on disposal");
    }
}
