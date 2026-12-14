using System;

namespace Guardian.Core
{
    public sealed class ShaperConfig
    {
        /// <summary>Hand displacement (m) along the bench axis that spans the full [0, 1] target.</summary>
        public double TravelMeters = 0.30;
        /// <summary>Displacement (m) from the neutral grab pose that is ignored.</summary>
        public double DeadZoneMeters = 0.01;
        /// <summary>Max change of the output target per second (normalized units).</summary>
        public double SlewPerSecond = 1.0;
    }

    public struct ShapedTarget
    {
        public bool Enabled;
        public double Target;
        /// <summary>True on the frame intent became invalid while commanding (tracking lost): send disarm.</summary>
        public bool Invalidated;
    }

    /// <summary>
    /// Turns operator input into a bounded normalized target. Hold-to-command:
    /// while held, displacement from the pose captured at press maps (relative to
    /// the target at press) to [0, 1] with dead zone and slew limit. Release stops
    /// motion requests (target holds, enabled=false). Losing tracking while held
    /// invalidates intent and stays latched until the command input is released.
    /// Desktop input uses <see cref="UpdateAbsolute"/> through the same bounds.
    /// </summary>
    public sealed class TargetShaper
    {
        private readonly ShaperConfig cfg;
        private bool wasHeld;
        private bool latchedInvalid;
        private double neutral;
        private double baseTarget;
        private double output;

        public TargetShaper(ShaperConfig cfg = null, double initialTarget = 0.1)
        {
            this.cfg = cfg ?? new ShaperConfig();
            output = Clamp01(initialTarget);
        }

        /// <summary>Map controller pitch to the shaper input scale: 60 degrees spans 0.30 m.</summary>
        public static double PitchDisplacement(double downwardComponent)
        {
            return Math.Asin(Math.Max(-1.0, Math.Min(1.0, downwardComponent))) * 0.9 / Math.PI;
        }

        public double Current { get { return output; } }

        /// <summary>
        /// Invalidate intent from outside (pause, focus loss, input mode change). Motion stays
        /// disabled until the command input is released, in either input mode.
        /// </summary>
        public void Latch()
        {
            latchedInvalid = true;
            wasHeld = false;
        }
        public bool LatchedInvalid { get { return latchedInvalid; } }

        public ShapedTarget UpdateRelative(bool held, bool tracked, double displacementMeters, double dtSeconds, double? gripCenter = null, double? deadZoneMeters = null)
        {
            var r = new ShapedTarget { Target = output };
            bool valid = tracked && !double.IsNaN(displacementMeters) && !double.IsInfinity(displacementMeters);
            if (!held)
            {
                wasHeld = false;
                latchedInvalid = false;
                return r;
            }
            if (latchedInvalid) return r;
            if (!valid)
            {
                latchedInvalid = true;
                r.Invalidated = wasHeld;
                wasHeld = false;
                return r;
            }
            if (!wasHeld)
            {
                wasHeld = true;
                neutral = displacementMeters;
                // In rig mode the bridge anchors each new grip to measured travel.
                // Recenter the command so both directions remain available after a long move.
                if (gripCenter.HasValue) output = Clamp01(gripCenter.Value);
                baseTarget = output;
            }
            double raw = displacementMeters - neutral;
            double mag = Math.Abs(raw) - (deadZoneMeters ?? cfg.DeadZoneMeters);
            double eff = mag <= 0 ? 0 : Math.Sign(raw) * mag;
            double desired = Clamp01(baseTarget + eff / cfg.TravelMeters);
            output = Slew(output, desired, cfg.SlewPerSecond * Math.Max(0, Math.Min(0.1, dtSeconds)));
            r.Enabled = true;
            r.Target = output;
            return r;
        }

        /// <summary>Desktop slider/keyboard: absolute desired target, same slew and bounds.</summary>
        public ShapedTarget UpdateAbsolute(bool held, double desired, double dtSeconds)
        {
            var r = new ShapedTarget { Target = output };
            wasHeld = false;
            if (!held)
            {
                latchedInvalid = false;
                return r;
            }
            if (latchedInvalid || double.IsNaN(desired) || double.IsInfinity(desired)) return r;
            output = Slew(output, Clamp01(desired), cfg.SlewPerSecond * Math.Max(0, Math.Min(0.1, dtSeconds)));
            r.Enabled = true;
            r.Target = output;
            return r;
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        private static double Slew(double cur, double target, double step)
        {
            double d = target - cur;
            if (Math.Abs(d) <= step) return target;
            return cur + Math.Sign(d) * step;
        }
    }
}
