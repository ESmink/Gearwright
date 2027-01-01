using System;

namespace Gearwright.Mechanics;

// Mode is a live packet field. Only the wrench setting survives unload.
internal enum DriveMode : byte { Waiting, Bypassed, Contact, Overload, Reserve, Ambiguous, Testing, Pickup }

internal struct RollerContact
{
    internal DriveMode Mode { get; private set; }
    internal bool CheckLoad { get; private set; }
    private float retry, elapsed, stalledFor, sampleTime;
    private double sampleAngle;
    internal const float RetrySeconds = 3;
    private const float TestSeconds = .4f, PickupSeconds = .65f;
    private const float Rub = .01f, TestGrip = .10f;

    // Fractions of the normal, slip-limited transfer. A stationary supply
    // can't run a retry. A seated clutch can still coast on a flywheel.
    internal float Engagement => Mode switch {
        DriveMode.Contact => 1,
        DriveMode.Overload => Rub,
        DriveMode.Testing => TestGrip,
        DriveMode.Pickup => TestGrip + (1-TestGrip)*Math.Min(1,elapsed/PickupSeconds),
        _ => 0
    };

    internal void Advance(float input,float output,float seconds,double outputAngle = double.NaN)
    {
        CheckLoad = false;
        bool driven = Math.Abs(input)>.003f;
        bool stopped = driven && Math.Abs(output)<.001f;
        if (Mode==DriveMode.Waiting && stopped)
        {
            CheckLoad = driven;
            return;
        }
        if (Mode==DriveMode.Overload)
        {
            retry = Math.Max(0,retry-seconds);
            if (driven && retry<=.00001f)
            {
                Mode = DriveMode.Testing;
                elapsed = 0;
            }
            return;
        }
        if (Mode is DriveMode.Testing or DriveMode.Pickup)
        {
            if (!driven) { Slip(); return; }
            elapsed += seconds;
            if (Mode==DriveMode.Testing)
            {
                CheckLoad = elapsed >= TestSeconds;
                return;
            }
            // Let the branch build speed before restoring normal contact.
            // A trapped piston can rock without making useful progress.
            if (elapsed < PickupSeconds) return;
            if (output*Math.Sign(input) >= .7f*Math.Abs(input)) Mode = DriveMode.Contact;
            else if (elapsed >= RetrySeconds) { Slip(); return; }
        }
        else Mode = DriveMode.Contact;

        stalledFor = stopped ? stalledFor+seconds : 0;
        if (stalledFor >= .20f) { Slip(); return; }
        // Check net travel only at slow speeds so a full turn cannot alias
        // into a stall. Keep the pressure-recoil guard during pickup too.
        if (!driven || !double.IsFinite(outputAngle) || Math.Abs(output) > Math.Min(.08f,Math.Abs(input)*.25f))
            sampleTime = 0;
        else
        {
            if (sampleTime==0) sampleAngle = outputAngle;
            sampleTime += seconds;
            if (sampleTime >= .30f)
            {
                sampleTime = 0;
                if (Math.Abs(outputAngle-sampleAngle) < Math.Min(.01f, Math.Abs(input)*.08f)) Slip();
            }
        }
    }

    private void Slip()
    {
        retry = Mode==DriveMode.Testing ? RetrySeconds-TestSeconds : RetrySeconds;
        stalledFor = sampleTime = elapsed = 0;
        Mode = DriveMode.Overload;
    }

    internal void ResolveLoad(bool safe)
    {
        CheckLoad = false;
        if (!safe) { Slip(); return; }
        elapsed = 0;
        Mode = Mode==DriveMode.Testing ? DriveMode.Pickup : DriveMode.Contact;
    }
}

internal readonly record struct ShaftTorques(float First, float Second)
{
    internal ShaftTorques WithGrip(float grip) => new(First*grip,Second*grip);
}

// The shaft angles come from the two networks. The weighted spindle is a
// visual follower only. Its smaller radius doubles the mean drum velocity.
internal struct RollerMotion
{
    internal double Angle { get; private set; }
    internal double Velocity { get; private set; }
    internal float Yaw { get; private set; }
    private float lift, pressure;
    private bool sampled;

    internal void Advance(DriveMode mode,int direction,double firstTravel,double secondTravel,float dt)
    {
        bool raised = mode is DriveMode.Waiting or DriveMode.Bypassed or DriveMode.Reserve or DriveMode.Ambiguous;
        float target = raised ? direction : 0;
        float grip = raised ? 0 : mode==DriveMode.Overload ? .1f : 1;
        if (!sampled)
        {
            lift = target;
            pressure = grip;
            sampled = true;
        }
        else if (dt is >0 and <.25f)
        {
            // A disconnected shaft lifts the journals. Reserve is a legacy packet state.
            // Skidding and every retry keep them at the foot of the guides.
            lift += Math.Clamp(target-lift,-dt/.6f,dt/.6f);
            pressure += Math.Clamp(grip-pressure,-3*dt,3*dt);
            double p = Math.Abs(lift)>.05f ? 0 : pressure;
            double rate = 10*p + 1.62*(1-p);
            double combined = (Math.IEEERemainder(firstTravel,Math.Tau) +
                           Math.IEEERemainder(secondTravel,Math.Tau))/dt;
            double desired = -10*p*combined/rate;
            double after = desired + (Velocity-desired)*Math.Exp(-rate*dt);
            Angle = (Angle+(Velocity+after)*.5*dt)%Math.Tau;
            Velocity = after;
        }
        Yaw = 11.6f*lift*Math.Abs(lift)*(3-2*Math.Abs(lift));
    }
}

internal static class TimberDriveMath
{
    // One torque sample per native network update, regardless of how often
    // the block listener refreshes the contacts. Both pulleys see the same
    // tangential force. Gear ratios reflect it back into network coordinates.
    internal static ShaftTorques Transfer(float first, float second, float ratioA, float ratioB,
        int nodesA, int nodesB, BeltFriction? belt, float rollerLimit = .20f)
    {
        if (!float.IsFinite(first) || !float.IsFinite(second) || !float.IsFinite(ratioA) || !float.IsFinite(ratioB) ||
            ratioA==0 || ratioB==0) return default;
        if (Math.Abs(first)<=1e-6f) first = 0;
        if (Math.Abs(second)<=1e-6f) second = 0;
        double a = ratioA, b = ratioB;
        double ia = Math.Pow(Math.Max(1,nodesA),.25), ib = Math.Pow(Math.Max(1,nodesB),.25);
        // Fraction of the slip to close per sample and maximum pulley torque.
        var (response, limit) = belt switch {
            BeltFriction.Light => (.10,.03),
            BeltFriction.Normal => (.25,.09),
            BeltFriction.Firm => (.55,.18),
            _ => (.95,(double)rollerLimit)
        };
        double slip = first*a-second*b;
        double torque = Math.Clamp(slip*response/(a*a/ia+b*b/ib),-limit,limit);
        // A counter-rotating pulley can only brake to rest in this sample.
        // Never bill the opposite shaft for a force the donor cannot supply.
        if (torque*first*a>0) torque = Math.CopySign(Math.Min(Math.Abs(torque),Math.Abs(first*ia/a)),torque);
        if (torque*second*b<0) torque = Math.CopySign(Math.Min(Math.Abs(torque),Math.Abs(second*ib/b)),torque);
        float ta = (float)(-torque*a), tb = (float)(torque*b);
        return float.IsFinite(ta) && float.IsFinite(tb) ? new(ta,tb) : default;
    }
}
