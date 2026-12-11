using System.Globalization;
using System.Text;

namespace Guardian.Core
{
    public enum SourceKind { Live, Mock, Disconnected }

    /// <summary>Panel text. Missing values render as "N/A" / "--", never as a substitute value.</summary>
    public static class StatusFormatter
    {
        /// <summary>Telemetry older than this (client receive time) is treated as a lost bridge link.</summary>
        public const double StaleTelemetrySeconds = 1.0;

        public static SourceKind Kind(Telemetry t, bool bridgeConnected, double telemetryAgeS)
        {
            if (t == null || !bridgeConnected || telemetryAgeS > StaleTelemetrySeconds) return SourceKind.Disconnected;
            switch (t.Source)
            {
                case "V1_COMPAT":
                case "QNX_LIVE_SIM":
                case "QNX_LIVE_PHYSICAL":
                    return SourceKind.Live;
                case "OFFLINE_MOCK":
                    return SourceKind.Mock;
                default:
                    return SourceKind.Disconnected;
            }
        }

        public static string Banner(Telemetry t, bool bridgeConnected, double telemetryAgeS)
        {
            if (!bridgeConnected) return "NO BRIDGE CONNECTION";
            if (t == null) return "WAITING FOR TELEMETRY";
            if (telemetryAgeS > StaleTelemetrySeconds) return "BRIDGE TELEMETRY STALE";
            switch (t.Source)
            {
                case "V1_COMPAT": return "LIVE QNX  (V1_COMPAT)";
                case "QNX_LIVE_SIM": return "LIVE QNX  (SIM PLANT)";
                case "QNX_LIVE_PHYSICAL": return "LIVE QNX  (PHYSICAL)";
                case "OFFLINE_MOCK": return "OFFLINE MOCK - NOT QNX";
                default: return "QNX DISCONNECTED - NO DATA";
            }
        }

        public static string F(double? v, string fmt, string unit = "")
        {
            return v.HasValue ? v.Value.ToString(fmt, CultureInfo.InvariantCulture) + unit : "--";
        }

        public static string Pct(double? v)
        {
            return v.HasValue ? (v.Value * 100.0).ToString("0", CultureInfo.InvariantCulture) + " %" : "--";
        }

        public static string Body(Telemetry t, string lastReply)
        {
            var sb = new StringBuilder();
            if (t == null)
            {
                sb.AppendLine("source      --");
                if (!string.IsNullOrEmpty(lastReply)) sb.AppendLine("bridge      " + lastReply);
                return sb.ToString();
            }
            sb.AppendLine("source      " + t.Source + (t.Session != null ? "  " + t.Session : ""));
            sb.AppendLine("arm_state   " + (t.ArmState ?? "--") + "    fault " + (t.Fault ?? "--"));
            sb.AppendLine("info_age    " + F(t.InfoAgeMs, "0.0", " ms") + "    authority " + Pct(t.Authority));
            sb.AppendLine("target      " + F(t.TargetNorm, "0.000") + "    actual " + F(t.PositionNorm, "0.000") +
                          (t.PositionSource == "LAB_ECHO" ? " (lab echo)" : ""));
            sb.AppendLine("duty req    " + F(t.RequestedDuty, "+0.000;-0.000;0.000") + "    applied " + F(t.AppliedDuty, "+0.000;-0.000;0.000"));
            sb.AppendLine("contact     " + (t.ContactForceN.HasValue ? F(t.ContactForceN, "0.00", " N") : "N/A") +
                          "    model " + F(t.LabModelForce, "0.00"));
            sb.AppendLine("preset      " + (t.FaultPreset ?? "--") + "    link " + F(t.LinkAgeMs, "0", " ms") +
                          (t.SupervisorDown == true ? "    SUPERVISOR DOWN" : ""));
            if (!string.IsNullOrEmpty(lastReply)) sb.AppendLine("bridge      " + lastReply);
            return sb.ToString();
        }
    }
}
