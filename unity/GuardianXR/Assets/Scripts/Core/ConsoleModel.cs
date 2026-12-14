using System.Globalization;

namespace Guardian.Core
{
    public enum Tone
    {
        Neutral,
        Live,
        Simulation,
        Ok,
        Caution,
        Alert,
        Accent
    }

    /// <summary>Everything the console draws. Missing numbers are "—". No value is invented.</summary>
    public sealed class ConsoleState
    {
        public string SourceText;
        public Tone SourceTone;
        public string ArmText;
        public Tone ArmTone;
        public string InfoAgeText;
        public string AuthorityText;
        public double? AuthorityFraction;
        public Tone AuthorityTone;
        public string LinkAgeText;
        public string ScenarioText;
        public string ActivePreset;
        public string SupervisorText;
        public Tone SupervisorTone;
        public string FaultText;
        public Tone FaultTone;
        public string SessionText;
        public string IndentationText;
        public string CommandedText;
        public string TissueLoadText;
        public string ProbePositionText;
        public string DutyText;
        public bool ShowProbe;
        public bool ShowSiteOverlay;
        public string SiteTagText;
        public Tone SiteTagTone;
    }

    public static class ConsoleModel
    {
        public const string Missing = "\u2014";
        public const string TissueLoadLabel = "Estimated tissue load";
        public const string ProbePositionLabel = "Probe position";

        public static ConsoleState Build(Telemetry t, bool connected, double ageS)
        {
            SourceKind kind = StatusFormatter.Kind(t, connected, ageS);
            var state = new ConsoleState();
            ApplySource(state, t, connected, ageS, kind);
            state.ShowProbe = kind != SourceKind.Disconnected;
            state.ShowSiteOverlay = !state.ShowProbe;
            if (!state.ShowProbe)
            {
                state.SiteTagText = "NO TELEMETRY";
                state.SiteTagTone = Tone.Alert;
            }
            else if (kind == SourceKind.Mock)
            {
                state.SiteTagText = "SIMULATED TELEMETRY";
                state.SiteTagTone = Tone.Simulation;
            }
            else
            {
                state.SiteTagText = "LIVE QNX";
                state.SiteTagTone = Tone.Live;
            }

            // Telemetry that is stale or from a dropped link is not shown as current: every value goes to "—".
            if (kind == SourceKind.Disconnected) t = null;
            ApplyArm(state, t);
            state.InfoAgeText = Number(t != null ? t.InfoAgeMs : null, "0.0");
            ApplyAuthority(state, t);
            state.LinkAgeText = WithUnit(t != null ? t.LinkAgeMs : null, "0", " ms");
            state.ActivePreset = t != null ? t.FaultPreset : null;
            string scenario = ScenarioName(state.ActivePreset);
            state.ScenarioText = scenario != null ? scenario : Missing;
            ApplySupervisor(state, t);
            ApplyFault(state, t);
            state.SessionText = SessionOf(t);
            state.IndentationText = DepthText(t != null ? t.PositionNorm : null);
            state.CommandedText = DepthText(t != null ? t.TargetNorm : null);
            state.TissueLoadText = Number(t != null ? t.LabModelForce : null, "0.00");
            state.ProbePositionText = Number(t != null ? t.PositionNorm : null, "0.0%");
            state.DutyText = DutyOf(t);
            return state;
        }

        /// <summary>Human name for a fault preset. Unknown presets return null (the UI shows "—").</summary>
        public static string ScenarioName(string preset)
        {
            if (preset == "healthy") return "Nominal";
            if (preset == "delay_20ms") return "+20 ms";
            if (preset == "delay_50ms") return "+50 ms";
            if (preset == "delay_70ms") return "+70 ms";
            if (preset == "delay_90ms") return "+90 ms";
            if (preset == "delay_120ms") return "+120 ms";
            if (preset == "delay_100ms") return "+100 ms";
            if (preset == "delay_200ms") return "+200 ms";
            if (preset == "delay_300ms") return "+300 ms";
            if (preset == "dropout") return "Dropout";
            return null;
        }

        private static void ApplySource(ConsoleState state, Telemetry t, bool connected, double ageS, SourceKind kind)
        {
            if (!connected)
            {
                state.SourceText = "NO LINK \u00B7 QNX NOT CONNECTED";
                state.SourceTone = Tone.Alert;
                return;
            }
            if (t == null)
            {
                state.SourceText = "WAITING FOR TELEMETRY";
                state.SourceTone = Tone.Neutral;
                return;
            }
            if (ageS > StatusFormatter.StaleTelemetrySeconds)
            {
                state.SourceText = "TELEMETRY STALE";
                state.SourceTone = Tone.Alert;
                return;
            }
            if (kind == SourceKind.Mock)
            {
                state.SourceText = "SIMULATION \u00B7 NOT QNX DATA";
                state.SourceTone = Tone.Simulation;
                return;
            }
            if (kind == SourceKind.Live)
            {
                if (t.Source == "QNX_LIVE_SIM") state.SourceText = "LIVE QNX \u00B7 SIMULATED PLANT";
                else if (t.Source == "QNX_LIVE_PHYSICAL") state.SourceText = "LIVE QNX \u00B7 PHYSICAL RIG";
                else state.SourceText = "LIVE QNX \u00B7 V1";
                state.SourceTone = Tone.Live;
                return;
            }
            state.SourceText = "NO LINK \u00B7 QNX NOT CONNECTED";
            state.SourceTone = Tone.Alert;
        }

