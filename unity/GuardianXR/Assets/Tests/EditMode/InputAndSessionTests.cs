using Guardian.Core;
using NUnit.Framework;

namespace Guardian.Tests
{
    [TestFixture]
    public class InputAndSessionTests
    {
        private const double Dt = 1.0 / 72.0;

        [Test]
        public void PhysicalGripRecentersAfterAnInputLimit()
        {
            var shaper = new TargetShaper(new ShaperConfig { SlewPerSecond = 100 });
            shaper.UpdateRelative(true, true, 0, Dt, 0.5);
            Assert.AreEqual(1.0, shaper.UpdateRelative(true, true, 0.3, Dt, 0.5).Target, 1e-9);
            shaper.UpdateRelative(false, true, 0.3, Dt, 0.5);

            Assert.AreEqual(0.5, shaper.UpdateRelative(true, true, 0.3, Dt, 0.5).Target, 1e-9);
            Assert.Greater(shaper.UpdateRelative(true, true, 0.35, Dt, 0.5).Target, 0.5);
            Assert.Less(shaper.UpdateRelative(true, true, 0.25, Dt, 0.5).Target, 0.5);
        }

        [Test]
        public void PhysicalGripAcceptsSmallTrackedMoves()
        {
            var shaper = new TargetShaper(new ShaperConfig { SlewPerSecond = 100 });
            shaper.UpdateRelative(true, true, 0, Dt, 0.5, 0.0025);
            Assert.AreEqual(0.5, shaper.UpdateRelative(true, true, 0.002, Dt, 0.5, 0.0025).Target, 1e-9);
            Assert.Greater(shaper.UpdateRelative(true, true, 0.004, Dt, 0.5, 0.0025).Target, 0.5);
        }

        [Test]
        public void PhysicalPitchIsRelativeToTheGripAngle()
        {
            var shaper = new TargetShaper(new ShaperConfig { SlewPerSecond = 100 });
            double startingPitch = TargetShaper.PitchDisplacement(-0.25);
            Assert.AreEqual(0.5, shaper.UpdateRelative(true, true, startingPitch, Dt, 0.5).Target, 1e-9);
            Assert.Greater(shaper.UpdateRelative(true, true, TargetShaper.PitchDisplacement(0), Dt, 0.5).Target, 0.5);
            Assert.Less(shaper.UpdateRelative(true, true, TargetShaper.PitchDisplacement(-0.5), Dt, 0.5).Target, 0.5);
        }

        private static ShapedTarget Hold(TargetShaper s, double disp, int frames, bool tracked = true)
        {
            ShapedTarget r = default(ShapedTarget);
            for (int i = 0; i < frames; i++) r = s.UpdateRelative(true, tracked, disp, Dt);
            return r;
        }

        [Test]
        public void ReleasedInputNeverEnables()
        {
            var s = new TargetShaper();
            var r = s.UpdateRelative(false, true, 0.2, Dt);
            Assert.IsFalse(r.Enabled);
            Assert.AreEqual(0.1, r.Target, 1e-12);
        }

        [Test]
        public void DeadZoneIgnoresSmallDisplacement()
        {
            var s = new TargetShaper();
            Hold(s, 0.50, 1);            // grab: neutral = 0.50 m
            var r = Hold(s, 0.509, 200); // 9 mm < 10 mm dead zone
            Assert.IsTrue(r.Enabled);
            Assert.AreEqual(0.1, r.Target, 1e-12);
        }

        [Test]
        public void DisplacementMapsRelativeAndIsBounded()
        {
            var s = new TargetShaper(new ShaperConfig { TravelMeters = 0.30, DeadZoneMeters = 0.01, SlewPerSecond = 1.0 });
            Hold(s, 0.0, 1);
            var r = Hold(s, 0.13, 400); // (0.13-0.01)/0.30 = 0.4 -> 0.1 + 0.4
            Assert.AreEqual(0.5, r.Target, 1e-9);
            r = Hold(s, 5.0, 400);      // far beyond travel -> clamped
            Assert.AreEqual(1.0, r.Target, 1e-12);
            r = Hold(s, -5.0, 400);
            Assert.AreEqual(0.0, r.Target, 1e-12);
        }

        [Test]
        public void SlewLimitsChangePerFrame()
        {
            var s = new TargetShaper(new ShaperConfig { SlewPerSecond = 1.0 });
            Hold(s, 0.0, 1);
            var r = s.UpdateRelative(true, true, 1.0, 0.05);
            Assert.AreEqual(0.15, r.Target, 1e-9); // 0.1 + 1.0/s * 0.05 s
            r = s.UpdateRelative(true, true, 1.0, 5.0); // dt capped at 0.1 s
            Assert.AreEqual(0.25, r.Target, 1e-9);
        }

        [Test]
        public void ReleaseHoldsTargetAndRegrabIsRelative()
        {
            var s = new TargetShaper(new ShaperConfig { SlewPerSecond = 100 });
            Hold(s, 0.0, 1);
            Hold(s, 0.13, 10);
            var released = s.UpdateRelative(false, true, 0.13, Dt);
            Assert.IsFalse(released.Enabled);
            Assert.AreEqual(0.5, released.Target, 1e-9);
            // grab again somewhere else: no jump
            var r = Hold(s, -0.40, 5);
            Assert.AreEqual(0.5, r.Target, 1e-9);
        }

