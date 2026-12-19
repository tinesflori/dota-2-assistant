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
    /// Интерактивная комбо-панель Invoker в стиле тёмного градиентного интерфейса:
    /// слева список 10 вызванных способностей (рецепт Q/W/E, статус/КД), справа конструктор
    /// 6 комбо по 6 слотов (клик по слоту/способности/предмету, ПКМ — очистить), Eul/Refresher,
    /// авто-переключатель шагов по кастам GSI и CD-панель из 10 слотов.
    /// </summary>
    public class InvokerComboForm : Form
    {
        public const int LogicalW = 800;
        public const int LogicalH = 570;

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
        private int _opacity = 86;
        private string _selectedAbility = "";
        private string _hover = "";
        private bool _dragging = false;
        private bool _dragMoved = false;
        private Point _dragCursor;
        private Point _dragLoc;

        public InvokerComboModel Model { get; private set; }
        public event Action MovedByUser;
        public event Action Changed;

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
            if (scale > 1.8f) scale = 1.8f;
            if (opacityPercent < 25) opacityPercent = 25;
            if (opacityPercent > 100) opacityPercent = 100;
            bool sizeChanged = Math.Abs(_scale - scale) > 0.001f;
            _scale = scale;
            _opacity = opacityPercent;
            try { Opacity = Math.Max(0.25, Math.Min(1.0, opacityPercent / 100.0)); } catch { }
            if (sizeChanged)
            {
                int w = Math.Max(400, (int)Math.Round(LogicalW * _scale));
                int h = Math.Max(300, (int)Math.Round(LogicalH * _scale));
                if (Width != w || Height != h) Size = new Size(w, h);
            }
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

        // ===================== геометрия (логические координаты) =====================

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
            return Color.FromArgb(255, r / recipe.Length, g / recipe.Length, b / recipe.Length);
        }

        private static Color Tint(Color c, float amount)
        {
            return Color.FromArgb(255, (int)Math.Round(c.R * amount), (int)Math.Round(c.G * amount), (int)Math.Round(c.B * amount));
        }

        private static RectangleF AbilityRect(int i) { return new RectangleF(18, 78 + i * 40, 346, 37); }
        private RectangleF TabRect(int i) { return new RectangleF(382 + i * 67, 86, 62, 34); }
        private RectangleF StripRect(int i) { return new RectangleF(382 + i * 67, 126, 62, 28); }
        private RectangleF BigSlotRect(int i) { return new RectangleF(392 + i * 55, 205, 48, 48); }
        private static RectangleF PlusRect() { return new RectangleF(726, 208, 42, 42); }
        private static RectangleF EulRect() { return new RectangleF(382, 308, 122, 54); }
        private static RectangleF RefresherRect() { return new RectangleF(512, 308, 162, 54); }
        private static RectangleF ClearRect() { return new RectangleF(682, 308, 100, 54); }
        private RectangleF CdRect(int i) { return new RectangleF(384 + i * 40, 398, 36, 48); }
        private static RectangleF AutoRect() { return new RectangleF(736, 42, 36, 36); }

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
            if (e.Button == MouseButtons.Left && p.Y < 40f)
            {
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
                    g.DrawString(text ?? "", GetFont(px, style), b, rect, sf);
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
            using (GraphicsPath bgPath = RoundRect(new RectangleF(1, 1, LogicalW - 2, LogicalH - 2), 14))
            using (SolidBrush bg = new SolidBrush(PanelCol))
            using (LinearGradientBrush gb = MakeFlowBrush(new RectangleF(0, 0, LogicalW, LogicalH), 0f))
            using (Pen border = new Pen(gb, 2.2f))
            {
                g.FillPath(bg, bgPath);
                g.DrawPath(border, bgPath);
            }
            using (LinearGradientBrush topGlow = MakeFlowBrush(new RectangleF(14, 40, LogicalW - 28, 2), 0f))
                g.FillRectangle(topGlow, 14, 40, LogicalW - 28, 1.6f);

            // Заголовок / подсказка перетаскивания
            DrawText(g, "INVOKER · КОМБО-КОНСТРУКТОР", 18, FontStyle.Bold, TextCol, new RectangleF(18, 7, 500, 28), StringAlignment.Near, StringAlignment.Center, false);
            DrawText(g, "перетащить за заголовок · данные GSI", 10.5f, FontStyle.Regular, MutedCol, new RectangleF(466, 8, 316, 26), StringAlignment.Far, StringAlignment.Center, false);

            DrawAbilityList(g);
            DrawComboBuilder(g);
            DrawHint(g);
        }

        private void DrawAbilityList(Graphics g)
        {
            DrawText(g, "СПИСОК СПОСОБНОСТЕЙ", 13f, FontStyle.Bold, TextCol, new RectangleF(20, 48, 342, 22), StringAlignment.Near, StringAlignment.Center, false);
            for (int i = 0; i < _spells.Count; i++)
            {
                InvokerComboCatalog.SpellDef def = _spells[i];
                RectangleF r = AbilityRect(i);
                bool selected = string.Equals(_selectedAbility, def.Key, StringComparison.OrdinalIgnoreCase);
                bool hover = _hover == "ability:" + i;
                FillRound(g, r, 9f, hover ? RowHoverCol : RowCol);
                StrokeRound(g, r, 9f, selected ? OrangeCol : Color.FromArgb(255, 52, 56, 74), selected ? 2.2f : 1.2f);

                // Рецепт Q/W/E — три цветных чипа
                float cx = r.X + 8f, cy = r.Y + (r.Height - 20f) / 2f;
                for (int k = 0; k < def.Recipe.Length && k < 3; k++)
                {
                    char ch = def.Recipe[k];
                    Color oc = OrbColor(ch);
                    RectangleF chip = new RectangleF(cx + k * 18f, cy, 16f, 20f);
                    FillRound(g, chip, 4f, Color.FromArgb(48, oc.R, oc.G, oc.B));
                    StrokeRound(g, chip, 4f, Color.FromArgb(205, oc.R, oc.G, oc.B), 1.1f);
                    DrawText(g, ch.ToString(), 11f, FontStyle.Bold, oc, chip, StringAlignment.Center, StringAlignment.Center, false);
                }

                DrawText(g, def.Display, 13f, FontStyle.Bold, TextCol, new RectangleF(r.X + 68f, r.Y, 196f, r.Height), StringAlignment.Near, StringAlignment.Center, true);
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
                DrawText(g, status, 12f, FontStyle.Bold, scol, new RectangleF(r.Right - 72f, r.Y, 64f, r.Height), StringAlignment.Far, StringAlignment.Center, false);
            }
        }

        private void DrawComboBuilder(Graphics g)
        {
            DrawText(g, "КОНСТРУКТОР КОМБО", 13f, FontStyle.Bold, TextCol, new RectangleF(382, 48, 260, 22), StringAlignment.Near, StringAlignment.Center, false);

            // Авто-переключатель (зелёная/красная рамка как в референсе)
            bool auto = Model.AutoSwitcher;
            Color ac = auto ? GreenCol : RedCol;
            DrawText(g, "АВТО", 10f, FontStyle.Bold, ac, new RectangleF(682, 46, 48, 28), StringAlignment.Far, StringAlignment.Center, false);
            RectangleF ar = AutoRect();
            bool ahover = _hover == "auto";
            FillRound(g, ar, 7f, ahover ? Color.FromArgb(255, 16, 17, 24) : Color.FromArgb(255, 14, 15, 21));
            StrokeRound(g, ar, 7f, ac, 3.2f);
            DrawText(g, auto ? "A" : "×", 15f, FontStyle.Bold, ac, ar, StringAlignment.Center, StringAlignment.Center, false);

            // Вкладки комбо #1..#6
            for (int i = 0; i < InvokerComboModel.ComboCount; i++)
            {
                RectangleF r = TabRect(i);
                bool sel = i == Model.SelectedCombo;
                bool hover = _hover == "tab:" + i;
                FillRound(g, r, 8f, sel ? OrangeCol : (hover ? RowHoverCol : RowCol));
                if (!sel) StrokeRound(g, r, 8f, Color.FromArgb(255, 54, 58, 76), 1.2f);
                string label = "#" + (i + 1);
                DrawText(g, label, 13f, FontStyle.Bold, sel ? Color.FromArgb(255, 24, 25, 30) : TextCol, r, StringAlignment.Center, StringAlignment.Center, false);
            }

            // Компактная строка выбранного комбо (6 мини-слотов)
            for (int s = 0; s < InvokerComboModel.SlotCount; s++)
            {
                RectangleF r = StripRect(s);
                string key = Model.GetStep(Model.SelectedCombo, s);
                bool active = s == Model.ActiveSlot;
                bool hit = _hover == "slot:" + s;
                Color fill = RowCol;
                Color border = active ? OrangeCol : Color.FromArgb(255, 54, 58, 76);
                if (key.Length > 0)
                {
                    string recipe = InvokerComboCatalog.Recipe(key);
                    Color kc = InvokerComboCatalog.IsItem(key) ? (key == InvokerComboCatalog.ItemEul ? CyanCol : GreenCol) : RecipeColor(recipe);
                    fill = Color.FromArgb(255, 30 + kc.R / 9, 32 + kc.G / 9, 42 + kc.B / 9);
                    if (!active) border = Color.FromArgb(220, kc.R, kc.G, kc.B);
                }
                if (hit) fill = RowHoverCol;
                FillRound(g, r, 6f, active && key.Length == 0 ? Tint(OrangeCol, 0.72f) : fill);
                StrokeRound(g, r, 6f, border, active ? 2f : 1.2f);
                DrawText(g, key.Length > 0 ? InvokerComboCatalog.Abbrev(key) : "·", 9.5f, FontStyle.Bold,
                    active && key.Length == 0 ? Color.FromArgb(255, 24, 25, 30) : (key.Length > 0 ? TextCol : MutedCol),
                    r, StringAlignment.Center, StringAlignment.Center, true);
            }

            // Большая панель конструктора с 6 слотами и "+"
            RectangleF panel = new RectangleF(382, 162, 400, 134);
            FillRound(g, panel, 12f, Color.FromArgb(255, 22, 23, 30));
            using (LinearGradientBrush gb = MakeFlowBrush(new RectangleF(panel.X, panel.Y, panel.Width, 2), 0f))
            {
                g.FillRectangle(gb, panel.X + 10, panel.Y, panel.Width - 20, 1.6f);
                g.FillRectangle(gb, panel.X + 10, panel.Bottom - 1.6f, panel.Width - 20, 1.6f);
            }
            for (int s = 0; s < InvokerComboModel.SlotCount; s++)
                DrawBigSlot(g, s);

            RectangleF pr = PlusRect();
            bool phover = _hover == "plus";
            FillRound(g, pr, 9f, phover ? Color.FromArgb(255, 46, 48, 64) : RowCol);
            StrokeRound(g, pr, 100f, Color.FromArgb(255, 72, 78, 104), 1.6f);
            DrawText(g, "+", 26f, FontStyle.Bold, phover ? OrangeCol : TextCol, pr, StringAlignment.Center, StringAlignment.Center, false);

            // Кнопки Eul / Refresher / Очистить
            DrawItemButton(g, EulRect(), "eul", "Eul's", "Scepter", GetIcon(InvokerComboAssets.EulBase64, ref _eulIcon));
            DrawItemButton(g, RefresherRect(), "refresher", "Refresher", "Orb", GetIcon(InvokerComboAssets.RefresherBase64, ref _refresherIcon));
            RectangleF cr = ClearRect();
            bool chov = _hover == "clear";
            FillRound(g, cr, 10f, chov ? Color.FromArgb(255, 54, 34, 40) : RowCol);
            StrokeRound(g, cr, 10f, chov ? RedCol : Color.FromArgb(255, 74, 60, 72), 1.4f);
            DrawText(g, "Очистить", 11.5f, FontStyle.Bold, chov ? Color.FromArgb(255, 255, 196, 196) : MutedCol, cr, StringAlignment.Center, StringAlignment.Center, false);

            // CD-панель из 10 слотов
            DrawText(g, "КУЛДАУНЫ СПОСОБНОСТЕЙ", 12f, FontStyle.Bold, Color.FromArgb(255, 196, 204, 226), new RectangleF(382, 372, 400, 22), StringAlignment.Near, StringAlignment.Center, false);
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
                FillRound(g, r, 9f, active ? OrangeCol : (hover ? RowHoverCol : RowCol));
                if (!active) StrokeRound(g, r, 9f, Color.FromArgb(255, 68, 74, 98), 1.4f);
                DrawText(g, (s + 1).ToString(), 28f, FontStyle.Bold, active ? Color.FromArgb(255, 24, 25, 30) : TextCol, r, StringAlignment.Center, StringAlignment.Center, false);
                return;
            }
            if (InvokerComboCatalog.IsItem(key))
            {
                FillRound(g, r, 9f, active ? Color.FromArgb(255, 70, 50, 26) : RowCol);
                StrokeRound(g, r, 9f, active ? OrangeCol : (key == InvokerComboCatalog.ItemEul ? CyanCol : GreenCol), active ? 3f : 1.8f);
                Bitmap icon = key == InvokerComboCatalog.ItemEul
                    ? GetIcon(InvokerComboAssets.EulBase64, ref _eulIcon)
                    : GetIcon(InvokerComboAssets.RefresherBase64, ref _refresherIcon);
                if (icon != null)
                {
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(icon, new RectangleF(r.X + 3f, r.Y + 3f, r.Width - 6f, r.Height - 6f));
                    }
                }
                else
                {
                    DrawText(g, InvokerComboCatalog.Abbrev(key), 10f, FontStyle.Bold, TextCol, r, StringAlignment.Center, StringAlignment.Center, true);
                }
                DrawText(g, (s + 1).ToString(), 8.5f, FontStyle.Bold, active ? Color.FromArgb(255, 25, 25, 30) : MutedCol, new RectangleF(r.X + 4f, r.Y + 2f, 14f, 12f), StringAlignment.Near, StringAlignment.Center, false);
                return;
            }
            string recipe = InvokerComboCatalog.Recipe(key);
            Color kc = RecipeColor(recipe);
            if (active)
            {
                FillRound(g, r, 9f, OrangeCol);
                DrawText(g, InvokerComboCatalog.Abbrev(key), 11.5f, FontStyle.Bold, Color.FromArgb(255, 24, 25, 30), new RectangleF(r.X, r.Y + 6f, r.Width, 24f), StringAlignment.Center, StringAlignment.Center, true);
                DrawText(g, recipe, 8.5f, FontStyle.Bold, Color.FromArgb(255, 55, 40, 22), new RectangleF(r.X, r.Y + 28f, r.Width, 14f), StringAlignment.Center, StringAlignment.Center, false);
            }
            else
            {
                FillRound(g, r, 9f, hover ? RowHoverCol : RowCol);
                StrokeRound(g, r, 9f, Color.FromArgb(220, kc.R, kc.G, kc.B), 1.8f);
                DrawText(g, InvokerComboCatalog.Abbrev(key), 11.5f, FontStyle.Bold, TextCol, new RectangleF(r.X, r.Y + 6f, r.Width, 24f), StringAlignment.Center, StringAlignment.Center, true);
                DrawText(g, recipe, 8.5f, FontStyle.Bold, kc, new RectangleF(r.X, r.Y + 28f, r.Width, 14f), StringAlignment.Center, StringAlignment.Center, false);
            }
        }

        private void DrawItemButton(Graphics g, RectangleF r, string id, string line1, string line2, Bitmap icon)
        {
            bool hover = _hover == id;
            FillRound(g, r, 10f, hover ? RowHoverCol : RowCol);
            StrokeRound(g, r, 10f, hover ? OrangeCol : Color.FromArgb(255, 58, 62, 82), hover ? 1.8f : 1.2f);
            if (icon != null)
                g.DrawImage(icon, new RectangleF(r.X + 7f, r.Y + 7f, 40f, 40f));
            float tx = icon != null ? r.X + 52f : r.X + 10f;
            DrawText(g, line1, 11f, FontStyle.Bold, TextCol, new RectangleF(tx, r.Y + 7f, r.Right - tx - 6f, 20f), StringAlignment.Near, StringAlignment.Center, true);
            DrawText(g, line2, 10.5f, FontStyle.Regular, MutedCol, new RectangleF(tx, r.Y + 26f, r.Right - tx - 6f, 20f), StringAlignment.Near, StringAlignment.Center, true);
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
            FillRound(g, r, 6f, fill);
            Color border;
            if (prepared) border = GreenCol;
            else if (selected) border = OrangeCol;
            else if (cooling) border = Color.FromArgb(255, 105, 86, 72);
            else border = Color.FromArgb(200, CyanCol.R, CyanCol.G, CyanCol.B);
            if (!prepared && !selected && !cooling)
            {
                // Плавный градиент по ряду слотов: cyan → pink → orange
                float t = _spells.Count > 1 ? i / (float)(_spells.Count - 1) : 0f;
                Color a = t < 0.5f ? Blend(CyanCol, PinkCol, t * 2f) : Blend(PinkCol, ExortCol, (t - 0.5f) * 2f);
                border = a;
            }
            StrokeRound(g, r, 6f, border, prepared || selected ? 2.2f : 1.6f);
            DrawText(g, def.Abbrev, 9.5f, FontStyle.Bold, prepared ? GreenCol : TextCol, new RectangleF(r.X, r.Y + 2f, r.Width, 18f), StringAlignment.Center, StringAlignment.Center, true);
            if (cooling)
            {
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(120, 12, 13, 18)))
                    g.FillRectangle(dim, r.X + 2f, r.Y + 19f, r.Width - 4f, r.Height - 21f);
                DrawText(g, ((int)Math.Ceiling(cd.Remaining)).ToString(), 15f, FontStyle.Bold, OrangeCol, new RectangleF(r.X, r.Y + 18f, r.Width, 28f), StringAlignment.Center, StringAlignment.Center, false);
            }
            else if (prepared)
            {
                DrawText(g, "OK", 8.5f, FontStyle.Bold, GreenCol, new RectangleF(r.X, r.Y + 20f, r.Width, 24f), StringAlignment.Center, StringAlignment.Center, false);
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

        private void DrawHint(Graphics g)
        {
            DrawText(g, "Клик: слот 1–6 → способность или Eul/Refresher · ПКМ по слоту — очистить · «+» — вставить выбранное",
                10.2f, FontStyle.Regular, Color.FromArgb(255, 178, 188, 214), new RectangleF(18, 510, 764, 20), StringAlignment.Center, StringAlignment.Center, true);
            DrawText(g, "Авто-переключатель: после каста подсветка сама перейдёт к следующему шагу и затем к следующему комбо · оранжевый слот — активный шаг",
                10.2f, FontStyle.Regular, Color.FromArgb(255, 150, 160, 188), new RectangleF(18, 532, 764, 20), StringAlignment.Center, StringAlignment.Center, true);
        }
    }
}
