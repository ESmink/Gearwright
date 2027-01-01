using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Rifts;

// Independent of the wreck. Mining, unloading and replacing the block cannot
// reset the calendar deadline. Each location has at most one wave schedule.
internal sealed class RiftBreachAreas
{
    internal const string Key = "gearwright:rift-breaches";
    internal const int Radius = 64;
    internal const double WaveHours = 2;
    internal sealed record Area(BlockPos Center, double Expires, double NextWave, JObject Data);
    private readonly List<Area> areas = new();
    private JObject document = new() { ["schemaVersion"] = 1 };
    private bool writable = true;
    internal bool Dirty { get; private set; }
    internal int Count => areas.Count;
    internal BlockPos[] Centers => areas.Select(a => a.Center.Copy()).ToArray();

    internal static RiftBreachAreas Read(byte[]? bytes, ILogger logger)
    {
        var result = new RiftBreachAreas();
        if (bytes == null) return result;
        try
        {
            var root = JObject.Parse(new UTF8Encoding(false,true).GetString(bytes),
                new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (root["schemaVersion"]?.Type != JTokenType.Integer || (int?)root["schemaVersion"] != 1 ||
                root["areas"] is not JArray entries) throw new JsonException("Unsupported breach schema");
            var seen = new HashSet<BlockPos>();
            foreach (var token in entries)
            {
                if (token is not JObject data ||
                    data["x"]?.Type != JTokenType.Integer || data["y"]?.Type != JTokenType.Integer ||
                    data["z"]?.Type != JTokenType.Integer ||
                    data["expires"]?.Type is not (JTokenType.Integer or JTokenType.Float) ||
                    data["nextWave"]?.Type is not (JTokenType.Integer or JTokenType.Float))
                    throw new JsonException("Malformed breach area");
                var center = new BlockPos((int)data["x"]!, (int)data["y"]!, (int)data["z"]!);
                double end = (double)data["expires"]!, next = (double)data["nextWave"]!;
                if (!double.IsFinite(end) || !double.IsFinite(next) || next > end || !seen.Add(center))
                    throw new JsonException("Invalid or duplicate breach schedule");
                result.areas.Add(new(center,end,next,data));
            }
            result.document = root;
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or OverflowException or FormatException)
        {
            result.writable = false;
            result.areas.Clear();
            logger.Error("[Gearwright] Rift breach data is read-only. Original bytes retained. Restore a backup or upgrade Gearwright. {0}",e.Message);
        }
        return result;
    }

    internal byte[]? Write()
    {
        if (!writable) return null;
        var entries = new JArray();
        foreach (var area in areas)
        {
            var entry = (JObject)area.Data.DeepClone();
            entry["x"] = area.Center.X;
            entry["y"] = area.Center.Y;
            entry["z"] = area.Center.Z;
            entry["expires"] = area.Expires;
            entry["nextWave"] = area.NextWave;
            entries.Add(entry);
        }
        document["areas"] = entries;
        return Encoding.UTF8.GetBytes(document.ToString(Formatting.None));
    }

    internal void Saved() => Dirty = false;

    internal void Start(BlockPos center, double now, double expires)
    {
        int i = areas.FindIndex(a => a.Center.Equals(center));
        var entry = new Area(center.Copy(), expires, Math.Min(expires, now+WaveHours),
            i < 0 ? new JObject() : areas[i].Data);
        if (i < 0) areas.Add(entry);
        else areas[i] = entry;
        Dirty = writable;
    }

    internal bool Expire(double now)
    {
        if (areas.RemoveAll(a => a.Expires <= now) == 0) return false;
        Dirty = writable;
        return true;
    }

    // One wave per service interval across the whole server. Jumping forward
    // in the calendar or loading a save must never replay a backlog of waves.
    internal Area? TakeWave(double now)
    {
        int i = areas.FindIndex(a => a.NextWave <= now && now < a.Expires);
        if (i < 0) return null;
        var area = areas[i];
        areas.RemoveAt(i);
        areas.Add(area with { NextWave = Math.Min(area.Expires, now+WaveHours) });
        Dirty = writable;
        return area;
    }
}

// Only server-chosen centers are needed for the client's stability meter.
// Expiration is authoritative and sends a replacement, including an empty list.
[ProtoContract]
internal sealed class RiftBreachSnapshot
{
    [ProtoMember(1)] public int[] Coordinates { get; set; } = [];

    internal static RiftBreachSnapshot From(BlockPos[] centers) =>
        new() { Coordinates = centers.SelectMany(p => new[] { p.X,p.Y,p.Z }).ToArray() };

    internal BlockPos[] Positions()
    {
        var result = new BlockPos[Coordinates.Length/3];
        for (int i=0; i<result.Length; i++)
            result[i] = new BlockPos(Coordinates[3*i],Coordinates[3*i+1],Coordinates[3*i+2]);
        return result;
    }
}
