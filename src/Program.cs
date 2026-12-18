using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            bool demo = false;
            if (args != null)
            {
                foreach (string a in args)
                    if (string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase)) demo = true;
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                try
                {
                    MessageBox.Show("Непредвиденная ошибка:\n" + e.Exception.Message, "Dota 2 Помощник",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                try
                {
                    Exception ex = e.ExceptionObject as Exception;
                    string msg = ex != null ? ex.ToString() : Convert.ToString(e.ExceptionObject);
                    System.IO.File.AppendAllText(System.IO.Path.Combine(AppPaths.Root, "error.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + Environment.NewLine);
                }
                catch { }
            };
            Application.Run(new MainForm(demo));
        }
    }
}
