using System;
using System.Collections.Generic;
using System.Linq;
using Gearwright.Hydraulics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using static Gearwright.Contracts.PumpRuntimeFixture;
using static Gearwright.Hydraulics.PipePlacement;

namespace Gearwright.Contracts;

internal static class PipePlacementFixture
{
    internal static void Run(Action<bool,string> check)
    {
        var anchor = new BlockPos(10,10,10);
        var pipes = new Dictionary<BlockPos,BlockEntityFluidPipe>();
        var air = new Block { Replaceable=10000 };
        var chunk = Stub.Create<IWorldChunk>((_,_) => null);
        BlockPos? denied = null;
        var claims = Stub.Create<ILandClaimAPI>((m,a) => m.Name=="TestAccess" ?
            Equals(denied,a![1]) ? (EnumWorldAccessResponse)99 : EnumWorldAccessResponse.Granted : null);
        var player = Stub.Create<IPlayer>((_,_) => null);
        var accessor = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlockEntity" => pipes.GetValueOrDefault((BlockPos)a![0]!),
            "GetChunkAtBlockPos" => chunk, "GetBlock" => air, _ => null });
        var world = Stub.Create<IWorldAccessor>((m,_) => m.Name switch {
            "get_BlockAccessor" => accessor, "get_Side" => EnumAppSide.Server,
            "get_Claims" => claims, _ => null });
        var system = new HydraulicNetworkSystem();
        var loader = Stub.Create<IModLoader>((m,_) => m.Name=="GetModSystem" ? system : null);
        var api = Stub.Create<ICoreAPI>((m,_) => m.Name switch {
            "get_World" => world, "get_Side" => EnumAppSide.Server, "get_ModLoader" => loader, _ => null });
        BlockEntityFluidPipe Pipe(BlockPos pos, int mask)
        {
            var pipe = new BlockEntityFluidPipe { Api=api, Pos=pos };
            Set(pipe,"Block",new BlockFluidPipe { Code=new("gearwright:fluid-pipe-copper") });
            pipe.ConfigurePlacedPorts(new(mask,0,0));
            pipes[pos]=pipe;
            system.Register(pipe);
            return pipe;
        }
        var north = BlockFacing.NORTH;
        var south = BlockFacing.SOUTH;
        var down = BlockFacing.DOWN;
        var east = BlockFacing.EAST;
        foreach (var face in BlockFacing.ALLFACES)
            check(Plan(accessor,anchor,face,false).Ports==Bit(face), "Bare pipe points toward "+face.Code);
        var back = Pipe(anchor.NorthCopy(),Bit(north));
        var front = Pipe(anchor.SouthCopy(),Bit(north));
        var side = Pipe(anchor.EastCopy(),Bit(east));
        var link = Plan(accessor,anchor,north,false);
        string failure="";
        check(link.Ports==(Bit(north)|Bit(south)) && link.Mates==Bit(north) && !back.IsPortEnabled(south),
            "Bridge preview includes the clicked mate and open end without world edits");
        check(Plan(accessor,anchor,down,false).Ports==Bit(south) &&
            Plan(accessor,anchor,BlockFacing.UP,true).Ports==Bit(BlockFacing.UP),
            "Floor placement follows open sockets and sneak overrides automatic branches");
        denied=back.Pos;
        check(!link.Validate(world,player,anchor,ref failure) && failure=="claimed" && !back.IsPortEnabled(south),
            "A placement cannot silently open a claimed neighbouring pipe");
        denied=null;
        void Fill(BlockEntityFluidPipe pipe,string code) =>
            pipe.ApplySimulationState(new(code),1,20,0,"idle",null,0,[],1);
        var further=Pipe(back.Pos.NorthCopy(),Bit(south));
        Fill(further,"game:waterportion");
        Fill(front,"gearwright:steam");
        check(!link.Validate(world,player,anchor,ref failure) && failure=="gearwright-pipe-content-conflict" &&
            !BlockIrrigatorPipe.Placement(accessor,anchor,false).Validate(world,player,anchor,ref failure),
            "Both pipe types reject mixed contents beyond a closed reciprocal socket");
        Fill(front,"game:waterportion");
        check(link.Validate(world,player,anchor,ref failure),"Compatible runs can be joined");
        var hub=Pipe(anchor,0);
        hub.ConfigurePlacedPorts(link);
        check(back.IsPortEnabled(south) && front.IsPortEnabled(north) && !side.IsPortEnabled(east.Opposite) &&
            BlockFacing.ALLFACES.All(f => hub.IsPortEnabled(f)==((link.Ports & Bit(f))!=0)),
            "Committed arms match the plan and unrelated side sockets stay shut");
        var hit = new BlockSelection { Position=anchor, Face=east };
        check(BlockFluidPipe.WrenchFace(hub,hit,false)==east && BlockFluidPipe.WrenchFace(hub,hit,true)==east.Opposite,
            "Hub targets its hit normal and sneak reaches the hidden face");
        hub.ConfigurePlacedPorts(new(63,0,0));
        foreach (var face in BlockFacing.ALLFACES)
        for (int box=1;box<=2;box++)
        {
            hit.SelectionBoxIndex=1+2*face.Index+box-1;
            check(BlockFluidPipe.WrenchFace(hub,hit,false)==face &&
                BlockFluidPipe.WrenchFace(hub,hit,true)==face.Opposite,
                "Wrench resolves sleeve or collar "+box+" of "+face.Code+" from the side");
        }
        hub.ConfigurePlacedPorts(new(Bit(north),0,0));
        Fill(front,"gearwright:steam");
        check(HydraulicNetworkSystem.ConflictingContents(world,anchor,Bit(south),hub) && !hub.TryTogglePort(south,player) &&
            !hub.IsPortEnabled(south) && hub.TryTogglePort(north,player) && !hub.IsPortEnabled(north),
            "Blocked wrench edit leaves the pipe alone and closing a port remains possible");
    }
}
