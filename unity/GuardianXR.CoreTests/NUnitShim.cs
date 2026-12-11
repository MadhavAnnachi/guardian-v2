// Minimal NUnit-compatible shim so the Unity EditMode tests (Assets/Tests/EditMode)
// can be compiled and run outside Unity with only csc.exe. Covers the subset used.
using System;
using System.Globalization;

namespace NUnit.Framework
{
    [AttributeUsage(AttributeTargets.Class)] public sealed class TestFixtureAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public sealed class TestAttribute : Attribute { }
    public sealed class AssertionException : Exception { public AssertionException(string m) : base(m) { } }

    public sealed class RangeConstraint { public readonly double Lo, Hi; public RangeConstraint(double lo, double hi) { Lo = lo; Hi = hi; } }
    public static class Is { public static RangeConstraint InRange(double lo, double hi) { return new RangeConstraint(lo, hi); } }

    public static class Assert
    {
        static void Fail(string m, string user) { throw new AssertionException(m + (string.IsNullOrEmpty(user) ? "" : " | " + user)); }
        public static void AreEqual(double expected, double actual, double delta, string msg = null)
        { if (!(Math.Abs(expected - actual) <= delta)) Fail(string.Format(CultureInfo.InvariantCulture, "expected {0} +/- {1} but was {2}", expected, delta, actual), msg); }
        public static void AreEqual(object expected, object actual, string msg = null)
        {
            if (expected is IConvertible && actual is IConvertible && !(expected is string) && !(actual is string) && !(expected is bool))
            {
                if (Convert.ToDecimal(expected, CultureInfo.InvariantCulture) == Convert.ToDecimal(actual, CultureInfo.InvariantCulture)) return;
            }
            else if (Equals(expected, actual)) return;
            Fail("expected <" + expected + "> but was <" + actual + ">", msg);
        }
        public static void IsNull(object o, string msg = null) { if (o != null) Fail("expected null but was <" + o + ">", msg); }
        public static void IsTrue(bool b, string msg = null) { if (!b) Fail("expected true", msg); }
        public static void IsFalse(bool b, string msg = null) { if (b) Fail("expected false", msg); }
        public static void Greater(long a, long b, string msg = null) { if (!(a > b)) Fail(a + " not > " + b, msg); }
        public static void That(int v, RangeConstraint r) { if (v < r.Lo || v > r.Hi) Fail(v + " not in [" + r.Lo + ", " + r.Hi + "]", null); }
        public static T Throws<T>(Action a) where T : Exception
        {
            try { a(); }
            catch (T e) { return e; }
            catch (Exception e) { Fail("expected " + typeof(T).Name + " but got " + e.GetType().Name, null); }
            Fail("expected " + typeof(T).Name + " but nothing was thrown", null);
            return null;
        }
    }

    public static class StringAssert
    {
        public static void Contains(string sub, string s) { if (s == null || s.IndexOf(sub, StringComparison.Ordinal) < 0) throw new AssertionException("'" + s + "' does not contain '" + sub + "'"); }
        public static void DoesNotContain(string sub, string s) { if (s != null && s.IndexOf(sub, StringComparison.Ordinal) >= 0) throw new AssertionException("'" + s + "' contains '" + sub + "'"); }
        public static void StartsWith(string pre, string s) { if (s == null || !s.StartsWith(pre, StringComparison.Ordinal)) throw new AssertionException("'" + s + "' does not start with '" + pre + "'"); }
    }
}
