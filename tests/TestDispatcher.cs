using System;
using System.IO;
using System.Reflection;
using System.Text;
using DotaAssistant;

class TestDispatcher
{
    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        // Служебный режим для автотеста реального перезапуска CrashRecovery: дочерний процесс
        // (этот же exe, запущенный с --after-crash / --safe-mode) пишет флаги в файл-маркер.
        string marker = Environment.GetEnvironmentVariable("DA_CRASH_SELFTEST_MARKER");
        if (!string.IsNullOrEmpty(marker))
        {
            try
            {
                CrashRecovery.Configure(args);
                File.WriteAllText(marker,
                    "safe=" + (CrashRecovery.SafeModeActive ? "1" : "0") +
                    "\nafter=" + (CrashRecovery.RestartedAfterCrash ? "1" : "0") +
                    "\nargs=" + string.Join(" ", args), new UTF8Encoding(false));
            }
            catch { }
            return 0;
        }
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: Net8Tests <TestClassName>");
            return 2;
        }
        Type t = typeof(TestDispatcher).Assembly.GetType(args[0]);
        if (t == null)
        {
            Console.Error.WriteLine("test class not found: " + args[0]);
            return 2;
        }
        MethodInfo m = t.GetMethod("Main", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (m == null)
        {
            Console.Error.WriteLine("Main not found in " + args[0]);
            return 2;
        }
        try
        {
            object[] invokeArgs = m.GetParameters().Length == 0 ? null : new object[] { new string[0] };
            object r = m.Invoke(null, invokeArgs);
            if (r is int) return (int)r;
            return 0;
        }
        catch (TargetInvocationException ex)
        {
            Console.WriteLine("UNHANDLED: " + (ex.InnerException != null ? ex.InnerException.ToString() : ex.ToString()));
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("UNHANDLED: " + ex.ToString());
            return 1;
        }
    }
}
