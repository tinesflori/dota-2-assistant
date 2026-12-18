using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Диалог загрузки бесплатного русского голоса (Piper + модель Irina) для озвучки событий.</summary>
    public class VoiceInstallForm : Form
    {
        private ProgressBar progress;
        private Label lblStatus;
        private TextBox txtLog;
        private Button btnClose;
        private string _voiceId = "";
        public bool Success = false;

        public VoiceInstallForm() : this("") { }

        /// <summary>voiceId == "" — полный голосовой пак (Piper + Ирина, ~37 МБ); иначе — один голос (denis/dmitri/ruslan, ~13 МБ).</summary>
        public VoiceInstallForm(string voiceId)
        {
            _voiceId = (voiceId ?? "").Trim();
            bool single = _voiceId.Length > 0;
            string disp = single ? VoiceService.PiperDisplayName(_voiceId) : "Ирина (женский)";
            Text = "Установка русского голоса — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(580, 370);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(14);
            t.ColumnCount = 1;
            t.RowCount = 5;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(28, 38, 70);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Text = "Бесплатный русский голос (Piper · " + (single ? disp.Split(' ')[0] : "Ирина") + ")";

            Label info = new Label();
            info.Dock = DockStyle.Fill;
            info.ForeColor = Color.FromArgb(70, 80, 100);
            info.Text = single
                ? "Голос «" + disp + "» скачивается один раз (~13 МБ) с GitHub и работает полностью офлайн. Оплата и регистрация не нужны. Если движок Piper ещё не установлен, сначала скачается базовый пак (~37 МБ)."
                : "Скачивается один раз (~37 МБ) с GitHub и работает полностью офлайн: озвучка рун, золота на предмет, таймингов покупок, смерти и подсказок тренера. Оплата и регистрация не нужны.";

            progress = new ProgressBar();
            progress.Dock = DockStyle.Fill;
            progress.Minimum = 0;
            progress.Maximum = 100;

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblStatus.ForeColor = Color.FromArgb(45, 60, 100);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Text = "Подготовка...";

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
            flp.Padding = new Padding(0, 6, 0, 0);
            btnClose = new Button();
            btnClose.Text = "Закрыть";
            btnClose.Width = 120;
            btnClose.Height = 32;
            btnClose.Enabled = false;
            btnClose.Click += delegate { Close(); };
            flp.Controls.Add(btnClose);

            t.Controls.Add(title, 0, 0);
            t.Controls.Add(info, 0, 1);
            t.Controls.Add(progress, 0, 2);
            t.Controls.Add(lblStatus, 0, 3);
            t.Controls.Add(txtLog, 0, 4);
            t.RowCount = 6;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            t.Controls.Add(flp, 0, 5);
            Controls.Add(t);
            CancelButton = btnClose;

            Shown += delegate
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string error = "";
                    bool ok = false;
                    try
                    {
                        if (_voiceId.Length > 0)
                            ok = VoiceService.DownloadVoice(_voiceId,
                                delegate(string msg) { UiLog(msg); },
                                delegate(int p) { UiProgress(p); },
                                out error);
                        else
                            ok = VoiceService.DownloadVoicePack(
                                delegate(string msg) { UiLog(msg); },
                                delegate(int p) { UiProgress(p); },
                                out error);
                    }
                    catch (Exception ex) { error = ex.Message; ok = false; }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            Success = ok;
                            btnClose.Enabled = true;
                            if (ok)
                            {
                                progress.Value = 100;
                                lblStatus.Text = "Готово! Русский голос установлен.";
                                lblStatus.ForeColor = Color.FromArgb(30, 110, 50);
                                AppendLog("Голос установлен. Нажми «Закрыть» — сейчас проверим звук.");
                            }
                            else
                            {
                                lblStatus.Text = "Не удалось установить голос: " + AiClient.Truncate(error, 120);
                                lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
                                AppendLog("ОШИБКА: " + error);
                            }
                        });
                    }
                    catch { }
                });
            };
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
                BeginInvoke((MethodInvoker)delegate
                {
                    int v = Math.Max(0, Math.Min(100, p));
                    progress.Value = v;
                    lblStatus.Text = "Загрузка... " + v + "%";
                });
            }
            catch { }
        }

        private void AppendLog(string msg)
        {
            if (IsDisposed) return;
            if (txtLog.TextLength > 20000) txtLog.Clear();
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }
    }
}
