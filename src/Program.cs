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
            // Лёгкое самообновление: скачанный новый exe запускается с --apply-update <pid> "<target exe>",
            // ждёт закрытия старого процесса, заменяет целевой exe и запускает его снова.
            if (UpdateService.TryApplyPendingUpdate(args)) return;
            CrashRecovery.Configure(args);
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
                bool restarted = CrashRecovery.HandleCrash(e.Exception, "UI-поток");
                if (restarted)
                {
                    try { Environment.Exit(0); } catch { }
                    return;
                }
                try
                {
                    string extra = CrashRecovery.SafeModeActive
                        ? "\n\nПрограмма уже в безопасном режиме — автоперезапуск остановлен, чтобы не зацикливаться. Перезапусти её вручную."
                        : "\n\nПодробности записаны в error.log.";
                    MessageBox.Show("Непредвиденная ошибка:\n" + e.Exception.Message + extra, "Dota 2 Помощник",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                CrashRecovery.HandleCrash(ex, "необработанное исключение");
                try { Environment.Exit(1); } catch { }
            };
            Application.Run(new MainForm(demo));
        }
    }
}
