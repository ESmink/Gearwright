using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Jonas;

// The server counts absolute shaft travel for the recipe. Only the local axle
// has the signed, per-render-frame phase needed to keep meshing teeth together.
internal sealed class ComparatorMotion
{
    internal const double DiscRatio = .9 / 1.68;
    private object? axle;
    private double input, previous, frame, engagement;
    private bool gearbox;
    internal double Input => input;
    internal double Spindle { get; private set; }
    internal bool Coupled { get; private set; }

    internal static double Project(double radians, int x, int z, BlockFacing front)
    {
        var direction=front.GetCW().Normali;
        return radians*(x*direction.X+z*direction.Z)/Math.Tau;
    }

    internal void Mount(bool isGearbox, double progress)
    {
        gearbox=isGearbox;
        frame=progress*96;
        Spindle=(gearbox ? 18 : 12)*Math.Clamp(frame-12,0,74)/(96*4);
        Coupled=false;
        engagement=0;
    }

    internal bool Update(object? source,double turns,double progress,bool working,float dt)
    {
        var before=(input,Spindle,frame,engagement);
        frame=progress*96;
        bool valid=source!=null && double.IsFinite(turns);
        bool continuous=valid && ReferenceEquals(axle,source);
        // Unwrap before dividing. A modulo-one input otherwise kicks the
        // countershaft back half a revolution at each pass through zero.
        double travel=continuous ? Math.IEEERemainder(turns-previous,1) : 0;
        if (valid)
        {
            input=continuous ? input+travel : turns;
            previous=turns;
        }
        axle=valid ? source : null;
        double step=8*Math.Clamp((double)dt,0,.25);
        engagement=Math.Clamp(engagement+(working && valid ? step : -step),0,1);
        bool seated=working && engagement==1 && frame is >=12 and <=86;
        if (Coupled && seated && continuous) Spindle+=travel/4;
        Coupled=seated;
        return before!=(input,Spindle,frame,engagement);
    }

    private double Ramp(double start,double end)
    {
        double t=Math.Clamp((frame-start)/(end-start),0,1);
        return t*t*(3-2*t);
    }

    private static float Degrees(double turns) => (float)(Math.IEEERemainder(turns,1)*360);

    internal void Adjust(string name,ElementPose pose)
    {
        switch (name)
        {
            case "gear-axis-0-rotor": pose.degZ=Degrees(input); break;
            case "compound-rotor": pose.degZ=Degrees(-input/2); break;
            case "gear-axis-1-rotor": pose.degZ=Degrees(input/4); break;
            case "selector": pose.translateX*=(float)engagement; break;
            case "output-clutch":
                pose.translateZ*=(float)engagement;
                pose.degZ=Degrees(Spindle);
                break;
            case "output-quill": pose.degZ=Degrees(Spindle); break;
            case "brake-shaft-rotor": pose.degZ=Degrees(gearbox ? -Spindle : Spindle); break;
            case "input-disc":
            case "output-disc":
            case "sample-GearLarger1":
            case "sample-GearLarger30": pose.degY=Degrees(-Spindle*DiscRatio); break;
            case "sample-GearLarger26": pose.degY=Degrees(Spindle*DiscRatio); break;
            case "sample-GearA1": pose.degZ=(float)(48*Math.Sin(Math.Tau*Spindle)); break;
            case "sample-GearA5": pose.degZ=(float)(-96*Math.Sin(Math.Tau*Spindle)); break;
            case "phase-scale-reference":
            case "phase-scale-work":
                double swing=33*Ramp(13,27)*(1-Ramp(74,86));
                double lag=name=="phase-scale-work" ? 1-Ramp(31,57) : 0;
                pose.degZ=(float)(swing*(Math.Sin(Math.Tau*Spindle)+lag*Math.Cos(Math.Tau*Spindle)));
                break;
        }
    }
}
