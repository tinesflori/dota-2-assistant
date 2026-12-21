using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Компактная интерактивная комбо-панель Invoker (420×224 логических пикселя, масштаб 60–160%):
    /// слева список 10 вызванных способностей (рецепт Q/W/E, статус/КД), справа конструктор
    /// 6 комбо по 6 слотов (клик по слоту/способности/предмету, ПКМ — очистить), Eul/Refresher,
    /// авто-переключатель шагов по кастам GSI и CD-панель из 10 слотов.
    /// </summary>
    public class InvokerComboForm : Form
    {
        public const int LogicalW = 420;
        public const int LogicalH = 224;
        private const float HeaderDragBottom = 21f;

        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        private static readonly Color BgCol = Color.FromArgb(255, 27, 28, 34);
        private static readonly Color PanelCol = Color.FromArgb(255, 30, 31, 39);
        private static readonly Color RowCol = Color.FromArgb(255, 37, 39, 49);
        private static readonly Color RowHoverCol = Color.FromArgb(255, 45, 48, 62);
        private static readonly Color TextCol = Color.FromArgb(255, 240, 243, 250);
        private static readonly Color MutedCol = Color.FromArgb(255, 154, 164, 190);
        private static readonly Color OrangeCol = Color.FromArgb(255, 255, 169, 54);
        private static readonly Color GreenCol = Color.FromArgb(255, 92, 226, 145);
        private static readonly Color RedCol = Color.FromArgb(255, 232, 78, 86);
        private static readonly Color CyanCol = Color.FromArgb(255, 86, 214, 242);
        private static readonly Color PinkCol = Color.FromArgb(255, 236, 86, 214);
        private static readonly Color ExortCol = Color.FromArgb(255, 255, 142, 72);

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        private static Bitmap _eulIcon = null;
        private static Bitmap _refresherIcon = null;
        private static readonly object IconLock = new object();

        private readonly List<InvokerComboCatalog.SpellDef> _spells = InvokerComboCatalog.OrderedSpells();
        private readonly Dictionary<string, CooldownForm.CooldownRow> _cooldownByDisplay = new Dictionary<string, CooldownForm.CooldownRow>(StringComparer.OrdinalIgnoreCase);
        private float _scale = 1f;
        private int _opacity = 90;
        private string _selectedAbility = "";
        private string _hover = "";
        private bool _dragging = false;
        private bool _dragMoved = false;
        private Point _dragCursor;
        private Point _dragLoc;

        public InvokerComboModel Model { get; private set; }
        public event Action MovedByUser;
        public event Action Changed;
        /// <summary>ПКМ по заголовку панели — запрос окна настроек (размер, прозрачность, позиция, комбо).</summary>
        public event Action SettingsRequested;

        public InvokerComboForm(InvokerComboModel model)
        {
            Model = model ?? new InvokerComboModel();
            Text = "Dota 2 Помощник — комбо Invoker";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = BgCol;
            Size = new Size(LogicalW, LogicalH);
            Location = new Point(-10000, -10000);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            UpdateStyles();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 | 0x08000000; // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                return cp;
            }
        }

        public void ApplyLook(float scale, int opacityPercent)
        {
            if (scale < 0.6f) scale = 0.6f;
            if (scale > 1.6f) scale = 1.6f;
            if (opacityPercent < 25) opacityPercent = 25;
            if (opacityPercent > 100) opacityPercent = 100;
            bool sizeChanged = Math.Abs(_scale - scale) > 0.001f;
            _scale = scale;
            _opacity = opacityPercent;
            try { Opacity = Math.Max(0.25, Math.Min(1.0, opacityPercent / 100.0)); } catch { }
            if (sizeChanged)
            {
                int w = Math.Max(200, (int)Math.Round(LogicalW * _scale));
                int h = Math.Max(120, (int)Math.Round(LogicalH * _scale));
                if (Width != w || Height != h) Size = new Size(w, h);
            }
            Invalidate();
        }

        public void BindModel(InvokerComboModel model)
        {
            Model = model ?? new InvokerComboModel();
            Invalidate();
        }

        public void UpdateLive(List<CooldownForm.CooldownRow> rows)
        {
            _cooldownByDisplay.Clear();
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    CooldownForm.CooldownRow r = rows[i];
                    if (r == null || string.IsNullOrEmpty(r.Name)) continue;
                    _cooldownByDisplay[r.Name] = r;
                }
            }
            Invalidate();
        }

        public void RefreshFromModel()
        {
            Invalidate();
        }

        public void KeepOnTop()
        {
            try
            {
                if (IsHandleCreated) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            catch { }
        }

        // ===================== геометрия (логические координаты, компактная раскладка) =====================

        private static Font GetFont(float px, FontStyle style)
        {
            string key = px.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + style;
            Font f;
            if (!FontCache.TryGetValue(key, out f))
            {
                f = new Font("Segoe UI", px, style, GraphicsUnit.Pixel);
                FontCache[key] = f;
            }
            return f;
        }

        private static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            if (d < 0.5f) d = 0.5f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = RoundRect(r, rad))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        private static void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float width)
        {
            using (GraphicsPath p = RoundRect(r, rad))
            using (Pen pen = new Pen(c, width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, p);
            }
        }

        private static LinearGradientBrush MakeFlowBrush(RectangleF r, float angle)
        {
            LinearGradientBrush br = new LinearGradientBrush(r, CyanCol, ExortCol, angle);
            ColorBlend cb = new ColorBlend(3);
            cb.Colors = new Color[] { CyanCol, PinkCol, ExortCol };
            cb.Positions = new float[] { 0f, 0.5f, 1f };
            br.InterpolationColors = cb;
            return br;
        }

        private static Color OrbColor(char c)
        {
            if (c == 'Q' || c == 'q') return CyanCol;
            if (c == 'W' || c == 'w') return PinkCol;
            return ExortCol;
        }

        private static Color RecipeColor(string recipe)
        {
            if (string.IsNullOrEmpty(recipe)) return MutedCol;
            int r = 0, g = 0, b = 0;
            for (int i = 0; i < recipe.Length; i++)
            {
                Color c = OrbColor(recipe[i]);
                r += c.R; g += c.G; b += c.B;
            }
            int n = recipe.Length;
            return Color.FromArgb(255, r / n, g / n, b / n);
        }

        private static Color Tint(Color c, float amount)
        {
            return Color.FromArgb(255, (int)Math.Round(c.R * amount), (int)Math.Round(c.G * amount), (int)Math.Round(c.B * amount));
        }

        private static RectangleF AbilityRect(int i) { return new RectangleF(6, 32 + i * 18f, 164, 16.5f); }
        private static RectangleF TabRect(int i) { return new RectangleF(180 + i * 39.2f, 34, 37.2f, 17); }
        private static RectangleF StripRect(int i) { return new RectangleF(180 + i * 39.2f, 53, 37.2f, 14); }
        private static RectangleF BigSlotRect(int i) { return new RectangleF(190.5f + i * 31f, 77, 29, 28); }
        private static RectangleF PlusRect() { return new RectangleF(377.5f, 77, 26, 28); }
        private static RectangleF EulRect() { return new RectangleF(180, 116, 75, 18); }
        private static RectangleF RefresherRect() { return new RectangleF(259.5f, 116, 75, 18); }
        private static RectangleF ClearRect() { return new RectangleF(339, 116, 75, 18); }
        private static RectangleF CdRect(int i) { return new RectangleF(180 + i * 23.6f, 147, 21.6f, 31); }
        private static RectangleF AutoRect() { return new RectangleF(399, 3.5f, 14, 14); }

        private PointF ToLogical(Point p)
        {
            float s = _scale <= 0.01f ? 1f : _scale;
            return new PointF(p.X / s, p.Y / s);
        }

        private string HitTest(PointF p)
        {
            for (int i = 0; i < _spells.Count; i++) if (AbilityRect(i).Contains(p)) return "ability:" + i;
            for (int i = 0; i < InvokerComboModel.ComboCount; i++) if (TabRect(i).Contains(p)) return "tab:" + i;
            for (int i = 0; i < InvokerComboModel.SlotCount; i++) if (StripRect(i).Contains(p)) return "slot:" + i;
            for (int i = 0; i < InvokerComboModel.SlotCount; i++) if (BigSlotRect(i).Contains(p)) return "slot:" + i;
            if (PlusRect().Contains(p)) return "plus";
            if (EulRect().Contains(p)) return "eul";
            if (RefresherRect().Contains(p)) return "refresher";
            if (ClearRect().Contains(p)) return "clear";
            if (AutoRect().Contains(p)) return "auto";
            for (int i = 0; i < _spells.Count; i++) if (CdRect(i).Contains(p)) return "cd:" + i;
            return "";
        }

        private void OnChanged()
        {
            Invalidate();
            Action ev = Changed;
            if (ev != null) { try { ev(); } catch { } }
        }

        private void SelectAbilityAndAdd(string key)
        {
            _selectedAbility = key;
            if (Model.AddStepToActive(key)) OnChanged(); else Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            PointF p = ToLogical(e.Location);
            if (p.Y < HeaderDragBottom && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right))
            {
                if (e.Button == MouseButtons.Right)
                {
                    Action sev = SettingsRequested;
                    if (sev != null) { try { sev(); } catch { } }
                    return;
                }
                if (HitTest(p) == "auto")
                {
                    Model.AutoSwitcher = !Model.AutoSwitcher;
                    OnChanged();
                    return;
                }
                _dragging = true;
                _dragMoved = false;
                _dragCursor = Cursor.Position;
                _dragLoc = Location;
                try { Capture = true; } catch { }
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                string hit = HitTest(p);
                if (hit.StartsWith("slot:"))
                {
                    int idx;
                    if (int.TryParse(hit.Substring(5), out idx))
                    {
                        Model.ClearSlot(Model.SelectedCombo, idx);
                        OnChanged();
                    }
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            string h = HitTest(p);
            if (h.Length == 0) return;
            if (h.StartsWith("ability:"))
            {
                int idx; if (int.TryParse(h.Substring(8), out idx) && idx >= 0 && idx < _spells.Count)
                    SelectAbilityAndAdd(_spells[idx].Key);
                return;
            }
            if (h.StartsWith("tab:"))
            {
                int idx; if (int.TryParse(h.Substring(4), out idx)) { Model.SelectCombo(idx); OnChanged(); }
                return;
            }
            if (h.StartsWith("slot:"))
            {
                int idx; if (int.TryParse(h.Substring(5), out idx)) { Model.SelectSlot(idx); Invalidate(); }
                return;
            }
            if (h.StartsWith("cd:"))
            {
                int idx; if (int.TryParse(h.Substring(3), out idx) && idx >= 0 && idx < _spells.Count)
                    SelectAbilityAndAdd(_spells[idx].Key);
                return;
            }
            if (h == "plus") { if (_selectedAbility.Length > 0) SelectAbilityAndAdd(_selectedAbility); return; }
            if (h == "eul") { SelectAbilityAndAdd(InvokerComboCatalog.ItemEul); return; }
            if (h == "refresher") { SelectAbilityAndAdd(InvokerComboCatalog.ItemRefresher); return; }
            if (h == "clear") { Model.ClearSelectedCombo(); OnChanged(); return; }
            if (h == "auto") { Model.AutoSwitcher = !Model.AutoSwitcher; OnChanged(); return; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - _dragCursor.X;
                int dy = cur.Y - _dragCursor.Y;
                if (dx != 0 || dy != 0)
                {
                    Location = new Point(_dragLoc.X + dx, _dragLoc.Y + dy);
                    _dragMoved = true;
                }
                return;
            }
            string h = HitTest(ToLogical(e.Location));
            if (h != _hover) { _hover = h; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                try { Capture = false; } catch { }
                if (_dragMoved)
                {
                    Action ev = MovedByUser;
                    if (ev != null) { try { ev(); } catch { } }
                }
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover.Length > 0) { _hover = ""; Invalidate(); }
        }

        // ===================== отрисовка =====================

        private static Bitmap GetIcon(string b64, ref Bitmap cache)
        {
            lock (IconLock)
            {
                if (cache == null)
                {
                    try
                    {
                        byte[] data = Convert.FromBase64String(b64);
                        using (MemoryStream ms = new MemoryStream(data))
                        using (Bitmap tmp = new Bitmap(ms))
                            cache = new Bitmap(tmp);
                    }
                    catch { cache = null; }
                }
                return cache;
            }
        }

        private static void DrawText(Graphics g, string text, float px, FontStyle style, Color color, RectangleF rect,
            StringAlignment align, StringAlignment line, bool ellipsis)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = align;
                sf.LineAlignment = line;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                if (ellipsis) sf.Trimming = StringTrimming.EllipsisCharacter;
                using (SolidBrush b = new SolidBrush(color))
                    g.DrawString(Loc.TrText(text ?? ""), GetFont(px, style), b, rect, sf);
            }
        }

        private CooldownForm.CooldownRow FindCooldown(string display)
        {
            CooldownForm.CooldownRow r;
            if (!string.IsNullOrEmpty(display) && _cooldownByDisplay.TryGetValue(display, out r)) return r;
            return null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(BgCol);
            g.ScaleTransform(_scale, _scale);

            // Фон + градиентная рамка
            using (GraphicsPath bgPath = RoundRect(new RectangleF(1, 1, LogicalW - 2, LogicalH - 2), 9))
            using (SolidBrush bg = new SolidBrush(PanelCol))
            using (LinearGradientBrush gb = MakeFlowBrush(new RectangleF(0, 0, LogicalW, LogicalH), 0f))
            using (Pen border = new Pen(gb, 1.8f))
            {
                g.FillPath(bg, bgPath);
                g.DrawPath(border, bgPath);
            }
            using (LinearGradientBrush topGlow = MakeFlowBrush(new RectangleF(12, 21, LogicalW - 24, 1.4f), 0f))
                g.FillRectangle(topGlow, 12, 20.2f, LogicalW - 24, 1.1f);

            // Заголовок / подсказка перетаскивания
            DrawText(g, "INVOKER · КОМБО", 9.8f, FontStyle.Bold, TextCol, new RectangleF(10, 2, 140, 17), StringAlignment.Near, StringAlignment.Center, false);
            DrawText(g, "GSI · тянуть · ПКМ по заголовку — настройки", 6.6f, FontStyle.Regular, MutedCol, new RectangleF(150, 2, 190, 17), StringAlignment.Far, StringAlignment.Center, true);

            // Авто-переключатель (зелёная/красная рамка) в шапке
            bool auto = Model.AutoSwitcher;
            Color ac = auto ? GreenCol : RedCol;
            DrawText(g, "АВТО", 6.6f, FontStyle.Bold, ac, new RectangleF(346, 3, 50, 15), StringAlignment.Far, StringAlignment.Center, false);
            RectangleF ar = AutoRect();
            bool ahover = _hover == "auto";
            FillRound(g, ar, 4f, ahover ? Color.FromArgb(255, 16, 17, 24) : Color.FromArgb(255, 14, 15, 21));
            StrokeRound(g, ar, 4f, ac, 1.9f);
            DrawText(g, auto ? "A" : "×", 7.6f, FontStyle.Bold, ac, ar, StringAlignment.Center, StringAlignment.Center, false);

            DrawAbilityList(g);
            DrawComboBuilder(g);
            DrawHints(g);
        }

        private void DrawAbilityList(Graphics g)
        {
            DrawText(g, "СПОСОБНОСТИ", 7.2f, FontStyle.Bold, TextCol, new RectangleF(8, 21, 162, 10), StringAlignment.Near, StringAlignment.Center, false);
            for (int i = 0; i < _spells.Count; i++)
            {
                InvokerComboCatalog.SpellDef def = _spells[i];
                RectangleF r = AbilityRect(i);
                bool selected = string.Equals(_selectedAbility, def.Key, StringComparison.OrdinalIgnoreCase);
                bool hover = _hover == "ability:" + i;
                FillRound(g, r, 4f, hover ? RowHoverCol : RowCol);
                StrokeRound(g, r, 4f, selected ? OrangeCol : Color.FromArgb(255, 50, 54, 70), selected ? 1.3f : 0.8f);

                // Рецепт Q/W/E — три цветных чипа
                float cx = r.X + 4f, cy = r.Y + (r.Height - 11f) / 2f;
                for (int k = 0; k < def.Recipe.Length && k < 3; k++)
                {
                    char ch = def.Recipe[k];
                    Color oc = OrbColor(ch);
                    RectangleF chip = new RectangleF(cx + k * 10f, cy, 9f, 11f);
                    FillRound(g, chip, 2.2f, Color.FromArgb(48, oc.R, oc.G, oc.B));
                    StrokeRound(g, chip, 2.2f, Color.FromArgb(205, oc.R, oc.G, oc.B), 0.8f);
                    DrawText(g, ch.ToString(), 6.5f, FontStyle.Bold, oc, chip, StringAlignment.Center, StringAlignment.Center, false);
                }

                DrawText(g, def.Display, 8.2f, FontStyle.Bold, TextCol, new RectangleF(r.X + 37f, r.Y, 86f, r.Height), StringAlignment.Near, StringAlignment.Center, true);
                CooldownForm.CooldownRow cd = FindCooldown(def.Display);
                string status;
                Color scol;
                if (cd != null && cd.Remaining > 0.05)
                {
                    status = ((int)Math.Ceiling(cd.Remaining)) + "с";
                    scol = OrangeCol;
                }
                else if (cd != null)
                {
                    status = "готов";
                    scol = GreenCol;
                }
                else
                {
                    status = "—";
                    scol = MutedCol;
                }
                DrawText(g, status, 7.4f, FontStyle.Bold, scol, new RectangleF(r.Right - 43f, r.Y, 39f, r.Height), StringAlignment.Far, StringAlignment.Center, false);
            }
        }

        private void DrawComboBuilder(Graphics g)
        {
            DrawText(g, "КОНСТРУКТОР КОМБО", 7.2f, FontStyle.Bold, TextCol, new RectangleF(180, 21, 150, 10), StringAlignment.Near, StringAlignment.Center, false);

            // Вкладки комбо #1..#6
            for (int i = 0; i < InvokerComboModel.ComboCount; i++)
            {
                RectangleF r = TabRect(i);
                bool sel = i == Model.SelectedCombo;
                bool hover = _hover == "tab:" + i;
                FillRound(g, r, 4f, sel ? OrangeCol : (hover ? RowHoverCol : RowCol));
                if (!sel) StrokeRound(g, r, 4f, Color.FromArgb(255, 52, 56, 72), 0.8f);
                DrawText(g, "#" + (i + 1), 8.2f, FontStyle.Bold, sel ? Color.FromArgb(255, 24, 25, 30) : TextCol, r, StringAlignment.Center, StringAlignment.Center, false);
            }

            // Компактная строка выбранного комбо (6 мини-слотов)
            for (int s = 0; s < InvokerComboModel.SlotCount; s++)
            {
                RectangleF r = StripRect(s);
                string key = Model.GetStep(Model.SelectedCombo, s);
                bool active = s == Model.ActiveSlot;
                bool hit = _hover == "slot:" + s;
                Color fill = RowCol;
                Color border = active ? OrangeCol : Color.FromArgb(255, 52, 56, 72);
                if (key.Length > 0)
                {
                    string recipe = InvokerComboCatalog.Recipe(key);
                    Color kc = InvokerComboCatalog.IsItem(key) ? (key == InvokerComboCatalog.ItemEul ? CyanCol : GreenCol) : RecipeColor(recipe);
                    fill = Color.FromArgb(255, 30 + kc.R / 9, 32 + kc.G / 9, 42 + kc.B / 9);
                    if (!active) border = Color.FromArgb(220, kc.R, kc.G, kc.B);
                }
                if (hit) fill = RowHoverCol;
                FillRound(g, r, 3.5f, active && key.Length == 0 ? Tint(OrangeCol, 0.72f) : fill);
                StrokeRound(g, r, 3.5f, border, active ? 1.4f : 0.8f);
                DrawText(g, key.Length > 0 ? InvokerComboCatalog.Abbrev(key) : "·", 6.2f, FontStyle.Bold,
                    active && key.Length == 0 ? Color.FromArgb(255, 24, 25, 30) : (key.Length > 0 ? TextCol : MutedCol),
                    r, StringAlignment.Center, StringAlignment.Center, true);
            }

            // Большая панель конструктора с 6 слотами и "+"
            RectangleF panel = new RectangleF(180, 70, 234, 42);
            FillRound(g, panel, 6f, Color.FromArgb(255, 22, 23, 30));
            using (LinearGradientBrush gb = MakeFlowBrush(new RectangleF(panel.X, panel.Y, panel.Width, 1.4f), 0f))
            {
                g.FillRectangle(gb, panel.X + 8, panel.Y, panel.Width - 16, 1.1f);
                g.FillRectangle(gb, panel.X + 8, panel.Bottom - 1.1f, panel.Width - 16, 1.1f);
            }
            for (int s = 0; s < InvokerComboModel.SlotCount; s++)
                DrawBigSlot(g, s);

            RectangleF pr = PlusRect();
            bool phover = _hover == "plus";
            FillRound(g, pr, 5f, phover ? Color.FromArgb(255, 46, 48, 64) : RowCol);
            StrokeRound(g, pr, 5f, Color.FromArgb(255, 72, 78, 104), 1.1f);
            DrawText(g, "+", 15f, FontStyle.Bold, phover ? OrangeCol : TextCol, pr, StringAlignment.Center, StringAlignment.Center, false);

            // Кнопки Eul / Refresher / Очистить
            DrawItemButton(g, EulRect(), "eul", "Eul's", GetIcon(InvokerComboAssets.EulBase64, ref _eulIcon));
            DrawItemButton(g, RefresherRect(), "refresher", "Refresher", GetIcon(InvokerComboAssets.RefresherBase64, ref _refresherIcon));
            RectangleF cr = ClearRect();
            bool chov = _hover == "clear";
            FillRound(g, cr, 5f, chov ? Color.FromArgb(255, 54, 34, 40) : RowCol);
            StrokeRound(g, cr, 5f, chov ? RedCol : Color.FromArgb(255, 70, 58, 70), 1f);
            DrawText(g, "Очистить", 7.2f, FontStyle.Bold, chov ? Color.FromArgb(255, 255, 196, 196) : MutedCol, cr, StringAlignment.Center, StringAlignment.Center, false);

            // CD-панель из 10 слотов
            DrawText(g, "КУЛДАУНЫ", 6.8f, FontStyle.Bold, Color.FromArgb(255, 196, 204, 226), new RectangleF(180, 135, 234, 10), StringAlignment.Near, StringAlignment.Center, false);
            for (int i = 0; i < _spells.Count; i++) DrawCdSlot(g, i);
        }

        private void DrawBigSlot(Graphics g, int s)
        {
            RectangleF r = BigSlotRect(s);
            string key = Model.GetStep(Model.SelectedCombo, s);
            bool active = s == Model.ActiveSlot;
            bool hover = _hover == "slot:" + s;
            if (key.Length == 0)
            {
                FillRound(g, r, 5f, active ? OrangeCol : (hover ? RowHoverCol : RowCol));
                if (!active) StrokeRound(g, r, 5f, Color.FromArgb(255, 64, 70, 92), 1f);
                DrawText(g, (s + 1).ToString(), 14f, FontStyle.Bold, active ? Color.FromArgb(255, 24, 25, 30) : TextCol, r, StringAlignment.Center, StringAlignment.Center, false);
                return;
            }
            if (InvokerComboCatalog.IsItem(key))
            {
                FillRound(g, r, 5f, active ? Color.FromArgb(255, 70, 50, 26) : RowCol);
                StrokeRound(g, r, 5f, active ? OrangeCol : (key == InvokerComboCatalog.ItemEul ? CyanCol : GreenCol), active ? 1.8f : 1.1f);
                Bitmap icon = key == InvokerComboCatalog.ItemEul
                    ? GetIcon(InvokerComboAssets.EulBase64, ref _eulIcon)
                    : GetIcon(InvokerComboAssets.RefresherBase64, ref _refresherIcon);
                if (icon != null)
                {
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(icon, new RectangleF(r.X + 3.5f, r.Y + 3f, r.Width - 7f, r.Height - 6f));
                    }
                }
                else
                {
                    DrawText(g, InvokerComboCatalog.Abbrev(key), 6.5f, FontStyle.Bold, TextCol, r, StringAlignment.Center, StringAlignment.Center, true);
                }
                DrawText(g, (s + 1).ToString(), 5.4f, FontStyle.Bold, active ? Color.FromArgb(255, 25, 25, 30) : MutedCol, new RectangleF(r.X + 2f, r.Y + 1f, 8f, 8f), StringAlignment.Near, StringAlignment.Center, false);
                return;
            }
            string recipe = InvokerComboCatalog.Recipe(key);
            Color kc = RecipeColor(recipe);
            if (active)
            {
                FillRound(g, r, 5f, OrangeCol);
                DrawText(g, InvokerComboCatalog.Abbrev(key), 7.6f, FontStyle.Bold, Color.FromArgb(255, 24, 25, 30), new RectangleF(r.X, r.Y + 3f, r.Width, 14f), StringAlignment.Center, StringAlignment.Center, true);
                DrawText(g, recipe, 5.6f, FontStyle.Bold, Color.FromArgb(255, 55, 40, 22), new RectangleF(r.X, r.Y + 16f, r.Width, 10f), StringAlignment.Center, StringAlignment.Center, false);
            }
            else
            {
                FillRound(g, r, 5f, hover ? RowHoverCol : RowCol);
                StrokeRound(g, r, 5f, Color.FromArgb(220, kc.R, kc.G, kc.B), 1.1f);
                DrawText(g, InvokerComboCatalog.Abbrev(key), 7.6f, FontStyle.Bold, TextCol, new RectangleF(r.X, r.Y + 3f, r.Width, 14f), StringAlignment.Center, StringAlignment.Center, true);
                DrawText(g, recipe, 5.6f, FontStyle.Bold, kc, new RectangleF(r.X, r.Y + 16f, r.Width, 10f), StringAlignment.Center, StringAlignment.Center, false);
            }
        }

        private void DrawItemButton(Graphics g, RectangleF r, string id, string label, Bitmap icon)
        {
            bool hover = _hover == id;
            FillRound(g, r, 5f, hover ? RowHoverCol : RowCol);
            StrokeRound(g, r, 5f, hover ? OrangeCol : Color.FromArgb(255, 56, 60, 78), hover ? 1.2f : 0.8f);
            float tx = r.X + 4f;
            if (icon != null)
            {
                g.DrawImage(icon, new RectangleF(r.X + 4f, r.Y + 2f, 14f, 14f));
                tx = r.X + 20f;
            }
            DrawText(g, label, 6.8f, FontStyle.Bold, TextCol, new RectangleF(tx, r.Y, r.Right - tx - 3f, r.Height), StringAlignment.Near, StringAlignment.Center, true);
        }

        private void DrawCdSlot(Graphics g, int i)
        {
            InvokerComboCatalog.SpellDef def = _spells[i];
            RectangleF r = CdRect(i);
            CooldownForm.CooldownRow cd = FindCooldown(def.Display);
            bool prepared = cd != null && cd.Remaining <= 0.05;
            bool cooling = cd != null && cd.Remaining > 0.05;
            bool selected = string.Equals(_selectedAbility, def.Key, StringComparison.OrdinalIgnoreCase);
            bool hover = _hover == "cd:" + i;
            Color fill = hover ? RowHoverCol : Color.FromArgb(255, 29, 31, 42);
            if (selected) fill = Color.FromArgb(255, 55, 42, 24);
            FillRound(g, r, 3.5f, fill);
            Color border;
            if (prepared) border = GreenCol;
            else if (selected) border = OrangeCol;
            else if (cooling) border = Color.FromArgb(255, 105, 86, 72);
            else
            {
                float t = _spells.Count > 1 ? i / (float)(_spells.Count - 1) : 0f;
                border = t < 0.5f ? Blend(CyanCol, PinkCol, t * 2f) : Blend(PinkCol, ExortCol, (t - 0.5f) * 2f);
            }
            StrokeRound(g, r, 3.5f, border, prepared || selected ? 1.5f : 1.1f);
            DrawText(g, def.Abbrev, 5.8f, FontStyle.Bold, prepared ? GreenCol : TextCol, new RectangleF(r.X, r.Y + 1f, r.Width, 9f), StringAlignment.Center, StringAlignment.Center, true);
            if (cooling)
            {
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(120, 12, 13, 18)))
                    g.FillRectangle(dim, r.X + 1.5f, r.Y + 11f, r.Width - 3f, r.Height - 12.5f);
                DrawText(g, ((int)Math.Ceiling(cd.Remaining)).ToString(), 8.6f, FontStyle.Bold, OrangeCol, new RectangleF(r.X, r.Y + 10f, r.Width, 19f), StringAlignment.Center, StringAlignment.Center, false);
            }
            else if (prepared)
            {
                DrawText(g, "OK", 6.1f, FontStyle.Bold, GreenCol, new RectangleF(r.X, r.Y + 13f, r.Width, 15f), StringAlignment.Center, StringAlignment.Center, false);
            }
        }

        private static Color Blend(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(255,
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        private void DrawHints(Graphics g)
        {
            Color hc = Color.FromArgb(255, 168, 178, 204);
            Color hc2 = Color.FromArgb(255, 142, 152, 180);
            DrawText(g, "ЛКМ: способность → слот · ПКМ: очистить · + вставить", 6.1f, FontStyle.Regular, hc, new RectangleF(180, 181, 234, 10), StringAlignment.Center, StringAlignment.Center, true);
            DrawText(g, "АВТО: каст → след. шаг (Eul/Refresher пропуск)", 6.1f, FontStyle.Regular, hc2, new RectangleF(180, 192, 234, 10), StringAlignment.Center, StringAlignment.Center, true);
            DrawText(g, "Перетащить за заголовок · ПКМ по заголовку — настройки", 5.9f, FontStyle.Regular, hc2, new RectangleF(180, 203, 234, 10), StringAlignment.Center, StringAlignment.Center, true);
        }
    }
}
