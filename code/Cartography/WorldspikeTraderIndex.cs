using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>Remember an actual trader in its generated camp when the server unloads it.
/// Loaded camps are checked live. Death, removal or leaving the camp invalidates the observation.</summary>
internal sealed class WorldspikeTraderIndex(ICoreServerAPI api) : IDisposable
{
    internal const string Key="gearwright:worldspike-traders";
    private sealed record Camp(string Trader,int X,int Y,int Z,int TraderX,int TraderZ);
    private readonly Dictionary<long,Camp> camps=new();
    private JObject document=new() { ["schemaVersion"]=1, ["camps"]=new JObject() };
    private bool initialized, writable, dirty;

    internal void Start()
    {
        api.Event.SaveGameLoaded+=Load;
        api.Event.SaveGameCreated+=Load;
        api.Event.GameWorldSave+=Save;
        api.Event.OnEntityLoaded+=Observe;
        api.Event.OnEntitySpawn+=Observe;
        api.Event.OnEntityDeath+=Died;
        api.Event.OnEntityDespawn+=Despawned;
    }

    internal void Load()
    {
        if (initialized) return;
        initialized=true;
        var bytes=api.WorldManager.SaveGame.GetData(Key);
        if (bytes==null) { writable=true; return; }
        try
        {
            var root=JObject.Parse(new UTF8Encoding(false,true).GetString(bytes),
                new JsonLoadSettings { DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error });
            if (root["schemaVersion"]?.Type!=JTokenType.Integer || (long?)root["schemaVersion"]!=1 ||
                root["camps"] is not JObject entries) throw new JsonException("Unsupported trader index schema");
            foreach (var entry in entries.Properties())
            {
                if (!long.TryParse(entry.Name,out long id) || id<=0 || entry.Value is not JObject value ||
                    value["Trader"]?.Type!=JTokenType.String ||
                    new[]{"X","Y","Z","TraderX","TraderZ"}.Any(k=>value[k]?.Type!=JTokenType.Integer) ||
                    value.ToObject<Camp>() is not { } camp || camp.Trader.Length is <1 or >100 ||
                    !IsTraderCode(new AssetLocation(camp.Trader)) ||
                    camp.X<0 || camp.Y<0 || camp.Z<0 || camp.TraderX<0 || camp.TraderZ<0 || !camps.TryAdd(id,camp))
                    throw new JsonException("Invalid trader observation");
            }
            document=root;
            writable=true;
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or OverflowException or FormatException)
        {
            writable=false;
            camps.Clear();
            api.Logger.Error("[Gearwright] Worldspike trader observations are read-only. Original data retained: {0}",e.Message);
        }
    }

    internal void Save()
    {
        if (!writable || !dirty) return;
        api.WorldManager.SaveGame.StoreData(Key,Encoding.UTF8.GetBytes(document.ToString(Formatting.None)));
        dirty=false;
    }

    private void Forget(long id)
    {
        if (!writable || !camps.Remove(id)) return;
        ((JObject)document["camps"]!).Remove(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        dirty=true;
    }

    private static bool IsTraderCode(AssetLocation? code) => code is { Valid:true } &&
        code.Path.Split('-') is ["trader", { Length: >0 }, { Length: >0 }, { Length: >0 }];

    internal void Observe(Entity entity)
    {
        if (!writable || entity is not EntityTrader trader || trader.EntityId<=0) return;
        if (!trader.Alive || trader.Pos.Dimension!=0 || !IsTraderCode(trader.Code))
        { Forget(trader.EntityId); return; }
        int size=api.WorldManager.RegionSize;
        int x=(int)trader.Pos.X,y=(int)trader.Pos.Y,z=(int)trader.Pos.Z;
        if (size<=0 || x<0 || z<0 || y<0) return;
        int rx=x/size,rz=z/size;
        bool resident=api.WorldManager.GetMapRegion(rx,rz)!=null;
        for (int dz=Math.Max(0,rz-1);dz<=rz+1;dz++)
        for (int dx=Math.Max(0,rx-1);dx<=rx+1;dx++)
        {
            if (api.WorldManager.GetMapRegion(dx,dz)?.GeneratedStructures is not { } structures) continue;
            GeneratedStructure? site;
            lock (structures) site=structures.FirstOrDefault(s=>s.Location?.Contains(trader.Pos.XYZ)==true &&
                WorldspikeSurvey.StructureGroup(s.Group,s.Code)=="merchants");
            if (site==null) continue;
            var center=site.Location.Center;
            var camp=new Camp(trader.Code.ToShortString(),center.X,y,center.Z,x,z);
            if (camps.GetValueOrDefault(trader.EntityId)==camp) return;
            camps[trader.EntityId]=camp;
            var entries=(JObject)document["camps"]!;
            var key=trader.EntityId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (entries[key] is JObject old) old.Merge(JObject.FromObject(camp));
            else entries[key]=JObject.FromObject(camp);
            dirty=true;
            return;
        }
        if (resident || camps.TryGetValue(trader.EntityId,out var known) && (known.TraderX!=x || known.TraderZ!=z))
            Forget(trader.EntityId);
    }

    private void Died(Entity entity,DamageSource reason) { if (entity is EntityTrader) Forget(entity.EntityId); }
    internal void Despawned(Entity entity,EntityDespawnData reason)
    {
        if (entity is not EntityTrader) return;
        if (reason.Reason is EnumDespawnReason.Unload or EnumDespawnReason.OutOfRange or EnumDespawnReason.Disconnect)
            Observe(entity);
        else Forget(entity.EntityId);
    }

    internal void Find(BlockPos source,WorldspikeMarkerSpacing markers,List<WorldspikeTarget> targets)
    {
        foreach (var (id,camp) in camps)
        {
            if (WorldspikeSurvey.Distance(source,camp.X,camp.Z)>(long)WorldspikeSurvey.MerchantRadius*WorldspikeSurvey.MerchantRadius ||
                markers.Excludes(camp.X,camp.Z,null) || api.World.GetEntityById(id)!=null) continue;
            // If its last chunk is resident, only the live camp check can report the merchant.
            if (api.WorldManager.GetChunk(new BlockPos(camp.TraderX,camp.Y,camp.TraderZ,0))!=null) continue;
            var code=new AssetLocation(camp.Trader);
            targets.Add(new("merchants","merchants",code.Domain+":item-creature-"+code.Path,camp.X,camp.Y,camp.Z));
        }
    }

    public void Dispose()
    {
        api.Event.SaveGameLoaded-=Load;
        api.Event.SaveGameCreated-=Load;
        api.Event.GameWorldSave-=Save;
        api.Event.OnEntityLoaded-=Observe;
        api.Event.OnEntitySpawn-=Observe;
        api.Event.OnEntityDeath-=Died;
        api.Event.OnEntityDespawn-=Despawned;
    }
}
