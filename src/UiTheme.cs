using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Современная светлая тема интерфейса (мягкий фон, белые карточки со скруглёнными углами,
    /// индиго-акценты, тёмная «шапка» с градиентом, скруглённые кнопки с hover-эффектом).
    /// Применяется к MainForm и SettingsForm после построения контролов, не меняя размеры/раскладку.
    /// </summary>
    public static class UiTheme
    {
        public static readonly Color Bg = Color.FromArgb(238, 241, 248);
        public static readonly Color Card = Color.White;
        public static readonly Color Field = Color.FromArgb(250, 251, 254);
        public static readonly Color BorderCol = Color.FromArgb(220, 226, 240);
        public static readonly Color TextCol = Color.FromArgb(27, 34, 56);
        public static readonly Color Muted = Color.FromArgb(107, 118, 144);
        public static readonly Color Accent = Color.FromArgb(91, 108, 249);
        public static readonly Color AccentHover = Color.FromArgb(72, 88, 230);
        public static readonly Color Success = Color.FromArgb(45, 190, 126);
        public static readonly Color Info = Color.FromArgb(59, 130, 246);
        public static readonly Color Header1 = Color.FromArgb(18, 24, 44);
        public static readonly Color Header2 = Color.FromArgb(30, 40, 76);
        public static readonly Color HeaderMuted = Color.FromArgb(160, 173, 208);
        public static readonly Color SoftBorder = Color.FromArgb(210, 219, 238);
        public static readonly Color SoftHover = Color.FromArgb(233, 239, 252);

        private static readonly HashSet<Button> _hoverHooked = new HashSet<Button>();
        private static readonly HashSet<Control> _roundedCards = new HashSet<Control>();
        private static readonly Dictionary<Button, Color> _hoverBase = new Dictionary<Button, Color>();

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

        private static void StyleButton(Button b)
        {
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            Color bg = b.BackColor;
            bool wasFlat = b.FlatStyle == FlatStyle.Flat;
            b.FlatStyle = FlatStyle.Flat;
            if (bg == Color.FromArgb(46, 160, 67) || bg == Color.FromArgb(46, 130, 66) || bg == Success)
            {
                b.BackColor = Success;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else if (bg == Color.FromArgb(45, 110, 190) || bg == Color.FromArgb(72, 80, 104) || bg == Color.FromArgb(48, 58, 84) || bg == Color.FromArgb(28, 32, 44) || bg == Color.FromArgb(230, 126, 34))
            {
                // цветные/тёмные кнопки шапки — оставляем их цвет (он может меняться из кода), только плоский стиль и скругление
                if (bg == Color.FromArgb(45, 110, 190)) b.BackColor = Info;
                if (b.ForeColor == Color.Black || b.ForeColor == SystemColors.ControlText) b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else
            {
                // светлая кнопка (в т.ч. старая объёмная) -> современная белая с тонкой рамкой
                b.BackColor = Color.White;
                bool darkFore = b.ForeColor == Color.Black || b.ForeColor == SystemColors.ControlText || (b.ForeColor.R < 120 && b.ForeColor.G < 120 && b.ForeColor.B < 150);
                if (darkFore) b.ForeColor = TextCol;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = SoftBorder;
            }
            if (!wasFlat && b.Height <= 44) { b.Padding = new Padding(6, 2, 6, 2); }
            HookHover(b);
            RoundControl(b, 9);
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
                }
                else if (c is RichTextBox)
                {
                    RichTextBox rtb = (RichTextBox)c;
                    rtb.BackColor = Color.White;
                    rtb.ForeColor = TextCol;
                }
                else if (c is ListView)
                {
                    ListView lv = (ListView)c;
                    lv.BackColor = Color.White;
                    lv.ForeColor = TextCol;
                    lv.BorderStyle = BorderStyle.FixedSingle;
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
                    c.ForeColor = TextCol;
                    if (c.BackColor == Color.White) c.BackColor = Color.Transparent;
                }
                else if (c is Label)
                {
                    Color fc = c.ForeColor;
                    if (fc == SystemColors.ControlText || fc == Color.Black) c.ForeColor = TextCol;
                    else if (fc == Color.DimGray || fc == Color.Gray) c.ForeColor = Muted;
                    else if (fc.R < 110 && fc.G < 110 && fc.B < 150)
                    {
                        // тёмно-синие заголовки секций -> индиго-акцент, прочий тёмный текст -> основной цвет
                        if (fc.B > fc.R + 25 && c.Font != null && c.Font.Bold) c.ForeColor = Color.FromArgb(64, 78, 200);
                        else c.ForeColor = TextCol;
                    }
                }
                else if (c is TabPage)
                {
                    Color bg = c.BackColor;
                    if (bg == Color.FromArgb(245, 246, 250) || bg == Color.FromArgb(232, 235, 242)) c.BackColor = Bg;
                }
                else if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel)
                {
                    Color bg = c.BackColor;
                    if (bg == Color.FromArgb(245, 246, 250) || bg == Color.FromArgb(232, 235, 242)) c.BackColor = Bg;
                    else if (bg == Color.FromArgb(215, 219, 230)) c.BackColor = BorderCol;
                    else if (bg == Color.White)
                    {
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
                    s.BackColor = Color.FromArgb(249, 250, 253);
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

    /// <summary>Современный TabControl: скруглённые «пилюли»-вкладки на мягком фоне, выбранная — индиго.</summary>
    public class ModernTabControl : TabControl
    {
        public ModernTabControl()
        {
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
                Color fill = selected ? UiTheme.Accent : Color.White;
                Color fore = selected ? Color.White : Color.FromArgb(78, 91, 122);
                using (GraphicsPath path = UiTheme.RoundedPath(pill, 10))
                {
                    if (!selected)
                    {
                        Rectangle sh = pill; sh.Y += 1;
                        using (GraphicsPath shadow = UiTheme.RoundedPath(sh, 10))
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(226, 231, 243))) g.FillPath(sb, shadow);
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
