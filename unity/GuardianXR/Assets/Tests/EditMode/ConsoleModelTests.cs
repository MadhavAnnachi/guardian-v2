using System.Collections.Generic;
using Guardian.Core;
using NUnit.Framework;

namespace Guardian.Tests
{
    [TestFixture]
    public class ConsoleModelTests
    {
        private static Telemetry LivePacket()
        {
            return new Telemetry
            {
                Source = "V1_COMPAT",
                Session = "lab",
                OperatorSession = "op-1",
                ArmState = "ARMED",
                Fault = "NONE",
                FaultPreset = "healthy",
                SupervisorDown = false,
                InfoAgeMs = 12.0,
                LinkAgeMs = 4.0,
                Authority = 1.0,
                PositionNorm = 0.5,
                TargetNorm = 0.2,
                LabModelForce = 1.25,
                ContactForceN = null,
                RequestedDuty = 0.12,
                AppliedDuty = 0.10
            };
        }

        [Test]
        public void MockIsSimulationAndSaysNotQnx()
        {
            var t = new Telemetry { Source = "OFFLINE_MOCK", PositionNorm = 0.2, ArmState = "DISARMED" };
            ConsoleState state = ConsoleModel.Build(t, true, 0.1);
            Assert.AreEqual(Tone.Simulation, state.SourceTone);
            StringAssert.Contains("NOT QNX", state.SourceText);
            Assert.AreEqual("SIMULATED TELEMETRY", state.SiteTagText);
            Assert.AreEqual(Tone.Simulation, state.SiteTagTone);
            Assert.IsTrue(state.ShowProbe);
            Assert.IsFalse(state.ShowSiteOverlay);
        }

        [Test]
        public void NullTelemetryAndDisconnectedHideTheProbe()
        {
            ConsoleState missing = ConsoleModel.Build(null, false, 0.0);
            Assert.IsFalse(missing.ShowProbe);
            Assert.IsTrue(missing.ShowSiteOverlay);
            Assert.AreEqual("NO TELEMETRY", missing.SiteTagText);

            ConsoleState dropped = ConsoleModel.Build(LivePacket(), false, 0.1);
            Assert.IsFalse(dropped.ShowProbe);
            Assert.IsTrue(dropped.ShowSiteOverlay);
            StringAssert.Contains("NO LINK", dropped.SourceText);
        }

        [Test]
        public void StaleTelemetryShowsTheOverlay()
        {
            ConsoleState state = ConsoleModel.Build(LivePacket(), true, 1.5);
            Assert.IsTrue(state.ShowSiteOverlay);
            Assert.IsFalse(state.ShowProbe);
            Assert.AreEqual("TELEMETRY STALE", state.SourceText);
            Assert.AreEqual(Tone.Alert, state.SourceTone);
        }

        [Test]
        public void StaleOrDroppedTelemetryIsNotShownAsCurrent()
        {
            ConsoleState[] states = { ConsoleModel.Build(LivePacket(), true, 1.5), ConsoleModel.Build(LivePacket(), false, 0.1) };
            foreach (ConsoleState state in states)
            {
                Assert.AreEqual(ConsoleModel.Missing, state.ArmText);
                Assert.AreEqual(ConsoleModel.Missing, state.InfoAgeText);
                Assert.AreEqual(ConsoleModel.Missing, state.IndentationText);
                Assert.AreEqual(ConsoleModel.Missing, state.TissueLoadText);
                Assert.IsFalse(state.AuthorityFraction.HasValue);
                Assert.IsNull(state.ActivePreset);
            }
        }

        [Test]
        public void LiveSourcesNameThePlant()
        {
            StringAssert.Contains("V1", ConsoleModel.Build(new Telemetry { Source = "V1_COMPAT" }, true, 0.1).SourceText);
            StringAssert.Contains("SIMULATED PLANT", ConsoleModel.Build(new Telemetry { Source = "QNX_LIVE_SIM" }, true, 0.1).SourceText);
            StringAssert.Contains("PHYSICAL RIG", ConsoleModel.Build(new Telemetry { Source = "QNX_LIVE_PHYSICAL" }, true, 0.1).SourceText);
        }

