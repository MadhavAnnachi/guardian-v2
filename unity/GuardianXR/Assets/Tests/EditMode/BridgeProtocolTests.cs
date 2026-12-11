using Guardian.Core;
using NUnit.Framework;

namespace Guardian.Tests
{
    [TestFixture]
    public class BridgeProtocolTests
    {
        // Golden envelopes, byte-identical to bridge/test/fixtures/envelopes.json "valid".
        [Test]
        public void OutgoingEnvelopesMatchGoldenFixtures()
        {
            Assert.AreEqual("{\"version\":2,\"type\":\"target\",\"session\":\"op-1\",\"seq\":42,\"target_mode\":\"position_norm\",\"target\":0.35,\"enabled\":true}",
                BridgeProtocol.Target("op-1", 42, 0.35, true));
            Assert.AreEqual("{\"version\":2,\"type\":\"target\",\"session\":\"op-1\",\"seq\":43,\"target_mode\":\"position_norm\",\"target\":0,\"enabled\":false}",
                BridgeProtocol.Target("op-1", 43, 0.0, false));
            Assert.AreEqual("{\"version\":2,\"type\":\"arm\",\"session\":\"op-1\",\"seq\":44}", BridgeProtocol.Simple("arm", "op-1", 44));
            Assert.AreEqual("{\"version\":2,\"type\":\"disarm\",\"session\":\"op-1\",\"seq\":45}", BridgeProtocol.Simple("disarm", "op-1", 45));
            Assert.AreEqual("{\"version\":2,\"type\":\"set_fault_preset\",\"session\":\"op-1\",\"seq\":46,\"preset\":\"delay_300ms\"}",
                BridgeProtocol.SetFaultPreset("op-1", 46, "delay_300ms"));
        }

        [Test]
        public void TargetOutsideBoundsOrNonFiniteThrows()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => BridgeProtocol.Target("op-1", 1, 1.0001, true));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => BridgeProtocol.Target("op-1", 1, -0.1, true));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => BridgeProtocol.Target("op-1", 1, double.NaN, true));
            Assert.Throws<System.ArgumentException>(() => BridgeProtocol.SetFaultPreset("op-1", 1, "delay_999ms"));
        }

        [Test]
        public void ParsesLiveTelemetryWithNulls()
        {
            const string json = "{\"version\":2,\"type\":\"telemetry\",\"source\":\"V1_COMPAT\",\"session\":\"qnx-7\",\"seq\":42," +
                "\"position_norm\":0.31,\"position_source\":\"LAB_ECHO\",\"target_norm\":null,\"contact_force_n\":null," +
                "\"lab_model_force\":-0.5,\"requested_duty\":0.25,\"applied_duty\":0.18,\"authority\":0.72,\"info_age_ms\":128," +
                "\"arm_state\":\"FADING\",\"fault\":\"STALE_INFO\",\"supervisor_down\":false,\"link_age_ms\":3.5," +
                "\"fault_preset\":\"delay_100ms\",\"operator_session\":\"op-1\"}";
            Telemetry t; BridgeReply r;
            Assert.AreEqual("telemetry", BridgeProtocol.Classify(json, out t, out r));
            Assert.AreEqual("V1_COMPAT", t.Source);
            Assert.AreEqual(42L, t.Seq);
            Assert.AreEqual(0.31, t.PositionNorm.Value, 1e-12);
            Assert.IsNull(t.ContactForceN);
            Assert.IsNull(t.TargetNorm);
            Assert.AreEqual(0.72, t.Authority.Value, 1e-12);
            Assert.AreEqual("FADING", t.ArmState);
            Assert.AreEqual(false, t.SupervisorDown);
        }

        [Test]
        public void DisconnectedTelemetryKeepsEverythingNull()
        {
            const string json = "{\"version\":2,\"type\":\"telemetry\",\"source\":\"DISCONNECTED\",\"session\":null,\"seq\":null," +
                "\"position_norm\":null,\"arm_state\":null,\"fault\":null,\"authority\":null,\"fault_preset\":\"healthy\"}";
            Telemetry t; BridgeReply r;
            Assert.AreEqual("telemetry", BridgeProtocol.Classify(json, out t, out r));
            Assert.IsNull(t.PositionNorm);
            Assert.IsNull(t.ArmState);
            Assert.IsNull(t.Authority);
        }

        [Test]
        public void RejectsMalformedOrWrongTypes()
        {
            Telemetry t; BridgeReply r;
            Assert.IsNull(BridgeProtocol.Classify("not json", out t, out r));
            Assert.IsNull(BridgeProtocol.Classify("{\"version\":1,\"type\":\"telemetry\",\"source\":\"V1_COMPAT\"}", out t, out r));
            Assert.IsNull(BridgeProtocol.Classify("{\"version\":2,\"type\":\"telemetry\",\"source\":\"LIVE_PROBABLY\"}", out t, out r));
            Assert.IsNull(BridgeProtocol.Classify("{\"version\":2,\"type\":\"telemetry\",\"source\":\"V1_COMPAT\",\"authority\":\"1\"}", out t, out r));
            Assert.IsNull(BridgeProtocol.Classify("{\"version\":2,\"type\":\"telemetry\",\"source\":\"V1_COMPAT\"} trailing", out t, out r));
            Assert.IsNull(BridgeProtocol.Classify("{\"version\":2,\"type\":\"telemetry\",\"source\":\"V1_COMPAT\",\"seq\":1.5}", out t, out r));
            Assert.IsNull(BridgeProtocol.Classify("{\"version\":2,\"type\":5}", out t, out r));
        }

        [Test]
        public void ParsesAckAndError()
        {
            Telemetry t; BridgeReply r;
            Assert.AreEqual("ack", BridgeProtocol.Classify("{\"version\":2,\"type\":\"ack\",\"for\":\"arm\",\"seq\":43,\"ok\":false,\"reason\":\"requested duty not neutral\"}", out t, out r));
            Assert.AreEqual("arm", r.For);
            Assert.IsFalse(r.Ok);
            Assert.AreEqual("error", BridgeProtocol.Classify("{\"version\":2,\"type\":\"error\",\"seq\":null,\"reason\":\"malformed JSON\"}", out t, out r));
            Assert.IsNull(r.Seq);
            Assert.IsFalse(r.Ok);
        }

        [Test]
        public void QuoteEscapes()
        {
            Assert.AreEqual("\"a\\\"b\\\\c\\n\"", MiniJson.Quote("a\"b\\c\n"));
        }
    }
}
