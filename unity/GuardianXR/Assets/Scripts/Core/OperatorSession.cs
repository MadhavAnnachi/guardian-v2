using System;

namespace Guardian.Core
{
    /// <summary>
    /// Operator-side session: unique id per app launch, strictly increasing seq,
    /// and the rules for what may be sent. It never emits "arm" on its own:
    /// arm is only produced by an explicit <see cref="RequestArm"/> call.
    /// </summary>
    public sealed class OperatorSession
    {
        public const double TargetRateHz = 50.0;
        private long seq;
        private double sinceTargetS = double.MaxValue;

        public string Id { get; private set; }

        public OperatorSession(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) throw new ArgumentException("id");
            foreach (char c in id)
                if (!(char.IsLetterOrDigit(c) && c < 128) && c != '-' && c != '_' && c != '.')
                    throw new ArgumentException("id must match [A-Za-z0-9_.-]");
            Id = id;
        }

        public static string NewId(Random rng)
        {
            var b = new byte[6];
            rng.NextBytes(b);
            return "op-" + BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        }

        public long LastSeq { get { return seq; } }

        private long Next() { return ++seq; }

        /// <summary>Call every frame; returns a target message when one is due (TargetRateHz), else null.</summary>
        public string TickTarget(ShapedTarget t, double dtSeconds)
        {
            sinceTargetS += dtSeconds;
            if (sinceTargetS < 1.0 / TargetRateHz) return null;
            sinceTargetS = 0;
            return BridgeProtocol.Target(Id, Next(), t.Target, t.Enabled);
        }

        public string RequestArm() { return BridgeProtocol.Simple("arm", Id, Next()); }

        public string RequestDisarm() { return BridgeProtocol.Simple("disarm", Id, Next()); }

        public string SetFaultPreset(string preset) { return BridgeProtocol.SetFaultPreset(Id, Next(), preset); }

        /// <summary>
        /// Tracking loss, app pause/focus loss or quit: stop motion and send a best-effort disarm.
        /// Returns the messages to send, in order.
        /// </summary>
        public string[] Invalidate(double currentTarget)
        {
            sinceTargetS = 0;
            return new[]
            {
                BridgeProtocol.Target(Id, Next(), Math.Max(0, Math.Min(1, currentTarget)), false),
                BridgeProtocol.Simple("disarm", Id, Next()),
            };
        }
    }
}
