using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Lightweight local localization layer. Russian remains the source language of the code base;
    /// when English is selected, exact dictionary lookups plus phrase replacement translate UI texts,
    /// advice, overlay labels and dialog messages. Works fully offline (no network, no AI).
    /// </summary>
    public static class Loc
    {
        private static volatile bool _en;
        private static readonly Dictionary<string, string> Map = LocEnglishData.Map;
        private static Regex _phraseRegex;
        private static readonly object PhraseLock = new object();
        private static bool _autoInstalled;
        private static int _lastSweepTick;
        private static System.Windows.Forms.Timer _autoTimer;
        private static readonly ConditionalWeakTable<Control, SeenText> Seen = new ConditionalWeakTable<Control, SeenText>();

        private sealed class SeenText { public string Value; }

        public static bool IsEnglish { get { return _en; } }
        public static string LanguageCode { get { return _en ? "en" : "ru"; } }

        public static void SetLanguage(string lang)
        {
            _en = string.Equals((lang ?? "").Trim(), "en", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasCyrillic(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u0400' && c <= '\u04FF') return true;
            }
            return false;
        }

        /// <summary>Exact translation of a Russian UI string. Returns the source string for unknown strings / Russian UI.</summary>
        public static string T(string ru)
        {
            if (!_en || string.IsNullOrEmpty(ru) || !HasCyrillic(ru)) return ru;
            string en;
            if (Map.TryGetValue(ru, out en) && !string.IsNullOrEmpty(en)) return en;
            return ru;
        }

        /// <summary>Formats a Russian format string after translating its template (keeps {0} placeholders intact).</summary>
        public static string F(string ruFormat, params object[] args)
        {
            string fmt = T(ruFormat);
            if (args == null || args.Length == 0) return fmt;
            try { return string.Format(CultureInfo.InvariantCulture, fmt, args); }
            catch { return fmt; }
        }

        private static void EnsurePhrases()
        {
            if (_phraseRegex != null) return;
            lock (PhraseLock)
            {
                if (_phraseRegex != null) return;
                List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
                foreach (KeyValuePair<string, string> kv in Map)
                {
                    string k = kv.Key;
                    if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(kv.Value)) continue;
                    if (k.Length < 3 || !HasCyrillic(k)) continue;
                    if (k.IndexOf('{') >= 0 || k.IndexOf('}') >= 0) continue; // format templates are handled by T()/F()
                    if (k.IndexOf('\0') >= 0) continue;
                    list.Add(kv);
                }
                list.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
                {
                    int c = b.Key.Length.CompareTo(a.Key.Length);
                    if (c != 0) return c;
                    return string.CompareOrdinal(a.Key, b.Key);
                });
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < list.Count; i++)
                {
                    string k = list[i].Key;
                    if (i > 0) sb.Append('|');
                    bool leftBound = char.IsLetterOrDigit(k[0]);
                    bool rightBound = char.IsLetterOrDigit(k[k.Length - 1]);
                    if (leftBound) sb.Append("(?<![\\p{L}\\p{N}])");
                    sb.Append(Regex.Escape(k));
                    if (rightBound) sb.Append("(?![\\p{L}\\p{N}])");
                }
                _phraseRegex = new Regex(sb.ToString(), RegexOptions.Compiled | RegexOptions.CultureInvariant);
            }
        }

        /// <summary>Translates arbitrary displayed text: exact lookup, otherwise safe phrase replacement over known UI phrases.</summary>
        public static string TrText(string text)
        {
            if (!_en || string.IsNullOrEmpty(text) || !HasCyrillic(text)) return text;
            string exact;
            if (Map.TryGetValue(text, out exact) && !string.IsNullOrEmpty(exact)) return exact;
            try
            {
                EnsurePhrases();
                return _phraseRegex.Replace(text, delegate(Match m)
                {
                    string en;
                    if (Map.TryGetValue(m.Value, out en) && !string.IsNullOrEmpty(en)) return en;
                    return m.Value;
                });
            }
            catch { return text; }
        }

        private static void TranslateOwnText(Control c)
        {
            try
            {
                if (c == null || c.IsDisposed) return;
                if (string.Equals(c.Tag as string, "loc-skip", StringComparison.Ordinal)) return;
                string text = c.Text;
                if (string.IsNullOrEmpty(text) || !HasCyrillic(text)) return;

                TextBoxBase tb = c as TextBoxBase;
                if (tb != null)
                {
                    bool readOnly = (tb is TextBox) ? ((TextBox)tb).ReadOnly : ((RichTextBox)tb).ReadOnly;
                    if (!readOnly) return; // never touch user-editable input
                }
                if (c is ComboBox) return; // items handled separately

                SeenText seen;
                if (Seen.TryGetValue(c, out seen) && string.Equals(seen.Value, text, StringComparison.Ordinal)) return;
                string tr = TrText(text);
                if (seen == null) { seen = new SeenText(); Seen.Add(c, seen); }
                seen.Value = tr;
                if (!string.Equals(tr, text, StringComparison.Ordinal)) c.Text = tr;
            }
            catch { }
        }

        private static void TranslateToolStripItems(ToolStripItemCollection items)
        {
            if (items == null) return;
            foreach (ToolStripItem it in items)
            {
                try
                {
                    if (it == null) continue;
                    if (!string.IsNullOrEmpty(it.Text) && HasCyrillic(it.Text))
                    {
                        string tr = TrText(it.Text);
                        if (!string.Equals(tr, it.Text, StringComparison.Ordinal)) it.Text = tr;
                    }
                    ToolStripDropDownItem dd = it as ToolStripDropDownItem;
                    if (dd != null && dd.HasDropDownItems) TranslateToolStripItems(dd.DropDownItems);
                }
                catch { }
            }
        }

        private static void TranslateComboItems(ComboBox cb)
        {
            try
            {
                for (int i = 0; i < cb.Items.Count; i++)
                {
                    string s = cb.Items[i] as string;
                    if (string.IsNullOrEmpty(s) || !HasCyrillic(s)) continue;
                    string tr = TrText(s);
                    if (!string.Equals(tr, s, StringComparison.Ordinal)) cb.Items[i] = tr;
                }
            }
            catch { }
        }

        private static void Walk(Control c, bool includeCombos)
        {
            if (c == null || c.IsDisposed) return;
            TranslateOwnText(c);
            try
            {
                ListView lv = c as ListView;
                if (lv != null)
                {
                    foreach (ColumnHeader ch in lv.Columns)
                    {
                        if (!string.IsNullOrEmpty(ch.Text) && HasCyrillic(ch.Text))
                        {
                            string tr = TrText(ch.Text);
                            if (!string.Equals(tr, ch.Text, StringComparison.Ordinal)) ch.Text = tr;
                        }
                    }
                    if (lv.Items.Count > 0 && lv.Items.Count <= 400)
                    {
                        foreach (ListViewItem it in lv.Items)
                        {
                            TranslateLvSubItem(it);
                            foreach (ListViewItem.ListViewSubItem si in it.SubItems) TranslateLvSubItem(si);
                        }
                    }
                }
                ComboBox cb = c as ComboBox;
                if (cb != null && includeCombos) TranslateComboItems(cb);
                ToolStrip ts = c as ToolStrip;
                if (ts != null) TranslateToolStripItems(ts.Items);
                foreach (Control child in c.Controls) Walk(child, includeCombos);
            }
            catch { }
        }

        private static void TranslateLvSubItem(ListViewItem.ListViewSubItem si)
        {
            try
            {
                if (si == null) return;
                string s = si.Text;
                if (string.IsNullOrEmpty(s) || !HasCyrillic(s)) return;
                string tr = TrText(s);
                if (!string.Equals(tr, s, StringComparison.Ordinal)) si.Text = tr;
            }
            catch { }
        }

        private static void TranslateLvSubItem(ListViewItem it)
        {
            try
            {
                if (it == null) return;
                string s = it.Text;
                if (string.IsNullOrEmpty(s) || !HasCyrillic(s)) return;
                string tr = TrText(s);
                if (!string.Equals(tr, s, StringComparison.Ordinal)) it.Text = tr;
            }
            catch { }
        }

        /// <summary>Translates a control tree (form, dialog, menu strip) in English mode. Safe to call repeatedly.</summary>
        public static void Apply(Control root)
        {
            if (!_en || root == null) return;
            try { Walk(root, true); } catch { }
        }

        /// <summary>Installs periodic translation of controls of any open form (including dynamic updates).</summary>
        public static void InstallAutoTranslate()
        {
            if (_autoInstalled) return;
            _autoInstalled = true;
            try
            {
                Application.Idle += delegate { SweepOpenForms(); };
            }
            catch { }
            try
            {
                _autoTimer = new System.Windows.Forms.Timer();
                _autoTimer.Interval = 300;
                _autoTimer.Tick += delegate { SweepOpenForms(); };
                _autoTimer.Enabled = true;
            }
            catch { }
        }

        private static void SweepOpenForms()
        {
            if (!_en) return;
            int now = Environment.TickCount;
            if (unchecked(now - _lastSweepTick) < 150) return;
            _lastSweepTick = now;
            try
            {
                FormCollection forms = Application.OpenForms;
                for (int i = 0; i < forms.Count; i++)
                {
                    Form f = forms[i];
                    if (f != null && !f.IsDisposed && f.Visible) Apply(f);
                }
            }
            catch { }
        }

        // ---------------- MessageBox wrappers (translate text + caption, keep buttons native) ----------------

        public static DialogResult Msg(string text)
        {
            return MessageBox.Show(TrText(text));
        }

        public static DialogResult Msg(IWin32Window owner, string text)
        {
            return MessageBox.Show(owner, TrText(text));
        }

        public static DialogResult Msg(string text, string caption)
        {
            return MessageBox.Show(TrText(text), T(caption));
        }

        public static DialogResult Msg(IWin32Window owner, string text, string caption)
        {
            return MessageBox.Show(owner, TrText(text), T(caption));
        }

        public static DialogResult Msg(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return MessageBox.Show(TrText(text), T(caption), buttons, icon);
        }

        public static DialogResult Msg(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return MessageBox.Show(owner, TrText(text), T(caption), buttons, icon);
        }

        public static DialogResult Msg(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        {
            return MessageBox.Show(owner, TrText(text), T(caption), buttons, icon, defaultButton);
        }

        public static DialogResult Msg(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, MessageBoxOptions options)
        {
            return MessageBox.Show(owner, TrText(text), T(caption), buttons, icon, defaultButton, options);
        }
    }
}
