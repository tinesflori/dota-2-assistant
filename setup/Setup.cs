using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using DotaAssistant;

namespace DotaAssistantSetup
{
    /// <summary>
    /// Единый установщик «скачал один файл — всё работает»:
    /// распаковывает программу, создаёт ярлык, настраивает связь с Dota 2 (GSI),
    /// при желании сам ставит бесплатный ИИ (Ollama + gemma3:4b) и запускает программу.
    /// </summary>
    class SetupForm : Form
    {
        private readonly string _targetDir;
        private readonly bool _noShortcut;
        private readonly bool _noLaunch;
        private readonly bool _noAi;
        private readonly bool _auto;
        private readonly bool _autoClose;
        private readonly string _logFile;
        private readonly int _waitPid;

        private CheckBox chkAi;
        private CheckBox chkShortcut;
        private Button btnInstall;
        private ProgressBar bar;
        private Label lblStatus;
        private TextBox txtLog;
        private bool _installing = false;
        private bool _done = false;

        [STAThread]
        static void Main(string[] args)
        {
            string dir = null;
            string logFile = null;
            bool noShortcut = false, noLaunch = false, noAi = false, auto = false, autoClose = false;
            int waitPid = 0;
            foreach (string a in args)
            {
                if (a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase)) dir = a.Substring(5).Trim('"');
                else if (a.StartsWith("/log=", StringComparison.OrdinalIgnoreCase)) logFile = a.Substring(5).Trim('"');
                else if (a.StartsWith("/waitpid=", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(a.Substring(9).Trim('"'), out waitPid);
                }
                else if (a.Equals("/noshortcut", StringComparison.OrdinalIgnoreCase)) noShortcut = true;
                else if (a.Equals("/nolaunch", StringComparison.OrdinalIgnoreCase)) noLaunch = true;
                else if (a.Equals("/noai", StringComparison.OrdinalIgnoreCase)) noAi = true;
                else if (a.Equals("/auto", StringComparison.OrdinalIgnoreCase)) auto = true;
                else if (a.Equals("/autoclose", StringComparison.OrdinalIgnoreCase)) autoClose = true;
            }
            if (string.IsNullOrEmpty(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DotaAssistant");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(dir, noShortcut, noLaunch, noAi, auto, autoClose, logFile, waitPid));
        }

        public SetupForm(string targetDir, bool noShortcut, bool noLaunch, bool noAi, bool auto, bool autoClose, string logFile, int waitPid)
        {
            _targetDir = targetDir;
            _noShortcut = noShortcut;
            _noLaunch = noLaunch;
            _noAi = noAi;
            _auto = auto;
            _autoClose = autoClose;
            _logFile = logFile;
            _waitPid = waitPid;

            Text = "Установка Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 500);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(16, 14, 16, 12);
            t.ColumnCount = 1;
            t.RowCount = 8;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 34, 64);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Text = "Dota 2 Помощник — бесплатная установка";

            Label info = new Label();
            info.Dock = DockStyle.Fill;
            info.ForeColor = Color.FromArgb(70, 80, 100);
            info.Text = "Один раз нажми «Установить» — и всё готово: программа, ярлык на рабочем столе, связь с Dota 2 (GSI) и бесплатный локальный ИИ. Платить и регистрироваться не нужно.";

            Label lDir = new Label();
            lDir.Dock = DockStyle.Fill;
            lDir.ForeColor = Color.FromArgb(45, 55, 80);
            lDir.TextAlign = ContentAlignment.MiddleLeft;
            lDir.Text = "Папка установки: " + _targetDir;

            chkAi = new CheckBox();
            chkAi.Dock = DockStyle.Fill;
            chkAi.Text = "Установить бесплатный ИИ: Ollama + gemma3:4b (~5.5 ГБ, скачивается один раз, интернет нужен)";
            chkAi.Checked = true;
            chkAi.Font = new Font("Segoe UI", 9f);

            chkShortcut = new CheckBox();
            chkShortcut.Dock = DockStyle.Fill;
            chkShortcut.Text = "Создать ярлык «Dota 2 Помощник» на рабочем столе";
            chkShortcut.Checked = true;
            chkShortcut.Font = new Font("Segoe UI", 9f);

            bar = new ProgressBar();
            bar.Dock = DockStyle.Fill;
            bar.Minimum = 0;
            bar.Maximum = 100;

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblStatus.ForeColor = Color.FromArgb(45, 60, 100);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Text = "Нажми «Установить», чтобы начать.";

            txtLog = new TextBox();
            txtLog.Dock = DockStyle.Fill;
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.White;
            txtLog.Font = new Font("Consolas", 9f);

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.FlowDirection = FlowDirection.RightToLeft;
            flp.Padding = new Padding(0, 4, 0, 0);
            btnInstall = new Button();
            btnInstall.Text = "Установить";
            btnInstall.Width = 150;
            btnInstall.Height = 34;
            btnInstall.BackColor = Color.FromArgb(46, 160, 67);
            btnInstall.ForeColor = Color.White;
            btnInstall.FlatStyle = FlatStyle.Flat;
            btnInstall.FlatAppearance.BorderSize = 0;
            btnInstall.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnInstall.Click += delegate
            {
                if (_done) { Close(); return; }
                if (!_installing) StartInstall();
            };
            flp.Controls.Add(btnInstall);

            t.Controls.Add(title, 0, 0);
            t.Controls.Add(info, 0, 1);
            t.Controls.Add(lDir, 0, 2);
            t.Controls.Add(chkAi, 0, 3);
            t.Controls.Add(chkShortcut, 0, 4);
            t.Controls.Add(bar, 0, 5);
            t.Controls.Add(lblStatus, 0, 6);
            t.Controls.Add(txtLog, 0, 7);
            t.Controls.Add(flp, 0, 8);
            t.RowCount = 9;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            Controls.Add(t);

            if (_noAi) { chkAi.Checked = false; chkAi.Enabled = false; chkAi.Text = "Бесплатный ИИ не выбран (параметр /noai)"; }
            if (_noShortcut) { chkShortcut.Checked = false; chkShortcut.Enabled = false; }
            Load += delegate
            {
                AppendLog("Установщик Dota 2 Помощник запущен.");
                AppendLog("Папка установки: " + _targetDir);
                if (_auto)
                {
                    if (_waitPid > 0)
                    {
                        // Режим обновления из программы: ждём, пока старая версия закроется и освободит файлы.
                        UiStatus("Ожидание закрытия программы...");
                        AppendLog("Режим обновления: ждём закрытия программы (PID " + _waitPid + ")...");
                        int wp = _waitPid;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                Process old = Process.GetProcessById(wp);
                                old.WaitForExit(20000);
                            }
                            catch { }
                            try
                            {
                                BeginInvoke((MethodInvoker)delegate
                                {
                                    if (!_installing && !_done) StartInstall();
                                });
                            }
                            catch { }
                        });
                    }
                    else StartInstall();
                }
            };
        }

        private void StartInstall()
        {
            _installing = true;
            btnInstall.Enabled = false;
            chkAi.Enabled = false;
            chkShortcut.Enabled = false;
            bool wantAi = chkAi.Checked;
            bool wantShortcut = chkShortcut.Checked;
            ThreadPool.QueueUserWorkItem(delegate { InstallWorker(wantAi, wantShortcut); });
        }

        private void InstallWorker(bool wantAi, bool wantShortcut)
        {
            string error = "";
            bool ok = false;
            try
            {
                Directory.CreateDirectory(_targetDir);

                // 1) Распаковка программы из встроенного архива
                UiStatus("Распаковка файлов программы...");
                int total = 0, current = 0;
                Assembly asm = Assembly.GetExecutingAssembly();
                string resName = null;
                foreach (string n in asm.GetManifestResourceNames())
                    if (n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase)) { resName = n; break; }
                if (resName == null) throw new Exception("В установщике не найден архив программы.");
                List<string> failedFiles = new List<string>();
                using (Stream s = asm.GetManifestResourceStream(resName))
                using (ZipArchive zip = new ZipArchive(s, ZipArchiveMode.Read))
                {
                    total = zip.Entries.Count;
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        string dest = Path.Combine(_targetDir, rel);
                        if (entry.Name.Length == 0)
                        {
                            Directory.CreateDirectory(dest);
                        }
                        else
                        {
                            try
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                                using (Stream es = entry.Open())
                                using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                                {
                                    byte[] buf = new byte[65536];
                                    int n;
                                    while ((n = es.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                                }
                            }
                            catch (Exception ex)
                            {
                                failedFiles.Add(rel + " (" + ex.Message + ")");
                            }
                        }
                        current++;
                        UiProgress(current * 50 / Math.Max(1, total));
                    }
                }
                UiLog("Файлы распакованы: " + (total - failedFiles.Count) + " из " + total + ".");
                foreach (string f in failedFiles) UiLog("  ! не удалось записать: " + f + " (возможно, файл занят запущенной программой)");
                UiProgress(52);
                string exePath = Path.Combine(_targetDir, "DotaAssistant.exe");
                if (!File.Exists(exePath)) throw new Exception("После распаковки не найден DotaAssistant.exe.");

                // 2) Ярлык на рабочем столе
                if (wantShortcut)
                {
                    try
                    {
                        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                        string lnkPath = Path.Combine(desktop, "Dota 2 Помощник.lnk");
                        Type wsh = Type.GetTypeFromProgID("WScript.Shell");
                        object shell = Activator.CreateInstance(wsh);
                        object lnk = wsh.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                        Type lt = lnk.GetType();
                        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exePath });
                        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { _targetDir });
                        string ico = Path.Combine(_targetDir, "app.ico");
                        if (File.Exists(ico)) lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { ico + ",0" });
                        lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Dota 2 Помощник — ошибки, билд, тайминги, советы" });
                        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                        UiLog("Ярлык создан на рабочем столе: «Dota 2 Помощник».");
                    }
                    catch (Exception ex) { UiLog("Не удалось создать ярлык: " + ex.Message); }
                }

                // 3) Связь с Dota 2 (GSI) — автоматически находим папку игры и кладём конфиг
                try
                {
                    string dota = FindDotaPath();
                    if (dota.Length > 0)
                    {
                        string cfgDir = Path.Combine(dota, "game", "dota", "cfg", "gamestate_integration");
                        Directory.CreateDirectory(cfgDir);
                        string cfgFile = Path.Combine(cfgDir, "gamestate_integration_dotaassistant.cfg");
                        File.WriteAllText(cfgFile, BuildGsiConfig(59231), new UTF8Encoding(false));
                        UiLog("Связь с Dota 2 настроена: " + cfgFile);
                        bool running = false;
                        try { running = Process.GetProcessesByName("dota2").Length > 0; } catch { }
                        if (running) UiLog("  Dota 2 сейчас запущена — после установки полностью перезапусти игру, чтобы программа видела героя и предметы.");
                        else UiLog("  При следующем запуске Dota 2 связь заработает сама.");
                    }
                    else
                    {
                        UiLog("Папка Dota 2 не найдена (игра ещё не установлена?). При первом запуске программы нажми «Подключить Dota 2 (GSI)» на вкладке «Герой и билд».");
                    }
                }
                catch (Exception ex) { UiLog("Не удалось настроить GSI автоматически: " + ex.Message + " (это можно сделать в программе кнопкой «Подключить Dota 2 (GSI)»)."); }
                UiProgress(56);

                // 4) Бесплатный локальный ИИ (Ollama + модель)
                if (wantAi && !_noAi)
                {
                    UiLog("");
                    UiLog("--- Установка бесплатного ИИ (Ollama + " + OllamaInstaller.DefaultModel + ") ---");
                    UiStatus("Установка бесплатного ИИ...");
                    string aiErr;
                    bool aiOk = false;
                    try
                    {
                        aiOk = OllamaInstaller.InstallAll(OllamaInstaller.DefaultModel,
                            delegate(string msg) { UiLog(msg); },
                            delegate(int p) { UiProgress(56 + p * 40 / 100); },
                            out aiErr);
                    }
                    catch (Exception ex) { aiErr = ex.Message; }
                    if (!aiOk)
                    {
                        UiLog("ИИ не установлен: " + aiErr);
                        UiLog("Это не страшно: программа всё равно работает (советы без ИИ, билд, тайминги, ошибки, диагностика, матчи). Установить ИИ можно позже кнопкой «⬇ Установить бесплатный ИИ» в программе.");
                    }
                }
                else
                {
                    UiLog("Бесплатный ИИ не выбран — при желании его можно установить позже кнопкой «⬇ Установить бесплатный ИИ» на вкладке «Что делать?».");
                }
                // 4.5) Русские голоса для озвучки событий (Piper + Ирина, Денис, Дмитрий, Руслан) — уже внутри установщика, бесплатно, офлайн
                try
                {
                    string piperExe = Path.Combine(_targetDir, "tools", "piper", "piper.exe");
                    if (!File.Exists(piperExe))
                    {
                        UiLog("");
                        UiLog("--- Русский голос для голосовых подсказок (Piper + Irina, ~37 МБ) ---");
                        string vErr;
                        bool vOk = DownloadVoicePack(_targetDir,
                            delegate(string msg) { UiLog(msg); },
                            delegate(int p) { UiProgress(96 + p * 2 / 100); },
                            out vErr);
                        if (!vOk) UiLog("Голос не установлен: " + vErr + " (не страшно: если в Windows есть русский голос, программа использует его; иначе голос можно скачать позже в настройках).");
                    }
                }
                catch (Exception ex) { UiLog("Голос не установлен: " + ex.Message); }
                UiProgress(98);

                // 5) Запуск программы
                if (!_noLaunch)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(exePath);
                        psi.WorkingDirectory = _targetDir;
                        Process.Start(psi);
                        UiLog("Программа запущена.");
                    }
                    catch (Exception ex) { UiLog("Не удалось запустить программу автоматически: " + ex.Message); }
                }
                ok = true;
                UiProgress(100);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                UiLog("ОШИБКА УСТАНОВКИ: " + ex.Message);
            }
            UiFinish(ok, error);
        }

        /// <summary>Скачивает голосовой пак (Piper + русская модель) из релиза и распаковывает в targetDir\tools.</summary>
        private static bool DownloadVoicePack(string targetDir, Action<string> log, Action<int> progress, out string error)
        {
            error = "";
            string url = "https://github.com/tinesflori/dota-2-assistant/releases/latest/download/DotaAssistant_voice_ru.zip";
            string tmpZip = Path.Combine(Path.GetTempPath(), "DotaAssistant_voice_ru_setup.zip");
            try
            {
                if (log != null) log("Скачиваю голосовой пак (~37 МБ, бесплатно, с GitHub)...");
                if (progress != null) progress(0);
                Exception dlError = null;
                using (WebClient wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant-Setup";
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e) { if (progress != null) progress(e.ProgressPercentage); };
                    wc.DownloadFileCompleted += delegate(object s, AsyncCompletedEventArgs e) { if (e.Error != null) dlError = e.Error; };
                    wc.DownloadFileAsync(new Uri(url), tmpZip);
                    while (wc.IsBusy) Thread.Sleep(120);
                }
                if (dlError != null) throw dlError;
            }
            catch (Exception ex)
            {
                error = "Не удалось скачать голосовой пак: " + ex.Message;
                return false;
            }
            try
            {
                if (log != null) log("Распаковываю голосовой пак...");
                string toolsDir = Path.Combine(targetDir, "tools");
                Directory.CreateDirectory(toolsDir);
                using (ZipArchive zip = ZipFile.OpenRead(tmpZip))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        string dest = Path.Combine(toolsDir, rel);
                        if (entry.Name.Length == 0) { Directory.CreateDirectory(dest); continue; }
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            using (Stream es = entry.Open())
                            using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                byte[] buf = new byte[65536];
                                int n;
                                while ((n = es.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                            }
                        }
                        catch { }
                    }
                }
                if (progress != null) progress(100);
                if (log != null) log("Русский голос установлен (Piper + ru_RU-irina-medium).");
                return true;
            }
            catch (Exception ex)
            {
                error = "Не удалось распаковать голосовой пак: " + ex.Message;
                return false;
            }
            finally
            {
                try { File.Delete(tmpZip); } catch { }
            }
        }

        private void UiLog(string msg)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { AppendLog(msg); });
            }
            catch { }
        }

        private void UiProgress(int p)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { bar.Value = Math.Max(0, Math.Min(100, p)); });
            }
            catch { }
        }

        private void UiStatus(string text)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { lblStatus.Text = text; });
            }
            catch { }
        }

        private void UiFinish(bool ok, string error)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    _installing = false;
                    _done = true;
                    btnInstall.Enabled = true;
                    btnInstall.Text = "Закрыть";
                    btnInstall.BackColor = Color.FromArgb(45, 110, 190);
                    if (ok)
                    {
                        bar.Value = 100;
                        lblStatus.Text = "Готово! Установка завершена — можно играть.";
                        lblStatus.ForeColor = Color.FromArgb(30, 110, 50);
                        AppendLog("=== Установка завершена успешно ===");
                    }
                    else
                    {
                        lblStatus.Text = "Ошибка установки: " + error;
                        lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
                    }
                    if (_autoClose) Close();
                });
            }
            catch { }
        }

        private void AppendLog(string msg)
        {
            if (IsDisposed) return;
            if (txtLog.TextLength > 30000) txtLog.Clear();
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
            if (!string.IsNullOrEmpty(_logFile))
            {
                try { File.AppendAllText(_logFile, "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n", new UTF8Encoding(false)); } catch { }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        // ----- поиск Dota 2 и конфиг GSI (копия логики программы, чтобы установщик был автономным) -----

        private static string FindDotaPath()
        {
            string steam = null;
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (k != null)
                    {
                        string p = k.GetValue("SteamPath") as string;
                        if (!string.IsNullOrEmpty(p))
                        {
                            p = p.Replace('/', '\\');
                            if (Directory.Exists(p)) steam = p;
                        }
                    }
                }
            }
            catch { }
            List<string> libs = new List<string>();
            if (steam != null)
            {
                libs.Add(steam);
                try
                {
                    string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                    if (File.Exists(vdf))
                    {
                        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        {
                            string p = m.Groups[1].Value.Replace("\\\\", "\\");
                            if (Directory.Exists(p) && !libs.Contains(p)) libs.Add(p);
                        }
                    }
                }
                catch { }
            }
            string cands2 = @"C:\Program Files (x86)\Steam;C:\Program Files\Steam";
            foreach (string c in cands2.Split(';'))
                if (File.Exists(Path.Combine(c, "steam.exe")) && !libs.Contains(c)) libs.Add(c);
            foreach (string lib in libs)
            {
                try
                {
                    string root = Path.Combine(lib, "steamapps", "common", "dota 2 beta");
                    if (Directory.Exists(root)) return root;
                }
                catch { }
            }
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string root = Path.Combine(d.RootDirectory.FullName, "SteamLibrary", "steamapps", "common", "dota 2 beta");
                    if (Directory.Exists(root)) return root;
                }
            }
            catch { }
            return "";
        }

        private static string BuildGsiConfig(int port)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("\"Dota 2 Integration Configuration\"");
            sb.AppendLine("{");
            sb.AppendLine("    \"uri\"       \"http://127.0.0.1:" + port + "/\"");
            sb.AppendLine("    \"timeout\"   \"5.0\"");
            sb.AppendLine("    \"buffer\"    \"0.1\"");
            sb.AppendLine("    \"throttle\"  \"0.2\"");
            sb.AppendLine("    \"heartbeat\" \"5.0\"");
            sb.AppendLine("    \"data\"");
            sb.AppendLine("    {");
            sb.AppendLine("        \"provider\"      \"1\"");
            sb.AppendLine("        \"map\"           \"1\"");
            sb.AppendLine("        \"player\"        \"1\"");
            sb.AppendLine("        \"hero\"          \"1\"");
            sb.AppendLine("        \"abilities\"     \"0\"");
            sb.AppendLine("        \"items\"         \"1\"");
            sb.AppendLine("        \"draft\"         \"0\"");
            sb.AppendLine("        \"wearables\"     \"0\"");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }
}