        private static void ApplyArm(ConsoleState state, Telemetry t)
        {
            string arm = t != null ? t.ArmState : null;
            if (string.IsNullOrEmpty(arm))
            {
                state.ArmText = Missing;
                state.ArmTone = Tone.Neutral;
                return;
            }
            if (arm == "ARMED") state.ArmTone = Tone.Ok;
            else if (arm == "FADING") state.ArmTone = Tone.Caution;
            else if (arm == "DISARMED") state.ArmTone = Tone.Alert;
            else state.ArmTone = Tone.Neutral;
            state.ArmText = arm;
        }

        private static void ApplyAuthority(ConsoleState state, Telemetry t)
        {
            double value;
            if (t == null || !Finite(t.Authority, out value))
            {
                state.AuthorityText = Missing;
                state.AuthorityFraction = null;
                state.AuthorityTone = Tone.Neutral;
                return;
            }
            state.AuthorityFraction = value;
            state.AuthorityText = (value * 100.0).ToString("0", CultureInfo.InvariantCulture) + " %";
            if (value >= 0.99) state.AuthorityTone = Tone.Ok;
            else if (value > 0.0) state.AuthorityTone = Tone.Caution;
            else state.AuthorityTone = Tone.Alert;
        }

        private static void ApplySupervisor(ConsoleState state, Telemetry t)
        {
            if (t == null || !t.SupervisorDown.HasValue)
            {
                state.SupervisorText = Missing;
                state.SupervisorTone = Tone.Neutral;
                return;
            }
            if (t.SupervisorDown.Value)
            {
                state.SupervisorText = "DOWN";
                state.SupervisorTone = Tone.Alert;
                return;
            }
            state.SupervisorText = "OK";
            state.SupervisorTone = Tone.Ok;
        }

        private static void ApplyFault(ConsoleState state, Telemetry t)
        {
            if (t == null || t.Fault == null)
            {
                state.FaultText = Missing;
                state.FaultTone = Tone.Neutral;
                return;
            }
            if (t.Fault.Length == 0 || string.Compare(t.Fault, "NONE", System.StringComparison.OrdinalIgnoreCase) == 0)
            {
                state.FaultText = "NONE";
                state.FaultTone = Tone.Neutral;
                return;
            }
            state.FaultText = t.Fault;
            state.FaultTone = Tone.Caution;
        }

        private static string SessionOf(Telemetry t)
        {
            if (t == null) return Missing;
            if (!string.IsNullOrEmpty(t.OperatorSession)) return t.OperatorSession;
            if (!string.IsNullOrEmpty(t.Session)) return t.Session;
            return Missing;
        }

        private static string DepthText(double? norm)
        {
            double? above = ProcedureGeometry.TipAboveSurfaceMm(norm);
            if (!above.HasValue) return Missing;
            bool? contact = ProcedureGeometry.InContact(norm);
            if (contact == true)
            {
                double? indent = ProcedureGeometry.IndentationMm(norm);
                if (!indent.HasValue) return Missing;
                return Mm(indent.Value);
            }
            return "Above tissue " + Mm(above.Value);
        }


        private static string DutyOf(Telemetry t)
        {
            if (t == null) return Missing;
            bool req = Finite(t.RequestedDuty, out double _);
            bool applied = Finite(t.AppliedDuty, out double _);
            if (!req && !applied) return Missing;
            return Signed(t.RequestedDuty) + " \u2192 " + Signed(t.AppliedDuty);
        }

        private static string Mm(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture) + " mm";
        }

        private static string Number(double? value, string format)
        {
            double number;
            if (!Finite(value, out number)) return Missing;
            return number.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string WithUnit(double? value, string format, string unit)
        {
            double number;
            if (!Finite(value, out number)) return Missing;
            return number.ToString(format, CultureInfo.InvariantCulture) + unit;
        }

        private static string Signed(double? value)
        {
            double number;
            if (!Finite(value, out number)) return Missing;
            return number.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
        }

        private static bool Finite(double? value, out double number)
        {
            if (value.HasValue && !double.IsNaN(value.Value) && !double.IsInfinity(value.Value))
            {
                number = value.Value;
                return true;
            }
            number = 0.0;
            return false;
        }
    }
}