        [Test]
        public void TrackingLossInvalidatesAndLatchesUntilRelease()
        {
            var s = new TargetShaper();
            Hold(s, 0.0, 5);
            var lost = s.UpdateRelative(true, false, 0.0, Dt);
            Assert.IsTrue(lost.Invalidated);
            Assert.IsFalse(lost.Enabled);
            var back = Hold(s, 0.2, 10, tracked: true); // tracking returns, still held
            Assert.IsFalse(back.Enabled, "must not resume without release");
            Assert.IsFalse(back.Invalidated, "invalidation reported once");
            s.UpdateRelative(false, true, 0.2, Dt);
            Assert.IsTrue(Hold(s, 0.2, 2).Enabled);
        }

        [Test]
        public void NonFiniteDisplacementTreatedAsTrackingLoss()
        {
            var s = new TargetShaper();
            Hold(s, 0.0, 2);
            Assert.IsTrue(s.UpdateRelative(true, true, double.NaN, Dt).Invalidated);
        }

        [Test]
        public void DesktopAbsoluteUsesSameBounds()
        {
            var s = new TargetShaper(new ShaperConfig { SlewPerSecond = 1.0 });
            Assert.IsFalse(s.UpdateAbsolute(false, 0.9, Dt).Enabled);
            ShapedTarget r = default(ShapedTarget);
            for (int i = 0; i < 200; i++) r = s.UpdateAbsolute(true, 7.0, Dt);
            Assert.AreEqual(1.0, r.Target, 1e-12);
            Assert.IsFalse(s.UpdateAbsolute(true, double.PositiveInfinity, Dt).Enabled);
        }

        [Test]
        public void SessionSeqStrictlyIncreasesAndNeverAutoArms()
        {
            var sess = new OperatorSession("op-test");
            var t = new ShapedTarget { Enabled = true, Target = 0.2 };
            int sent = 0;
            long last = 0;
            for (int i = 0; i < 300; i++)
            {
                string m = sess.TickTarget(t, Dt);
                if (m == null) continue;
                sent++;
                StringAssert.DoesNotContain("\"type\":\"arm\"", m);
                Assert.Greater(sess.LastSeq, last);
                last = sess.LastSeq;
            }
            // 300 frames at 72 Hz ~ 4.17 s; 50 Hz cap -> between ~170 and ~210 messages
            Assert.That(sent, Is.InRange(140, 210));
        }

        [Test]
        public void InvalidateSendsStopThenDisarm()
        {
            var sess = new OperatorSession("op-test");
            string[] msgs = sess.Invalidate(0.4);
            Assert.AreEqual(2, msgs.Length);
            StringAssert.Contains("\"enabled\":false", msgs[0]);
            StringAssert.Contains("\"type\":\"disarm\"", msgs[1]);
            StringAssert.Contains("\"seq\":2", msgs[1]);
        }

        [Test]
        public void SessionIdValidated()
        {
            Assert.Throws<System.ArgumentException>(() => new OperatorSession("op 1"));
            Assert.Throws<System.ArgumentException>(() => new OperatorSession(""));
            StringAssert.StartsWith("op-", OperatorSession.NewId(new System.Random(1)));
        }

        [Test]
        public void ExternalLatchBlocksBothInputModesUntilRelease()
        {
            var sh = new TargetShaper(null, 0.5);
            Assert.IsTrue(sh.UpdateRelative(true, true, 0.0, 0.02).Enabled);
            sh.Latch();  // pause / focus loss / input mode change
            Assert.IsFalse(sh.UpdateRelative(true, true, 0.0, 0.02).Enabled, "grip still held after latch");
            Assert.IsFalse(sh.UpdateAbsolute(true, 0.9, 0.02).Enabled, "Space still held after latch");
            Assert.IsFalse(sh.UpdateRelative(true, true, 0.1, 0.02).Enabled, "desktop frame must not clear the XR latch");
            Assert.IsFalse(sh.UpdateAbsolute(false, 0.9, 0.02).Enabled);
            Assert.IsTrue(sh.UpdateAbsolute(true, 0.9, 0.02).Enabled, "fresh press after release");
            sh.Latch();
            Assert.IsFalse(sh.UpdateRelative(false, true, 0.0, 0.02).Enabled);
            Assert.IsTrue(sh.UpdateRelative(true, true, 0.0, 0.02).Enabled, "fresh grip after release");
        }

        [Test]
        public void PanelDistinguishesSourcesAndLabelsEstimatedLoad()
        {
            var live = new Telemetry { Source = "V1_COMPAT", ArmState = "ARMED", Fault = "NONE", ContactForceN = null, AppliedDuty = 0.5 };
            Assert.AreEqual(SourceKind.Live, StatusFormatter.Kind(live, true, 0.1));
            Assert.AreEqual(SourceKind.Disconnected, StatusFormatter.Kind(live, true, 2.0), "stale telemetry is not live");
            Assert.AreEqual(SourceKind.Disconnected, StatusFormatter.Kind(live, false, 0.1));
            Assert.AreEqual(SourceKind.Mock, StatusFormatter.Kind(new Telemetry { Source = "OFFLINE_MOCK" }, true, 0.1));
            StringAssert.Contains("NOT QNX", StatusFormatter.Banner(new Telemetry { Source = "OFFLINE_MOCK" }, true, 0.1));
            string body = StatusFormatter.Body(live, null);
            StringAssert.Contains("estimated tissue load", body);
            StringAssert.DoesNotContain("0.50 N", body);
        }
    }
}
