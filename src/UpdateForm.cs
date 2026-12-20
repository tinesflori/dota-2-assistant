using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Окно «Обновления»: проверяет последний релиз на GitHub, показывает список изменений
    /// и по одной кнопке скачивает установщик и перезапускает программу уже в новой версии.
    /// </summary>
    public class UpdateForm : Form
    {
        private readonly bool _autoCheck;
        private Label lblCur;
        private Label lblStatus;
        private TextBox txtNotes;
        private ProgressBar bar;
        private Label lblProgress;
        private Button btnCheck;
        private Button btnInstall;
        private Button btnGitHub;
        private Button btnWhatsNew;
        private Label lblNotesHead;
        private Button btnClose;
        private ReleaseInfo _latest;
        private bool _available;
        private bool _checking;
        private bool _downloading;
        private bool _downloadedExe;
        private volatile bool _cancel;
        private UpdateCheckResult _knownResult = null;
        private bool _autoInstall = false;

        /// <summary>Результат очередной проверки (чтобы главное окно могло сразу обновить кнопку).</summary>
        public event Action<UpdateCheckResult> CheckCompleted;

        public bool IsUpdateAvailable { get { return _available; } }
        public ReleaseInfo LatestRelease { get { return _latest; } }

        public UpdateForm() : this(true) { }

        public UpdateForm(bool autoCheck) : this(autoCheck, null, false) { }

        public UpdateForm(UpdateCheckResult knownResult, bool autoInstall) : this(false, knownResult, autoInstall) { }

        public UpdateForm(bool autoCheck, UpdateCheckResult knownResult, bool autoInstall)
        {
            _autoCheck = autoCheck;
            _knownResult = knownResult;
            _autoInstall = autoInstall;
            Text = "Обновления — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(660, 560);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(16, 12, 16, 12);
            t.ColumnCount = 1;
            t.RowCount = 8;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Font = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 34, 64);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Text = "Обновление Dota 2 Помощника";

            lblCur = new Label();
            lblCur.Dock = DockStyle.Fill;
            lblCur.ForeColor = Color.FromArgb(80, 90, 110);
            lblCur.TextAlign = ContentAlignment.MiddleLeft;
            lblCur.Text = "Установлена версия: " + AppInfo.VersionLabel + "  ·  обновления скачиваются с GitHub бесплатно";

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblStatus.ForeColor = Color.FromArgb(45, 70, 120);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Text = "Проверяю обновления на GitHub...";

            lblNotesHead = new Label();
            lblNotesHead.Dock = DockStyle.Fill;
            lblNotesHead.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblNotesHead.ForeColor = Color.FromArgb(40, 52, 82);
            lblNotesHead.TextAlign = ContentAlignment.MiddleLeft;
            lblNotesHead.Text = "📰 Что нового в релизе:";

            txtNotes = new TextBox();
            txtNotes.Dock = DockStyle.Fill;
            txtNotes.Multiline = true;
            txtNotes.ReadOnly = true;
            txtNotes.ScrollBars = ScrollBars.Vertical;
            txtNotes.BackColor = Color.White;
            txtNotes.Font = new Font("Segoe UI", 9f);
            txtNotes.Text = "Сейчас проверю, есть ли новая версия на GitHub. Если вышло обновление — здесь появится список изменений и кнопка «Скачать и установить».";

            bar = new ProgressBar();
            bar.Dock = DockStyle.Fill;
            bar.Minimum = 0;
            bar.Maximum = 100;
            bar.Visible = false;

            lblProgress = new Label();
            lblProgress.Dock = DockStyle.Fill;
            lblProgress.ForeColor = Color.FromArgb(90, 100, 120);
            lblProgress.Font = new Font("Segoe UI", 8.5f);
            lblProgress.TextAlign = ContentAlignment.MiddleLeft;
            lblProgress.Text = "";

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.FlowDirection = FlowDirection.RightToLeft;
            flp.Padding = new Padding(0, 6, 0, 0);

            btnClose = new Button();
            btnClose.Text = "Закрыть";
            btnClose.Width = 88;
            btnClose.Height = 32;
            btnClose.Font = new Font("Segoe UI", 9f);
            btnClose.Click += delegate
            {
                if (_downloading)
                {
                    _cancel = true;
                    btnClose.Enabled = false;
                    lblStatus.ForeColor = Color.FromArgb(120, 90, 40);
                    lblStatus.Text = "Отмена загрузки...";
                    return;
                }
                Close();
            };
            flp.Controls.Add(btnClose);

            btnInstall = new Button();
            btnInstall.Text = "⬇ Скачать и установить";
            btnInstall.Width = 195;
            btnInstall.Height = 32;
            btnInstall.BackColor = Color.FromArgb(46, 160, 67);
            btnInstall.ForeColor = Color.White;
            btnInstall.FlatStyle = FlatStyle.Flat;
            btnInstall.FlatAppearance.BorderSize = 0;
            btnInstall.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnInstall.Enabled = false;
            btnInstall.Click += delegate { OnInstallClick(); };
            flp.Controls.Add(btnInstall);

            btnCheck = new Button();
            btnCheck.Text = "↻ Проверить обновления";
            btnCheck.Width = 170;
            btnCheck.Height = 32;
            btnCheck.Font = new Font("Segoe UI", 9f);
            btnCheck.Click += delegate { StartCheck(); };
            flp.Controls.Add(btnCheck);

            btnGitHub = new Button();
            btnGitHub.Text = "Открыть на GitHub";
            btnGitHub.Width = 140;
            btnGitHub.Height = 32;
            btnGitHub.Font = new Font("Segoe UI", 9f);
            btnGitHub.Click += delegate
            {
                string url = (_latest != null && !string.IsNullOrEmpty(_latest.HtmlUrl)) ? _latest.HtmlUrl : AppInfo.ReleasesPageUrl;
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            };
            flp.Controls.Add(btnGitHub);

            btnWhatsNew = new Button();
            btnWhatsNew.Text = "📰 Что нового";
            btnWhatsNew.Width = 140;
            btnWhatsNew.Height = 32;
            btnWhatsNew.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnWhatsNew.Enabled = false;
            btnWhatsNew.Click += delegate
            {
                if (_latest == null) return;
                ReleaseNotesForm.Show(this, _latest);
            };
            flp.Controls.Add(btnWhatsNew);

            t.Controls.Add(title, 0, 0);
            t.Controls.Add(lblCur, 0, 1);
            t.Controls.Add(lblStatus, 0, 2);
            t.Controls.Add(lblNotesHead, 0, 3);
            t.Controls.Add(txtNotes, 0, 4);
            t.Controls.Add(bar, 0, 5);
            t.Controls.Add(lblProgress, 0, 6);
            t.Controls.Add(flp, 0, 7);
            Controls.Add(t);

            Shown += delegate
            {
                if (_knownResult != null)
                {
                    UpdateCheckResult known = _knownResult;
                    _knownResult = null;
                    ApplyResult(known);
                    if (_autoInstall && _available && _latest != null) StartUpdateDownload();
                }
                else if (_autoCheck) StartCheck();
            };
        }

        private void Ui(MethodInvoker action)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch { }
        }

        /// <summary>Запускает проверку последнего релиза на GitHub в фоне.</summary>
        public void StartCheck()
        {
            if (_checking || _downloading) return;
            _checking = true;
            _available = false;
            _latest = null;
            btnCheck.Enabled = false;
            btnInstall.Enabled = false;
            btnClose.Text = "Закрыть";
            btnClose.Enabled = true;
            lblStatus.ForeColor = Color.FromArgb(45, 70, 120);
            lblStatus.Text = "Проверяю обновления на GitHub...";
            bar.Style = ProgressBarStyle.Marquee;
            bar.Visible = true;
            lblProgress.Text = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res = UpdateService.CheckLatest(AppInfo.Version, 15000);
                try { BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) ApplyResult(res); }); } catch { }
            });
        }

        /// <summary>Показывает результат проверки в окне (вызывается в UI-потоке; также используется тестами).</summary>
        public void ApplyResult(UpdateCheckResult res)
        {
            _checking = false;
            bar.Style = ProgressBarStyle.Continuous;
            bar.Value = 0;
            bar.Visible = false;
            lblProgress.Text = "";
            btnCheck.Enabled = true;
            btnClose.Text = "Закрыть";
            btnClose.Enabled = true;
            if (res == null || !res.Ok)
            {
                _latest = null;
                _available = false;
                lblStatus.ForeColor = Color.FromArgb(170, 70, 30);
                lblStatus.Text = "⚠ Не удалось проверить обновления (нужен интернет)";
                txtNotes.Text = "Проверь подключение к интернету и нажми «Проверить обновления» ещё раз.\r\n\r\n" +
                    (res != null ? res.Error : "Нет ответа от GitHub.");
                btnInstall.Enabled = false;
                btnInstall.Text = "⬇ Скачать и установить";
            }
            else if (res.UpdateAvailable)
            {
                _latest = res.Latest;
                _available = true;
                lblStatus.ForeColor = Color.FromArgb(30, 120, 55);
                lblStatus.Text = "⭐ Доступно обновление: " + _latest.Tag + " (у тебя " + AppInfo.VersionLabel + ")";
                txtNotes.Text = string.IsNullOrEmpty(_latest.Notes)
                    ? "Описание изменений не указано — открой страницу релиза на GitHub."
                    : FormatNotes(_latest.Notes);
                txtNotes.SelectionStart = 0;
                txtNotes.ScrollToCaret();
                btnInstall.Enabled = true;
                btnInstall.Text = "⬇ Установить " + _latest.Tag;
            }
            else
            {
                _latest = res.Latest;
                _available = false;
                lblStatus.ForeColor = Color.FromArgb(45, 70, 120);
                lblStatus.Text = "✅ У тебя последняя версия: " + AppInfo.VersionLabel;
                txtNotes.Text = "Новых обновлений нет. Установлена версия " + AppInfo.VersionLabel + ".\r\n\r\n" +
                    "Когда на GitHub выйдет новый релиз, здесь появится кнопка «Скачать и установить» — программа сама скачает установщик, обновит файлы и перезапустится. Настройки, сборки и матчи сохранятся.";
                btnInstall.Enabled = false;
                btnInstall.Text = "⬇ Скачать и установить";
            }
            if (btnWhatsNew != null) btnWhatsNew.Enabled = _latest != null && !string.IsNullOrEmpty(_latest.Notes);
            if (CheckCompleted != null) { try { CheckCompleted(res); } catch { } }
        }

        /// <summary>Убирает markdown-разметку из описания релиза, чтобы список изменений читался в обычном текстовом поле.</summary>
        public static string FormatNotes(string md)
        {
            if (string.IsNullOrEmpty(md)) return "";
            string s = md.Replace("\r\n", "\n").Replace("\r", "\n");
            s = s.Replace("**", "").Replace("__", "").Replace("`", "");
            StringBuilder sb = new StringBuilder();
            string[] lines = s.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string t = line.TrimStart();
                int hashes = 0;
                while (hashes < t.Length && t[hashes] == '#') hashes++;
                if (hashes > 0 && hashes < t.Length && t[hashes] == ' ') line = t.Substring(hashes + 1);
                sb.Append(line);
                if (i < lines.Length - 1) sb.Append("\r\n");
            }
            return sb.ToString().Trim();
        }

        private void RestoreButtons()
        {
            btnClose.Text = "Закрыть";
            btnClose.Enabled = true;
            btnCheck.Enabled = true;
            btnInstall.Enabled = _available && _latest != null;
            btnInstall.Text = (_available && _latest != null) ? ("⬇ Установить " + _latest.Tag) : "⬇ Скачать и установить";
        }

        private void OnInstallClick()
        {
            if (_downloading || _checking || _latest == null || !_available) return;
            if (MessageBox.Show(this,
                "Скачать обновление " + _latest.Tag + " и установить его?\r\n\r\n" +
                "Программа закроется, обновит файлы и снова запустит Dota 2 Помощник. " +
                "Настройки, сборки, история и отчёты сохранятся.",
                "Обновление", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            StartUpdateDownload();
        }

        /// <summary>Запуск скачивания и установки (из кнопки или автоматически при включённом автообновлении).</summary>
        private void StartUpdateDownload()
        {
            if (_downloading || _latest == null || !_available) return;
            _downloading = true;
            _downloadedExe = UpdateService.CanUseExeUpdate(_latest);
            _cancel = false;
            btnCheck.Enabled = false;
            btnInstall.Enabled = false;
            btnClose.Text = "Отмена";
            btnClose.Enabled = true;
            bar.Style = ProgressBarStyle.Continuous;
            bar.Value = 0;
            bar.Visible = true;
            lblStatus.ForeColor = Color.FromArgb(45, 70, 120);
            lblStatus.Text = _downloadedExe ? "Скачиваю обновление (≈ 64 МБ)..." : "Скачиваю установщик...";
            lblProgress.Text = "Не закрывай окно и не выключай интернет — после загрузки программа обновится сама.";
            ReleaseInfo rel = _latest;
            ThreadPool.QueueUserWorkItem(delegate { DownloadWorker(rel); });
        }

        private void DownloadWorker(ReleaseInfo rel)
        {
            string error;
            bool exeMode = _downloadedExe;
            Action<long, long> progress = delegate(long done, long total)
            {
                Ui(delegate
                {
                    if (!_downloading || _cancel) return;
                    int pct = total > 2 * 1024 * 1024 ? Math.Max(0, Math.Min(100, (int)(done * 100 / total))) : 0;
                    if (total > 2 * 1024 * 1024) bar.Value = pct;
                    string mb = (done / 1048576.0).ToString("0.0");
                    string tot = total > 2 * 1024 * 1024 ? (" / " + (total / 1048576.0).ToString("0.0") + " МБ (" + pct + "%)") : " МБ";
                    lblStatus.Text = (_downloadedExe ? "Скачиваю обновление: " : "Скачиваю установщик: ") + mb + tot;
                });
            };
            string path = exeMode
                ? UpdateService.DownloadExeFile(rel, progress, delegate { return _cancel; }, out error)
                : UpdateService.DownloadSetupFile(rel, progress, delegate { return _cancel; }, out error);
            // Если лёгкий файл не скачался (например, ассет недоступен) — автоматически пробуем полный установщик.
            if (path == null && exeMode && !_cancel)
            {
                exeMode = false;
                Ui(delegate { if (_downloading && !_cancel) { lblStatus.Text = "Скачиваю установщик..."; bar.Value = 0; } });
                path = UpdateService.DownloadSetupFile(rel, progress, delegate { return _cancel; }, out error);
            }
            _downloadedExe = exeMode;
            try { BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) FinishDownload(path, error); }); } catch { }
        }

        private void FinishDownload(string path, string error)
        {
            if (path == null)
            {
                _downloading = false;
                RestoreButtons();
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = 0;
                bar.Visible = false;
                lblProgress.Text = "";
                if (_cancel)
                {
                    _cancel = false;
                    lblStatus.ForeColor = Color.FromArgb(120, 90, 40);
                    lblStatus.Text = "Загрузка отменена.";
                    return;
                }
                lblStatus.ForeColor = Color.FromArgb(170, 70, 30);
                lblStatus.Text = "⚠ Не удалось скачать обновление";
                lblProgress.Text = error;
                try
                {
                    MessageBox.Show(this, "Не удалось скачать обновление.\n" + error +
                        "\n\nПопробуй нажать «Скачать и установить» ещё раз или скачай DotaAssistant_Setup.exe со страницы релизов на GitHub.",
                        "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
                return;
            }
            string lerr;
            int pid = Process.GetCurrentProcess().Id;
            bool exeMode = _downloadedExe;
            bool ok;
            if (exeMode)
            {
                string targetExe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(targetExe)) targetExe = System.IO.Path.Combine(AppPaths.Root, "DotaAssistant.exe");
                ok = UpdateService.LaunchExeUpdate(path, targetExe, pid, out lerr);
            }
            else
            {
                ok = UpdateService.LaunchInstaller(path, AppPaths.Root, pid, out lerr);
            }
            if (!ok)
            {
                _downloading = false;
                RestoreButtons();
                lblStatus.ForeColor = Color.FromArgb(170, 70, 30);
                lblStatus.Text = exeMode ? "⚠ Не удалось запустить обновление" : "⚠ Не удалось запустить установщик";
                lblProgress.Text = lerr;
                try
                {
                    MessageBox.Show(this, "Не удалось запустить " + (exeMode ? "обновление" : "установщик обновления") + ".\n" + lerr +
                        "\n\nСкачай DotaAssistant_Setup.exe со страницы релизов и запусти вручную.",
                        "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
                return;
            }
            // Важно: снимаем флаг загрузки, иначе OnFormClosing отменит закрытие окна
            // при Application.Exit(), программа не завершится и установщик не сможет заменить exe.
            _downloading = false;
            bar.Style = ProgressBarStyle.Continuous;
            bar.Value = 100;
            lblStatus.ForeColor = Color.FromArgb(30, 120, 55);
            lblStatus.Text = (exeMode ? "Обновление загружено — программа обновляется и перезапускается..." : "Установщик запущен — программа обновляется и перезапускается...");
            lblProgress.Text = (exeMode ? "Новый DotaAssistant.exe заменит текущий файл и запустит программу заново." : "Установщик обновит файлы и снова запустит Dota 2 Помощник.") + " Настройки, сборки и матчи сохранятся.";
            btnClose.Enabled = false;
            btnCheck.Enabled = false;
            btnInstall.Enabled = false;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 900;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                try { Application.Exit(); } catch { try { Environment.Exit(0); } catch { } }
            };
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_downloading)
            {
                e.Cancel = true;
                _cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }
    }
}
