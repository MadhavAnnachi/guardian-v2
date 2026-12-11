using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

public static class Runner
{
    public static int Main()
    {
        int pass = 0, fail = 0;
        foreach (var type in Assembly.GetExecutingAssembly().GetTypes().Where(t => t.GetCustomAttribute<TestFixtureAttribute>() != null).OrderBy(t => t.FullName))
            foreach (var m in type.GetMethods().Where(m => m.GetCustomAttribute<TestAttribute>() != null).OrderBy(m => m.Name))
            {
                try { m.Invoke(Activator.CreateInstance(type), null); pass++; Console.WriteLine("ok   " + type.Name + "." + m.Name); }
                catch (TargetInvocationException e) { fail++; Console.WriteLine("FAIL " + type.Name + "." + m.Name + ": " + e.InnerException.Message); }
            }
        Console.WriteLine("pass " + pass + " fail " + fail);
        return fail == 0 ? 0 : 1;
    }
}