        [Test]
        public void LiveSourcesUseTheLiveTone()
        {
            string[] sources = { "V1_COMPAT", "QNX_LIVE_SIM", "QNX_LIVE_PHYSICAL" };
            for (int i = 0; i < sources.Length; i++)
            {
                var t = new Telemetry { Source = sources[i], PositionNorm = 0.1 };
                ConsoleState state = ConsoleModel.Build(t, true, 0.2);
                Assert.AreEqual(Tone.Live, state.SourceTone, sources[i]);
                Assert.AreEqual("LIVE QNX", state.SiteTagText, sources[i]);
                Assert.IsTrue(state.ShowProbe, sources[i]);
            }
        }

        [Test]
        public void NullFieldsStayDashAndForceSensorIsNotFitted()
        {
            var t = new Telemetry { Source = "V1_COMPAT" };
            ConsoleState state = ConsoleModel.Build(t, true, 0.0);
            Assert.AreEqual(ConsoleModel.Missing, state.ArmText);
            Assert.AreEqual(ConsoleModel.Missing, state.InfoAgeText);
            Assert.AreEqual(ConsoleModel.Missing, state.AuthorityText);
            Assert.IsNull(state.AuthorityFraction);
            Assert.AreEqual(ConsoleModel.Missing, state.LinkAgeText);
            Assert.AreEqual(ConsoleModel.Missing, state.ScenarioText);
            Assert.AreEqual(ConsoleModel.Missing, state.SupervisorText);
            Assert.AreEqual(ConsoleModel.Missing, state.FaultText);
            Assert.AreEqual(ConsoleModel.Missing, state.IndentationText);
            Assert.AreEqual(ConsoleModel.Missing, state.CommandedText);
            Assert.AreEqual(ConsoleModel.Missing, state.TissueLoadText);
            Assert.AreEqual(ConsoleModel.Missing, state.DutyText);
            Assert.AreEqual("Not fitted", state.ForceSensorText);
        }

        [Test]
        public void WaitingForTelemetryIsNotALinkFailure()
        {
            ConsoleState state = ConsoleModel.Build(null, true, 0.0);
            Assert.AreEqual("WAITING FOR TELEMETRY", state.SourceText);
            Assert.AreEqual(Tone.Neutral, state.SourceTone);
            Assert.IsFalse(state.ShowProbe);
            Assert.IsTrue(state.ShowSiteOverlay);
        }

        [Test]
        public void LabModelForceIsLabelledAsAModelAndSensorIsSeparate()
        {
            Telemetry t = LivePacket();
            t.ContactForceN = 0.4;
            ConsoleState state = ConsoleModel.Build(t, true, 0.1);
            Assert.AreEqual("1.25", state.TissueLoadText);
            Assert.AreEqual("0.40 N", state.ForceSensorText);
            StringAssert.Contains("model", ConsoleModel.TissueLoadLabel);
            StringAssert.Contains("lab", ConsoleModel.TissueLoadLabel);
            StringAssert.DoesNotContain("sensor", ConsoleModel.TissueLoadLabel);
            StringAssert.DoesNotContain("sensor", state.TissueLoadText);
            Assert.AreEqual("Force sensor", ConsoleModel.ForceSensorLabel);
        }

        [Test]
        public void ReadoutsUseTelemetryNumbers()
        {
            ConsoleState state = ConsoleModel.Build(LivePacket(), true, 0.1);
            Assert.AreEqual("9.0 mm", state.IndentationText);
            Assert.AreEqual("Above tissue 9.0 mm", state.CommandedText);
            Assert.AreEqual("Nominal", state.ScenarioText);
            Assert.AreEqual("healthy", state.ActivePreset);
            Assert.AreEqual("OK", state.SupervisorText);
            Assert.AreEqual(Tone.Ok, state.SupervisorTone);
            Assert.AreEqual("NONE", state.FaultText);
            Assert.AreEqual(Tone.Neutral, state.FaultTone);
            Assert.AreEqual("op-1", state.SessionText);
            Assert.AreEqual("12.0", state.InfoAgeText);
            Assert.AreEqual("4 ms", state.LinkAgeText);
            Assert.AreEqual("100 %", state.AuthorityText);
            Assert.AreEqual(1.0, state.AuthorityFraction.Value, 1e-12);
            Assert.AreEqual(Tone.Ok, state.AuthorityTone);
            Assert.AreEqual("+0.12 \u2192 +0.10", state.DutyText);
            Assert.AreEqual("ARMED", state.ArmText);
            Assert.AreEqual(Tone.Ok, state.ArmTone);
        }

