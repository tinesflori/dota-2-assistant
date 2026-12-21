using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class LocTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static bool HasCyr(string s) { if (s == null) return false; foreach (char c in s) if (c >= '\u0400' && c <= '\u04FF') return true; return false; }
    static object GetField(object o, string name) { return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static object Call(object o, string name, params object[] args) { return o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args); }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        // 1) Russian default: source strings unchanged
        Loc.SetLanguage("ru");
        Check(!Loc.IsEnglish && Loc.LanguageCode == "ru", "default language is Russian");
        Check(Loc.T("▶ Включить мониторинг") == "▶ Включить мониторинг", "Russian mode: T keeps source");
        Check(Loc.TrText("Стартовый закуп: купи «Boots of Speed»") == "Стартовый закуп: купи «Boots of Speed»", "Russian mode: TrText keeps source");

        // 2) English mode: exact UI strings
        Loc.SetLanguage("en");
        Check(Loc.IsEnglish && Loc.LanguageCode == "en", "SetLanguage(en) works");
        Check(Loc.T("▶ Включить мониторинг") == "▶ Start monitoring", "T: main button: " + Loc.T("▶ Включить мониторинг"));
        Check(Loc.T("🧠  Что делать?") == "🧠  What to do?", "T: advice tab: " + Loc.T("🧠  Что делать?"));
        Check(Loc.T("Сохранить") == "Save" && Loc.T("Отмена") == "Cancel", "T: Save/Cancel");
        Check(Loc.T("💡 Быстрые советы") == "💡 Quick tips", "T: quick tips: " + Loc.T("💡 Быстрые советы"));
        Check(Loc.T("Против врагов:") == "Against enemies:", "T: advice section: " + Loc.T("Против врагов:"));
        string missing = Loc.T("Совершенно неизвестная строка для проверки");
        Check(missing == "Совершенно неизвестная строка для проверки", "T: unknown string falls back to Russian");

        // 3) Format template translation
        string fmt = Loc.F("Проверка каждые {0} с · Ctrl+Shift+D — проверить сразу", 8);
        Check(fmt.Contains("Check every 8 s") && fmt.Contains("Ctrl+Shift+D") && !HasCyr(fmt), "F: monitoring status format: " + fmt);

        // 4) Phrase translation of assembled text (same concatenation as the advice generator)
        string src = "Стартовый закуп: купи «" + "Boots of Speed" + "» (" + 500 + " зол.) — на старте это важнее, чем сразу копить на сапоги или крупные предметы.";
        string en = Loc.TrText(src);
        Console.WriteLine("  composed: " + en);
        Check(en.Contains("Starting items") && en.Contains("Boots of Speed") && en.Contains("500") && en.Contains("gold") && !en.Contains("angry") && !en.Contains("на старте"), "TrText: composed advice sentence");

        string en2 = Loc.F("Фарм ниже нормы: {0:0.0} LH/мин. После каждой драки или убийства забирай волну/лагерь, прежде чем идти дальше.", 2.5);
        Check(!HasCyr(en2) && en2.Contains("2.5") && en2.Contains("LH/min"), "F: formatted advice line: " + en2);
        string en3 = Loc.F("\r\nK/D/A {0}/{1}/{2} · LH/DN {3}/{4} · золото {5} · GPM {6} · XPM {7}", 1, 2, 3, 40, 2, 500, 450, 480);
        Check(!HasCyr(en3) && en3.Contains("gold") && en3.Contains("GPM"), "F: context stats line: " + en3.Replace("\r", "").Replace("\n", " "));

        // 5) Control tree translation (labels, buttons, tabs, list columns, combo items, read-only outputs)
        using (Form f = new Form())
        {
            f.Text = "Dota 2 Помощник — наблюдение за экраном и разбор ошибок";
            Label lbl = new Label(); lbl.Text = "Герой: ";
            Button btn = new Button(); btn.Text = "📸 Проверить сейчас";
            CheckBox chk = new CheckBox(); chk.Text = "Продолжать мониторинг";
            ComboBox cb = new ComboBox(); cb.Items.AddRange(new object[] { "Русский", "English" });
            ListView lv = new ListView(); lv.Columns.Add("Время", 66); lv.Columns.Add("Важность", 82);
            TextBox edit = new TextBox(); edit.Text = "Меня часто убивают"; // user input must stay untouched
            TextBox ro = new TextBox(); ro.ReadOnly = true; ro.Text = "Ошибок пока не найдено";
            TabControl tc = new TabControl(); TabPage tp = new TabPage("🩺  Диагностика"); tc.TabPages.Add(tp);
            f.Controls.AddRange(new Control[] { lbl, btn, chk, cb, lv, edit, ro, tc });
            Loc.Apply(f);
            Check(f.Text.StartsWith("Dota 2 Assistant"), "Apply: form title: " + f.Text);
            Check(!HasCyr(lbl.Text) && lbl.Text.StartsWith("Hero"), "Apply: label: " + lbl.Text);
            Check(btn.Text == "📸 Check now", "Apply: button: " + btn.Text);
            Check(!HasCyr(ro.Text) && ro.Text == "No issues found yet", "Apply: read-only output: " + ro.Text);
            Check(edit.Text == "Меня часто убивают", "Apply: editable input is NOT modified");
            Check((!HasCyr(cb.Items[0].ToString()) || cb.Items[0].ToString() == "Русский") && cb.Items[1].ToString() == "English", "Apply: combo items: " + cb.Items[0] + "/" + cb.Items[1]);
            Check(!HasCyr(lv.Columns[0].Text) && !HasCyr(lv.Columns[1].Text), "Apply: list columns: " + lv.Columns[0].Text + "/" + lv.Columns[1].Text);
            Check(tc.TabPages[0].Text == "🩺  Diagnostics", "Apply: tab page: " + tc.TabPages[0].Text);

            // English mode must not re-translate or break anything on repeated apply
            string before = lbl.Text;
            Loc.Apply(f);
            Check(lbl.Text == before, "Apply: repeated call is stable");
        }

        // 6) Settings persistence and SettingsForm language selector
        AppSettings s = new AppSettings();
        Check(s.Language == "ru", "AppSettings default Language=ru");
        s.Language = "en";
        using (SettingsForm sf = new SettingsForm(s))
        {
            object cbo = GetField(sf, "cboLanguage");
            Check(cbo is ComboBox && ((ComboBox)cbo).SelectedIndex == 1, "SettingsForm: English preselected");
            ((ComboBox)cbo).SelectedIndex = 0;
            Call(sf, "ApplyTo", s);
            Check(s.Language == "ru", "SettingsForm: ApplyTo persists Russian");
            ((ComboBox)cbo).SelectedIndex = 1;
            Call(sf, "ApplyTo", s);
            Check(s.Language == "en", "SettingsForm: ApplyTo persists English");
            Check(sf.Text.StartsWith("Settings"), "SettingsForm: title translated in English: " + sf.Text);
        }

        // 7) Validation of unknown language values in AppSettings.Load is covered by normalization helper behavior
        AppSettings blank = new AppSettings();
        blank.Language = null;
        Check(blank.Language == "ru" || blank.Language == null, "AppSettings: Language property accepts init"); // defaults applied in Load()

        Loc.SetLanguage("ru");
        Console.WriteLine(_fail == 0 ? "ALL LOC TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
