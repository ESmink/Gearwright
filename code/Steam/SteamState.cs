using System;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Gearwright.Steam;

internal sealed class SteamState
{
    public const string Key = "gearwrightSteam";
    private IAttribute? original;
    public bool Writable { get; private set; } = true;
    public double Water, Steam, Fuel, Progress, Warmth;
    public double Temperature = 20;
    // Two bits per horizontal face. 0 casing, 1 water, 2 steam.
    public int Ports;
    public bool DraftOpen = true;
    public bool Lit, HatchOpen, HatchOwner;
    public BlockFacing HatchFace = BlockFacing.NORTH;
    private int schemaVersion = 1;
    public BlockFacing RadiatorInlet { get; private set; } = BlockFacing.EAST;

    internal void ConfigureFirebox()
    {
        if (!Writable || schemaVersion >= 3) return;
        if (schemaVersion == 1) SetRadiatorInlet(BlockFacing.EAST);
        Lit = Fuel > 0 && DraftOpen;
        HatchOwner = original is ITreeAttribute old && (old.GetInt("fittings") & 1) != 0;
        schemaVersion = 3;
    }

    // Schema 1 radiators took steam from the east. Only a configured mount needs schema 2.
    public void SetRadiatorInlet(BlockFacing face)
    {
        if (!Writable || face == BlockFacing.UP) return;
        schemaVersion = Math.Max(2,schemaVersion);
        RadiatorInlet = face;
    }
    public static SteamState Read(IAttribute? source)
    {
        SteamState s = new();
        if (source == null) return s;
        s.original = source.Clone();
        s.Writable = false;
        if (source is not ITreeAttribute t || t["schemaVersion"] is not IntAttribute version || version.value is < 1 or > 3
            || t["ports"] is not IntAttribute bits || bits.value is < 0 or > 255) return s;
        if (version.value >= 2)
        {
            if (t["radiatorInlet"] is not StringAttribute inlet || string.IsNullOrEmpty(inlet.value) ||
                BlockFacing.FromCode(inlet.value) is not { } face || face == BlockFacing.UP) return s;
            s.RadiatorInlet = face;
            s.schemaVersion = 2;
        }
        if (version.value == 3)
        {
            if (t["lit"] is not BoolAttribute lit || t["hatchOpen"] is not BoolAttribute open ||
                t["hatchOwner"] is not BoolAttribute owner || t["hatchFace"] is not StringAttribute hatch ||
                string.IsNullOrEmpty(hatch.value) || BlockFacing.FromCode(hatch.value) is not { IsHorizontal:true } face ||
                (t.HasAttribute("serviceFace") && (t["serviceFace"] is not IntAttribute idx || idx.value is < 0 or > 3))) return s;
            s.Lit = lit.value; s.HatchOpen = open.value; s.HatchOwner = owner.value;
            s.HatchFace = face; s.schemaVersion = 3;
            foreach (var (key,max) in new[]{("burningGrates",64),("chargeHundredths",6400),("queuedCoal",int.MaxValue)})
                if (t.HasAttribute(key) && (t[key] is not IntAttribute value || value.value < 0 || value.value > max)) return s;
        }
        for (int shift = 0; shift < 8; shift += 2)
            if (((bits.value >> shift) & 3) == 3) return s;
        foreach (var (key,min,max) in new[] { ("width",1,8), ("depth",1,8), ("courses",1,2), ("walls",0,15), ("fittings",0,15), ("installedGrates",0,64) })
            if (t.HasAttribute(key) && (t[key] is not IntAttribute n || n.value < min || n.value > max)) return s;
        foreach (string key in new[]{"bankRate","bankReserve"})
            if (t.HasAttribute(key) && (t[key] is not DoubleAttribute n || !double.IsFinite(n.value) || n.value is < 0 or > 16000)) return s;
        if (t.HasAttribute("anchor") && t["anchor"] is not BoolAttribute) return s;
        foreach (string key in new[] { "water", "temperature", "steam", "fuel", "progress", "warmth" })
            if (t[key] is not DoubleAttribute a || !double.IsFinite(a.value) ||
                (key != "temperature" && a.value < 0)) return s;
        if ((t.HasAttribute("draftOpen") && t["draftOpen"] is not BoolAttribute) ||
            t.GetDouble("fuel") > 1 || t.GetDouble("water") > 1.000001 || t.GetDouble("steam") > 250 ||
            t.GetDouble("warmth") > 10 || t.GetDouble("temperature") is < -273 or > 100) return s;
        s.Water = t.GetDouble("water"); s.Temperature = t.GetDouble("temperature");
        s.Steam = t.GetDouble("steam"); s.Fuel = t.GetDouble("fuel"); s.Ports = bits.value;
        s.DraftOpen = t.GetBool("draftOpen",true);
        s.Progress = t.GetDouble("progress"); s.Warmth = t.GetDouble("warmth"); s.Writable = true;
        return s;
    }
    public IAttribute Write()
    {
        if (!Writable) return original!.Clone();
        var t = original is ITreeAttribute saved ? saved.Clone() : new TreeAttribute();
        t.SetInt("schemaVersion", schemaVersion);
        if (schemaVersion >= 2) t.SetString("radiatorInlet", RadiatorInlet.Code);
        if (schemaVersion == 3)
        {
            t.SetBool("lit",Lit); t.SetBool("hatchOpen",HatchOpen);
            t.SetBool("hatchOwner",HatchOwner); t.SetString("hatchFace",HatchFace.Code);
        }
        t.SetInt("ports", Ports); t.SetDouble("water", Water);
        t.SetDouble("temperature", Temperature); t.SetDouble("steam", Steam); t.SetDouble("fuel", Fuel);
        t.SetDouble("progress", Progress); t.SetDouble("warmth", Warmth); t.SetBool("draftOpen",DraftOpen);
        return t;
    }
}