        [Test]
        public void AuthorityAndFaultTonesFollowTheValue()
        {
            var fading = LivePacket();
            fading.Authority = 0.4;
            fading.ArmState = "FADING";
            fading.Fault = "LINK_DELAY";
            fading.SupervisorDown = true;
            fading.FaultPreset = "delay_200ms";
            ConsoleState mid = ConsoleModel.Build(fading, true, 0.1);
            Assert.AreEqual(Tone.Caution, mid.AuthorityTone);
            Assert.AreEqual(Tone.Caution, mid.ArmTone);
            Assert.AreEqual(Tone.Caution, mid.FaultTone);
            Assert.AreEqual("LINK_DELAY", mid.FaultText);
            Assert.AreEqual("DOWN", mid.SupervisorText);
            Assert.AreEqual(Tone.Alert, mid.SupervisorTone);
            Assert.AreEqual("+200 ms", mid.ScenarioText);

            var zero = LivePacket();
            zero.Authority = 0.0;
            zero.ArmState = "DISARMED";
            zero.FaultPreset = "dropout";
            ConsoleState off = ConsoleModel.Build(zero, true, 0.1);
            Assert.AreEqual(Tone.Alert, off.AuthorityTone);
            Assert.AreEqual(Tone.Alert, off.ArmTone);
            Assert.AreEqual("Dropout", off.ScenarioText);
        }

        [Test]
        public void GeometryAboveAtAndBelowSurface()
        {
            Assert.AreEqual(9.0, ProcedureGeometry.TipAboveSurfaceMm(0.2).Value, 1e-9);
            Assert.AreEqual(0.0, ProcedureGeometry.IndentationMm(0.2).Value, 1e-9);
            Assert.IsFalse(ProcedureGeometry.InContact(0.2).Value);

            Assert.AreEqual(0.0, ProcedureGeometry.TipAboveSurfaceMm(0.35).Value, 1e-9);
            Assert.AreEqual(0.0, ProcedureGeometry.IndentationMm(0.35).Value, 1e-9);
            Assert.IsTrue(ProcedureGeometry.InContact(0.35).Value);

            Assert.AreEqual(-9.0, ProcedureGeometry.TipAboveSurfaceMm(0.5).Value, 1e-9);
            Assert.AreEqual(9.0, ProcedureGeometry.IndentationMm(0.5).Value, 1e-9);
            Assert.IsTrue(ProcedureGeometry.InContact(0.5).Value);
        }

        [Test]
        public void GeometryRejectsNullAndNonFinite()
        {
            Assert.IsNull(ProcedureGeometry.TipAboveSurfaceMm(null));
            Assert.IsNull(ProcedureGeometry.IndentationMm(null));
            Assert.IsNull(ProcedureGeometry.InContact(null));
            Assert.IsNull(ProcedureGeometry.TipAboveSurfaceMm(double.NaN));
            Assert.IsNull(ProcedureGeometry.IndentationMm(double.PositiveInfinity));
            Assert.IsNull(ProcedureGeometry.InContact(double.NegativeInfinity));
        }

        [Test]
        public void LatencyWindowKeepsGapsAndDropsPastCapacity()
        {
            var history = new LatencyHistory(3);
            history.Add(0.0, 10.0);
            history.Add(1.0, null);
            history.Add(2.0, 20.0);
            history.Add(3.0, 30.0);

            var samples = new List<LatencySample>();
            foreach (LatencySample sample in history.Window(3.0, 10.0))
                samples.Add(sample);
            Assert.AreEqual(3, samples.Count);
            Assert.AreEqual(1.0, samples[0].TimeS, 1e-12);
            Assert.IsNull(samples[0].Ms);
            Assert.AreEqual(2.0, samples[1].TimeS, 1e-12);
            Assert.AreEqual(20.0, samples[1].Ms.Value, 1e-12);
            Assert.AreEqual(3.0, samples[2].TimeS, 1e-12);

            var window = new List<LatencySample>();
            foreach (LatencySample sample in history.Window(3.0, 1.0))
                window.Add(sample);
            Assert.AreEqual(2, window.Count);
            Assert.AreEqual(2.0, window[0].TimeS, 1e-12);
            Assert.AreEqual(3.0, window[1].TimeS, 1e-12);
        }
    }
}
