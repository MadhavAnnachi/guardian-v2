using System;
using System.Collections.Generic;
using System.Globalization;

namespace Guardian.Core
{
    /// <summary>Telemetry snapshot from the bridge (docs/bridge-protocol.md). Null = unknown; never faked.</summary>
    public sealed class Telemetry
    {
        public string Source;
        public string Session;
        public long? Seq;
        public double? PositionNorm;
        public string PositionSource;
        public double? TargetNorm;
        public double? ContactForceN;
        public double? LabModelForce;
        public double? RequestedDuty;
        public double? AppliedDuty;
        public double? Authority;
        public double? InfoAgeMs;
        public string ArmState;
        public string Fault;
        public bool? SupervisorDown;
        public double? LinkAgeMs;
        public string FaultPreset;
        public string OperatorSession;
    }

    /// <summary>ack / error replies.</summary>
    public sealed class BridgeReply
    {
        public string Type;   // "ack" | "error"
        public string For;    // ack only
        public long? Seq;
        public bool Ok;
        public string Reason;
    }

    public static class BridgeProtocol
    {
        public const int Version = 2;
        public const int DefaultPort = 47471;

        public static readonly string[] Sources = { "QNX_LIVE_SIM", "QNX_LIVE_PHYSICAL", "V1_COMPAT", "OFFLINE_MOCK", "DISCONNECTED" };
        public static readonly string[] FaultPresets = { "healthy", "delay_100ms", "delay_200ms", "delay_300ms", "dropout",
            "delay_20ms", "delay_50ms", "delay_70ms", "delay_90ms", "delay_120ms" };

        // ---------- outgoing ----------

        public static string Target(string session, long seq, double target, bool enabled)
        {
            if (double.IsNaN(target) || double.IsInfinity(target) || target < 0.0 || target > 1.0)
                throw new ArgumentOutOfRangeException("target", "target must be finite and within [0, 1]");
            return "{\"version\":2,\"type\":\"target\",\"session\":" + MiniJson.Quote(session) +
                   ",\"seq\":" + seq.ToString(CultureInfo.InvariantCulture) +
                   ",\"target_mode\":\"position_norm\",\"target\":" + target.ToString("R", CultureInfo.InvariantCulture) +
                   ",\"enabled\":" + (enabled ? "true" : "false") + "}";
        }

        public static string Simple(string type, string session, long seq)
        {
            if (type != "arm" && type != "disarm") throw new ArgumentException("type");
            return "{\"version\":2,\"type\":\"" + type + "\",\"session\":" + MiniJson.Quote(session) +
                   ",\"seq\":" + seq.ToString(CultureInfo.InvariantCulture) + "}";
        }

        public static string SetFaultPreset(string session, long seq, string preset)
        {
            if (Array.IndexOf(FaultPresets, preset) < 0) throw new ArgumentException("unknown preset " + preset);
            return "{\"version\":2,\"type\":\"set_fault_preset\",\"session\":" + MiniJson.Quote(session) +
                   ",\"seq\":" + seq.ToString(CultureInfo.InvariantCulture) + ",\"preset\":" + MiniJson.Quote(preset) + "}";
        }

        // ---------- incoming ----------

        /// <summary>Returns "telemetry", "ack", "error" or null for anything unrecognised/invalid.</summary>
        public static string Classify(string json, out Telemetry telemetry, out BridgeReply reply)
        {
            telemetry = null;
            reply = null;
            Dictionary<string, object> o;
            if (!MiniJson.TryParseObject(json, out o)) return null;
            object v;
            if (!o.TryGetValue("version", out v) || !(v is double) || (double)v != Version) return null;
            try
            {
                string type = Str(o, "type");
                if (type == "telemetry")
                {
                    telemetry = ParseTelemetry(o);
                    return telemetry == null ? null : type;
                }
                if (type == "ack" || type == "error")
                {
                    reply = new BridgeReply
                    {
                        Type = type,
                        For = Str(o, "for"),
                        Seq = Long(o, "seq"),
                        Ok = type == "ack" && Bool(o, "ok") == true,
                        Reason = Str(o, "reason") ?? "",
                    };
                    return type;
                }
            }
            catch (FormatException)
            {
                return null;
            }
            return null;
        }

        private static Telemetry ParseTelemetry(Dictionary<string, object> o)
        {
            string source = Str(o, "source");
            if (source == null || Array.IndexOf(Sources, source) < 0) return null;
            return new Telemetry
            {
                Source = source,
                Session = Str(o, "session"),
                Seq = Long(o, "seq"),
                PositionNorm = Num(o, "position_norm"),
                PositionSource = Str(o, "position_source"),
                TargetNorm = Num(o, "target_norm"),
                ContactForceN = Num(o, "contact_force_n"),
                LabModelForce = Num(o, "lab_model_force"),
                RequestedDuty = Num(o, "requested_duty"),
                AppliedDuty = Num(o, "applied_duty"),
                Authority = Num(o, "authority"),
                InfoAgeMs = Num(o, "info_age_ms"),
                ArmState = Str(o, "arm_state"),
                Fault = Str(o, "fault"),
                SupervisorDown = Bool(o, "supervisor_down"),
                LinkAgeMs = Num(o, "link_age_ms"),
                FaultPreset = Str(o, "fault_preset"),
                OperatorSession = Str(o, "operator_session"),
            };
        }

        /// <summary>Missing or null -> null. Wrong type -> FormatException (whole message rejected).</summary>
        private static double? Num(Dictionary<string, object> o, string k)
        {
            object v;
            if (!o.TryGetValue(k, out v) || v == null) return null;
            if (v is double) return (double)v;
            throw new FormatException(k + " must be a number or null");
        }

        private static long? Long(Dictionary<string, object> o, string k)
        {
            double? d = Num(o, k);
            if (d == null) return null;
            if (d.Value != Math.Floor(d.Value) || Math.Abs(d.Value) > 9007199254740991.0)
                throw new FormatException(k + " must be an integer");
            return (long)d.Value;
        }

        private static string Str(Dictionary<string, object> o, string k)
        {
            object v;
            if (!o.TryGetValue(k, out v) || v == null) return null;
            var s = v as string;
            if (s == null) throw new FormatException(k + " must be a string or null");
            return s;
        }

        private static bool? Bool(Dictionary<string, object> o, string k)
        {
            object v;
            if (!o.TryGetValue(k, out v) || v == null) return null;
            if (v is bool) return (bool)v;
            throw new FormatException(k + " must be a boolean or null");
        }
    }
}
