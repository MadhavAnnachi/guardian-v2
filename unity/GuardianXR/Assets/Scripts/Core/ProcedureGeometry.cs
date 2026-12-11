using System;

namespace Guardian.Core
{
    /// <summary>
    /// Rig geometry for the printed palpation bench. SurfaceNorm matches the v1 lab wall.
    /// TravelSpanMm is the probe travel of norm 0→1 on that rig (a CAD match, not a calibration claim).
    /// Null, NaN and infinity in produce null out. Nothing here is a safety limit.
    /// </summary>
    public static class ProcedureGeometry
    {
        public const double SurfaceNorm = 0.35;
        public const double TravelSpanMm = 60.0;

        /// <summary>Positive when the tip is above the tissue surface.</summary>
        public static double? TipAboveSurfaceMm(double? norm)
        {
            double value;
            if (!Finite(norm, out value)) return null;
            return (SurfaceNorm - value) * TravelSpanMm;
        }

        public static double? IndentationMm(double? norm)
        {
            double value;
            if (!Finite(norm, out value)) return null;
            double depth = (value - SurfaceNorm) * TravelSpanMm;
            return depth > 0.0 ? depth : 0.0;
        }

        public static bool? InContact(double? norm)
        {
            double value;
            if (!Finite(norm, out value)) return null;
            return value >= SurfaceNorm;
        }

        private static bool Finite(double? v, out double value)
        {
            if (v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value))
            {
                value = v.Value;
                return true;
            }
            value = 0.0;
            return false;
        }
    }
}
