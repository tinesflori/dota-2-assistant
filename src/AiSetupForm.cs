using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Диалог установки бесплатного локального ИИ (Ollama + модель) с прогрессом.</summary>
    public class AiSetupForm : Form
    {
        private Label lblTitle;
        private Label lblInfo;
        private ProgressBar progress;
        private Label lblStatus;
        private TextBox txtLog;
        private Button btnClose;
        private readonly string _model;
        private bool _running = true;

        public AiSetupForm(string model)
        {
            _model = string.IsNullOrEmpty(model) ? OllamaInstaller.DefaultModel : model;
            Text = "Установка бесплатного ИИ — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(600, 430);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(14);
            t.ColumnCount = 1;
            t.RowCount = 6;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            lblTitle = new Label();
            lblTitle.Dock = DockStyle.Fill;
            lblTitle.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(28, 38, 70);
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblTitle.Text = "Бесплатный локальный ИИ (Ollama + " + _model + ")";

            lblInfo = new Label();
            lblInfo.Dock = DockStyle.Fill;
            lblInfo.ForeColor = Color.FromArgb(70, 80, 100);
            lblInfo.Text = "Сейчас будут установлены бесплатные компоненты: Ollama (~2 ГБ) и модель " + _model +
                           " (~3.4 ГБ). Всё скачивается один раз с официальных источников, оплата и регистрация не нужны. " +
                           "Можно свернуть окно — установка продолжится, а программа подхватит ИИ автоматически.";

            progress = new ProgressBar();
            progress.Dock = DockStyle.Fill;
            progress.Minimum = 0;
            progress.Maximum = 100;
            progress.Style = ProgressBarStyle.Continuous;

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

            t.Controls.Add(lblTitle, 0, 0);
            t.Controls.Add(lblInfo, 0, 1);
            t.Controls.Add(progress, 0, 2);
            t.Controls.Add(lblStatus, 0, 3);
            t.Controls.Add(txtLog, 0, 4);
            t.Controls.Add(flp, 0, 5);
            Controls.Add(t);
            CancelButton = btnClose;

            Shown += delegate { StartInstall(); };
        }

        private void StartInstall()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = "";
                bool ok = false;
                try
                {
                    ok = OllamaInstaller.InstallAll(_model,
                        delegate(string msg) { UiLog(msg); },
                        delegate(int p) { UiProgress(p); },
                        out error);
                }
                catch (Exception ex) { error = ex.Message; ok = false; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _running = false;
                        btnClose.Enabled = true;
                        if (ok)
                        {
                            progress.Value = 100;
                            lblStatus.Text = "Готово! Бесплатный ИИ установлен и подключён.";
                            lblStatus.ForeColor = Color.FromArgb(30, 110, 50);
                            AppendLog("Установка завершена успешно. Закрой окно — ИИ готов отвечать.");
                        }
                        else
                        {
                            lblStatus.Text = "Не удалось установить ИИ: " + AiClient.Truncate(error, 120);
                            lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
                            AppendLog("ОШИБКА: " + error);
                            AppendLog("Без ИИ всё остальное продолжает работать. Можно повторить позже кнопкой «⬇ Установить бесплатный ИИ» или установить Ollama вручную с ollama.com и выполнить: ollama pull " + _model);
                        }
                    });
                }
                catch { _running = false; }
            });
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
                    lblStatus.Text = "Установка... " + v + "%";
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

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Установка идёт в фоновом потоке: окно можно закрыть, установка продолжится и подхватится автоматически.
            base.OnFormClosing(e);
        }
    }
}
