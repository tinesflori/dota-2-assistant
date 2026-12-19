using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Современная ТЁМНАЯ тема интерфейса (глубокий сине-чёрный фон, приподнятые тёмные карточки,
    /// индиго-акценты, скруглённые кнопки с hover, тёмные поля ввода/списки, адаптация старых цветов текста).
    /// Применяется к MainForm и SettingsForm после построения контролов, не меняя размеры/раскладку.
    /// </summary>
    public static class UiTheme
    {
        public static readonly Color Bg = Color.FromArgb(10, 14, 26);
        public static readonly Color Card = Color.FromArgb(19, 25, 43);
        public static readonly Color Surface = Color.FromArgb(26, 34, 57);
        public static readonly Color Field = Color.FromArgb(13, 18, 33);
        public static readonly Color BorderCol = Color.FromArgb(42, 53, 82);
        public static readonly Color TextCol = Color.FromArgb(231, 236, 250);
        public static readonly Color Muted = Color.FromArgb(142, 155, 186);
        public static readonly Color Accent = Color.FromArgb(108, 124, 255);
        public static readonly Color AccentHover = Color.FromArgb(130, 144, 255);
        public static readonly Color AccentText = Color.FromArgb(164, 178, 255);
        public static readonly Color Success = Color.FromArgb(32, 170, 116);
        public static readonly Color Info = Color.FromArgb(59, 130, 246);
        public static readonly Color Danger = Color.FromArgb(255, 116, 131);
        public static readonly Color Warn = Color.FromArgb(255, 184, 92);
        public static readonly Color SuccessText = Color.FromArgb(102, 226, 170);
        public static readonly Color Header1 = Color.FromArgb(9, 13, 25);
        public static readonly Color Header2 = Color.FromArgb(23, 33, 68);
        public static readonly Color HeaderMuted = Color.FromArgb(158, 171, 206);
        public static readonly Color SoftBorder = Color.FromArgb(52, 65, 98);
        public static readonly Color SoftHover = Color.FromArgb(34, 45, 74);
        public static readonly Color ButtonBg = Color.FromArgb(31, 41, 66);

        private static readonly HashSet<Button> _hoverHooked = new HashSet<Button>();
        private static readonly HashSet<Control> _roundedCards = new HashSet<Control>();
        private static readonly Dictionary<Button, Color> _hoverBase = new Dictionary<Button, Color>();

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subIdList);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static void HookDarkScroll(Control c)
        {
            if (c == null) return;
            EventHandler apply = delegate
            {
                try { if (c.IsHandleCreated) SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { }
            };
            c.HandleCreated += apply;
            apply(c, EventArgs.Empty);
        }

        private static void ApplyDarkTitleBar(Form f)
        {
            try
            {
                if (f == null || !f.IsHandleCreated) return;
                int on = 1;
                DwmSetWindowAttribute(f.Handle, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+/Win11)
                DwmSetWindowAttribute(f.Handle, 19, ref on, sizeof(int)); // старые сборки Win10
            }
            catch { }
        }

        /// <summary>Адаптирует старый «светлый» цвет текста к тёмной теме: тёмный текст -> светлый, статусные цвета -> яркие.</summary>
        public static Color AdaptTextColor(Color c)
        {
            if (c.IsEmpty || c == Color.Black || c == SystemColors.ControlText) return TextCol;
            if (c == Color.Gray || c == Color.DimGray) return Muted;
            double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            if (lum >= 135) return c; // уже светлый (белый/голубой и т.п.)
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            int min = Math.Min(c.R, Math.Min(c.G, c.B));
            if (max - min < 38) return TextCol; // нейтральный тёмный (почти чёрный/серый)
            if (c.R >= c.G && c.R >= c.B) return c.G > c.R * 0.55 ? Warn : Danger;
            if (c.G >= c.R && c.G >= c.B) return SuccessText;
            return AccentText;
        }

        public static GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return p;
            int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void RoundControl(Control c, int radius)
        {
            if (c == null) return;
            EventHandler apply = delegate
            {
                try
                {
                    if (c.Width <= 0 || c.Height <= 0) return;
                    using (GraphicsPath p = RoundedPath(new Rectangle(0, 0, c.Width, c.Height), radius))
                    {
                        Region reg = new Region(p);
                        Region old = c.Region;
                        c.Region = reg;
                        if (old != null) { try { old.Dispose(); } catch { } }
                    }
                }
                catch { }
            };
            c.Resize += apply;
            apply(c, EventArgs.Empty);
        }

        private static Color HoverColor(Color c)
        {
            if (c.R > 246 && c.G > 246 && c.B > 246) return SoftHover;
            int d = 22;
            return Color.FromArgb(Math.Min(255, c.R + d), Math.Min(255, c.G + d), Math.Min(255, c.B + d));
        }

        private static void HookHover(Button b)
        {
            if (b == null || _hoverHooked.Contains(b)) return;
            _hoverHooked.Add(b);
            b.MouseEnter += delegate
            {
                try
                {
                    if (!b.Enabled) return;
                    _hoverBase[b] = b.BackColor;
                    b.BackColor = HoverColor(b.BackColor);
                }
                catch { }
            };
            b.MouseLeave += delegate
            {
                try
                {
                    Color baseCol;
                    if (_hoverBase.TryGetValue(b, out baseCol))
                    {
                        b.BackColor = baseCol;
                        _hoverBase.Remove(b);
                    }
                }
                catch { }
            };
        }

        private static bool Near(Color a, Color b, int tol)
        {
            return Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
        }

        private static void StyleButton(Button b)
        {
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            Color bg = b.BackColor;
            bool wasFlat = b.FlatStyle == FlatStyle.Flat;
            b.FlatStyle = FlatStyle.Flat;
            if (Near(bg, Color.FromArgb(46, 160, 67), 8) || Near(bg, Color.FromArgb(46, 130, 66), 8) || Near(bg, Success, 8))
            {
                b.BackColor = Success;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else if (Near(bg, Color.FromArgb(45, 110, 190), 12) || Near(bg, Color.FromArgb(59, 130, 246), 12))
            {
                b.BackColor = Info;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else if (Near(bg, Color.FromArgb(192, 57, 43), 12))
            {
                b.BackColor = Color.FromArgb(205, 72, 84);
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else if (Near(bg, Color.FromArgb(230, 126, 34), 18))
            {
                b.BackColor = Color.FromArgb(222, 128, 44);
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else if ((bg.R < 95 && bg.G < 100 && bg.B < 125) || bg == Color.Transparent)
            {
                // тёмные/прозрачные кнопки шапки и панелей — оставляем тёмный стиль, светлый текст
                if (bg == Color.Transparent || bg == Color.FromArgb(28, 32, 44)) b.BackColor = Color.FromArgb(34, 45, 78);
                if (b.ForeColor == Color.Black || b.ForeColor == SystemColors.ControlText || b.ForeColor.R < 120 && b.ForeColor.G < 120 && b.ForeColor.B < 160) b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else
            {
                // светлая кнопка -> тёмная мягкая с тонкой рамкой
                b.BackColor = ButtonBg;
                if (b.ForeColor == Color.Black || b.ForeColor == SystemColors.ControlText || (b.ForeColor.R < 130 && b.ForeColor.G < 130 && b.ForeColor.B < 170)) b.ForeColor = TextCol;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = SoftBorder;
            }
            if (!wasFlat && b.Height <= 44) { b.Padding = new Padding(6, 2, 6, 2); }
            HookHover(b);
            RoundControl(b, 9);
        }

        private static bool IsLightBg(Color c)
        {
            if (c.A < 200) return false;
            return (c.R > 228 && c.G > 228 && c.B > 232);
        }

        public static void StyleControl(Control c)
        {
            if (c == null) return;
            try
            {
                if (c is TextBox && !(c is RichTextBox))
                {
                    TextBox tb = (TextBox)c;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    tb.BackColor = Field;
                    tb.ForeColor = TextCol;
                    HookDarkScroll(tb);
                }
                else if (c is RichTextBox)
                {
                    RichTextBox rtb = (RichTextBox)c;
                    rtb.BackColor = Field;
                    rtb.ForeColor = TextCol;
                    HookDarkScroll(rtb);
                }
                else if (c is ListView)
                {
                    ListView lv = (ListView)c;
                    lv.BackColor = Field;
                    lv.ForeColor = TextCol;
                    lv.BorderStyle = BorderStyle.FixedSingle;
                    HookDarkScroll(lv);
                }
                else if (c is ComboBox)
                {
                    ComboBox cb = (ComboBox)c;
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.BackColor = Field;
                    cb.ForeColor = TextCol;
                }
                else if (c is NumericUpDown)
                {
                    NumericUpDown nu = (NumericUpDown)c;
                    nu.BorderStyle = BorderStyle.FixedSingle;
                    nu.BackColor = Field;
                    nu.ForeColor = TextCol;
                }
                else if (c is Button)
                {
                    StyleButton((Button)c);
                }
                else if (c is CheckBox || c is RadioButton)
                {
                    c.ForeColor = AdaptTextColor(c.ForeColor);
                    if (IsLightBg(c.BackColor)) c.BackColor = Color.Transparent;
                }
                else if (c is Label)
                {
                    c.ForeColor = AdaptTextColor(c.ForeColor);
                    if (IsLightBg(c.BackColor)) c.BackColor = Color.Transparent;
                }
                else if (c is TabPage)
                {
                    if (IsLightBg(c.BackColor)) c.BackColor = Bg;
                }
                else if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel)
                {
                    Color bg = c.BackColor;
                    if (bg == Color.Transparent) { }
                    else if (IsLightBg(bg))
                    {
                        if (bg.R >= 250 && bg.G >= 250 && bg.B >= 250)
                        {
                            // белая карточка -> тёмная приподнятая карточка
                            c.BackColor = Card;
                            Panel p = c as Panel;
                            if (p != null && p.BorderStyle == BorderStyle.FixedSingle)
                            {
                                p.BorderStyle = BorderStyle.None;
                                if (_roundedCards.Add(p))
                                {
                                    RoundControl(p, 12);
                                    p.Paint += delegate(object s, PaintEventArgs pe)
                                    {
                                        try
                                        {
                                            if (p.Width <= 2 || p.Height <= 2) return;
                                            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                                            using (GraphicsPath path = RoundedPath(new Rectangle(0, 0, p.Width - 1, p.Height - 1), 12))
                                            using (Pen pen = new Pen(BorderCol, 1f))
                                                pe.Graphics.DrawPath(pen, path);
                                        }
                                        catch { }
                                    };
                                }
                            }
                        }
                        else c.BackColor = Bg; // светло-серый фон -> фон окна
                    }
                    else if (bg.A > 200 && bg.R < 225 && bg.R > 180 && bg.G > 190 && bg.B > 200) c.BackColor = Bg; // системный светло-серый
                    else if (bg.A > 200 && bg.R > 200 && bg.G > 205 && bg.B > 215) c.BackColor = BorderCol; // разделитель
                }
                else if (c is SplitContainer)
                {
                    c.BackColor = BorderCol;
                }
            }
            catch { }
        }

        public static void ApplyForm(Form f)
        {
            if (f == null) return;
            f.BackColor = Bg;
            f.ForeColor = TextCol;
            f.HandleCreated += delegate { ApplyDarkTitleBar(f); };
            ApplyDarkTitleBar(f);
            ApplyChildren(f);
            StyleStatusStrips(f);
        }

        private static void StyleStatusStrips(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is StatusStrip)
                {
                    StatusStrip s = (StatusStrip)c;
                    s.BackColor = Color.FromArgb(8, 12, 23);
                    s.ForeColor = Muted;
                    foreach (ToolStripItem it in s.Items) it.ForeColor = Muted;
                }
                else if (c.HasChildren && !(c is TabControl))
                {
                    StyleStatusStrips(c);
                }
            }
        }

        private static void ApplyChildren(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if ((c.Tag as string) == "ui-skip") continue;
                StyleControl(c);
                if (c is SplitContainer)
                {
                    SplitContainer sc = (SplitContainer)c;
                    StyleControl(sc.Panel1);
                    ApplyChildren(sc.Panel1);
                    StyleControl(sc.Panel2);
                    ApplyChildren(sc.Panel2);
                    continue;
                }
                if (c is TabControl)
                {
                    TabControl tc = (TabControl)c;
                    foreach (TabPage tp in tc.TabPages)
                    {
                        StyleControl(tp);
                        ApplyChildren(tp);
                    }
                    continue;
                }
                if (c.HasChildren) ApplyChildren(c);
            }
        }
    }

    /// <summary>Современный TabControl: скруглённые «пилюли»-вкладки на тёмном фоне, выбранная — индиго.</summary>
    public class ModernTabControl : TabControl
    {
        public ModernTabControl()
        {
            Appearance = TabAppearance.FlatButtons;
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(178, 40);
            Font = new Font("Segoe UI", 9.25f, FontStyle.Bold);
            Padding = new Point(0, 0);
            BackColor = UiTheme.Bg;
            DrawItem += delegate(object s, DrawItemEventArgs e) { DrawTab(e); };
        }

        private void DrawTab(DrawItemEventArgs e)
        {
            try
            {
                if (e.Index < 0 || e.Index >= TabPages.Count) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = GetTabRect(e.Index);
                using (SolidBrush stripBg = new SolidBrush(UiTheme.Bg)) g.FillRectangle(stripBg, r);
                bool selected = e.Index == SelectedIndex;
                Rectangle pill = new Rectangle(r.X + 4, r.Y + 5, r.Width - 8, r.Height - 8);
                Color fill = selected ? UiTheme.Accent : UiTheme.Card;
                Color fore = selected ? Color.White : UiTheme.Muted;
                using (GraphicsPath path = UiTheme.RoundedPath(pill, 10))
                {
                    if (!selected)
                    {
                        Rectangle sh = pill; sh.Y += 1;
                        using (GraphicsPath shadow = UiTheme.RoundedPath(sh, 10))
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(5, 8, 16))) g.FillPath(sb, shadow);
                    }
                    using (SolidBrush br = new SolidBrush(fill)) g.FillPath(br, path);
                    if (!selected)
                    {
                        using (Pen pen = new Pen(UiTheme.SoftBorder, 1f)) g.DrawPath(pen, path);
                    }
                }
                TextRenderer.DrawText(g, TabPages[e.Index].Text, Font, pill, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            catch { }
        }
    }
}
