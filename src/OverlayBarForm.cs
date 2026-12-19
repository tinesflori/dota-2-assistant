using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Панель управления под оверлеем: всегда доступна во время матча.
    /// Кнопки: «✅ Я купил: <цель>», «↔ Двигать» (перетаскивание оверлея мышью), «−» / «+» (масштаб).
    /// Окно НЕ забирает фокус (WS_EX_NOACTIVATE + WM_MOUSEACTIVATE → MA_NOACTIVATE), поэтому клики
    /// по кнопкам не переключают фокус с игры; в обычном состоянии оверлей остаётся прозрачным для кликов.
    /// </summary>
    public class OverlayBarForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;

        private Label lblBuy;
        private Label lblDrag;
        private Label lblMinus;
        private Label lblPlus;
        private float _scale = 1f;
        private bool _buyEnabled = false;
        private bool _dragging = false;
        private Point _lastCursor;
        private Font _fontBuy = null;
        private Font _fontOther = null;
        private float _fontScale = -1f;
        private string _lastBuyText = null;

        public event Action BuyClicked;
        public event Action<int> ScaleStep;
        public event Action<int, int> DragBy;
        public event Action DragEnd;

        public OverlayBarForm()
        {
            Text = "Dota 2 Помощник — панель оверлея";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 20, 30);
            Opacity = 0.9;
            Size = new Size(452, 34);
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;

            lblBuy = MakeLabel("✅ Я купил: —", true);
            lblBuy.Click += delegate { if (_buyEnabled && BuyClicked != null) { try { BuyClicked(); } catch { } } };

            lblDrag = MakeLabel("↔ Двигать", false);
            lblDrag.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                _dragging = true;
                _lastCursor = Cursor.Position;
                try { lblDrag.Capture = true; } catch { }
            };
            lblDrag.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_dragging) return;
                Point cur = Cursor.Position;
                int dx = cur.X - _lastCursor.X;
                int dy = cur.Y - _lastCursor.Y;
                if (dx != 0 || dy != 0)
                {
                    _lastCursor = cur;
                    if (DragBy != null) { try { DragBy(dx, dy); } catch { } }
                }
            };
            lblDrag.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (!_dragging) return;
                _dragging = false;
                try { lblDrag.Capture = false; } catch { }
                if (DragEnd != null) { try { DragEnd(); } catch { } }
            };

            lblMinus = MakeLabel("−", false);
            lblMinus.Click += delegate { if (ScaleStep != null) { try { ScaleStep(-5); } catch { } } };
            lblPlus = MakeLabel("+", false);
            lblPlus.Click += delegate { if (ScaleStep != null) { try { ScaleStep(5); } catch { } } };

            Controls.Add(lblBuy);
            Controls.Add(lblDrag);
            Controls.Add(lblMinus);
            Controls.Add(lblPlus);
            LayoutControls();
        }

        private Label MakeLabel(string text, bool bold)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.ForeColor = Color.White;
            l.BackColor = Color.FromArgb(46, 130, 66);
            l.Cursor = Cursors.Hand;
            l.MouseEnter += delegate { ApplyHover(l, true); };
            l.MouseLeave += delegate { ApplyHover(l, false); };
            return l;
        }

        private void ApplyHover(Label l, bool hover)
        {
            if (l == lblBuy)
            {
                l.BackColor = !_buyEnabled ? Color.FromArgb(60, 66, 80) : (hover ? Color.FromArgb(58, 158, 82) : Color.FromArgb(46, 130, 66));
                return;
            }
            l.BackColor = hover ? Color.FromArgb(70, 84, 116) : Color.FromArgb(48, 58, 84);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000080 /* WS_EX_TOOLWINDOW */;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>Применить масштаб/прозрачность (вызывается из MainForm при изменении настроек).</summary>
        public void ApplyLook(float scale, int opacityPercent)
        {
            if (scale < 0.5f) scale = 0.5f;
            if (scale > 2.0f) scale = 2.0f;
            _scale = scale;
            try { Opacity = Math.Max(0.2, Math.Min(1.0, opacityPercent / 100.0)); } catch { }
            int h = (int)Math.Round(34 * _scale);
            if (h < 24) h = 24;
            if (Height != h) Height = h;
            LayoutControls();
        }

        public void SetBuyText(string nextName)
        {
            bool enabled = !string.IsNullOrEmpty(nextName);
            string text;
            if (enabled)
            {
                string t = nextName.Length > 22 ? nextName.Substring(0, 22) + "…" : nextName;
                text = "✅ Я купил: " + t;
            }
            else
            {
                text = "✅ Все предметы куплены";
            }
            // UpdateOverlayContent вызывается каждый тик: не трогаем шрифты/разметку, если текст не изменился.
            if (_lastBuyText == text && _buyEnabled == enabled) return;
            _buyEnabled = enabled;
            _lastBuyText = text;
            lblBuy.Text = text;
            if (enabled)
            {
                lblBuy.BackColor = Color.FromArgb(46, 130, 66);
                lblBuy.ForeColor = Color.White;
                lblBuy.Cursor = Cursors.Hand;
            }
            else
            {
                lblBuy.BackColor = Color.FromArgb(60, 66, 80);
                lblBuy.ForeColor = Color.FromArgb(190, 196, 210);
                lblBuy.Cursor = Cursors.Default;
            }
            LayoutControls();
        }

        private void EnsureFonts()
        {
            if (lblBuy == null || lblDrag == null || lblMinus == null || lblPlus == null) return;
            float s = _scale;
            if (_fontBuy != null && _fontOther != null && Math.Abs(_fontScale - s) < 0.001f) return;
            Font nb = new Font("Segoe UI", Math.Max(6.5f, 8.5f * s), FontStyle.Bold);
            Font no = new Font("Segoe UI", Math.Max(6.5f, 8.5f * s), FontStyle.Regular);
            Font oldB = _fontBuy, oldO = _fontOther;
            _fontBuy = nb; _fontOther = no; _fontScale = s;
            lblBuy.Font = nb;
            lblDrag.Font = no;
            lblMinus.Font = no;
            lblPlus.Font = no;
            // Старые шрифты больше не используются контролами — освобождаем GDI-хендлы (иначе утечка при смене масштаба).
            try { if (oldB != null) oldB.Dispose(); } catch { }
            try { if (oldO != null) oldO.Dispose(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (_fontBuy != null) _fontBuy.Dispose(); } catch { }
                try { if (_fontOther != null) _fontOther.Dispose(); } catch { }
                _fontBuy = null; _fontOther = null;
            }
            base.Dispose(disposing);
        }

        private void LayoutControls()
        {
            try
            {
                if (lblBuy == null || lblDrag == null || lblMinus == null || lblPlus == null) return;
                float s = _scale;
                int w = Math.Max(260, Width);
                int h = Height;
                int pad = Math.Max(2, (int)Math.Round(4 * s));
                int gap = Math.Max(2, (int)Math.Round(4 * s));
                int y = Math.Max(1, (int)Math.Round(3 * s));
                int ctrlH = h - y * 2;
                int dragW = (int)Math.Round(78 * s);
                int stepW = (int)Math.Round(28 * s);
                int buyW = w - pad * 2 - dragW - stepW * 2 - gap * 3;
                if (buyW < 60) buyW = 60;
                int x = pad;
                lblBuy.Bounds = new Rectangle(x, y, buyW, ctrlH);
                x += buyW + gap;
                lblDrag.Bounds = new Rectangle(x, y, dragW, ctrlH);
                x += dragW + gap;
                lblMinus.Bounds = new Rectangle(x, y, stepW, ctrlH);
                x += stepW + gap;
                lblPlus.Bounds = new Rectangle(x, y, stepW, ctrlH);
                EnsureFonts();
                // цвета обычных кнопок
                lblDrag.BackColor = Color.FromArgb(48, 58, 84);
                lblMinus.BackColor = Color.FromArgb(48, 58, 84);
                lblPlus.BackColor = Color.FromArgb(48, 58, 84);
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutControls();
        }

        public void KeepOnTop()
        {
            try
            {
                if (IsHandleCreated) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            catch { }
        }
    }
}
