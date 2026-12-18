using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    public class RuleAction
    {
        public string Label { get; set; }
        public string Type { get; set; }
        public string Value { get; set; }
    }

    public class Rule
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Severity { get; set; }
        public string Category { get; set; }
        public string[] Any { get; set; }
        public string[] All { get; set; }
        public string[] None { get; set; }
        public string Explanation { get; set; }
        public string[] Fixes { get; set; }
        public RuleAction[] Actions { get; set; }

        internal Regex[] AnyRx;
        internal Regex[] AllRx;
        internal Regex[] NoneRx;

        public int SeverityRank
        {
            get
            {
                string s = (Severity ?? "").ToLowerInvariant();
                if (s == "high") return 3;
                if (s == "medium") return 2;
                return 1;
            }
        }

        public string SeverityRu
        {
            get
            {
                if (SeverityRank == 3) return "Высокая";
                if (SeverityRank == 2) return "Средняя";
                return "Низкая";
            }
        }
    }

    public class RuleMatch
    {
        public Rule Rule;
        public string Evidence;
    }

    internal class RulesFile
    {
        public int Version { get; set; }
        public List<Rule> Rules { get; set; }
    }

    public class RuleEngine
    {
        private List<Rule> _rules = new List<Rule>();
        public List<Rule> Rules { get { return _rules; } }

        public static RuleEngine Load(string path, out string error)
        {
            error = "";
            RuleEngine engine = new RuleEngine();
            try
            {
                if (!File.Exists(path))
                {
                    error = "Файл правил не найден: " + path;
                    return engine;
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                RulesFile file = ser.Deserialize<RulesFile>(File.ReadAllText(path, Encoding.UTF8));
                if (file == null || file.Rules == null)
                {
                    error = "Файл правил пуст или имеет неверный формат.";
                    return engine;
                }
                RegexOptions opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.Compiled;
                TimeSpan timeout = TimeSpan.FromMilliseconds(500);
                foreach (Rule r in file.Rules)
                {
                    if (r == null || string.IsNullOrEmpty(r.Id) || string.IsNullOrEmpty(r.Title)) continue;
                    if (r.Any == null) r.Any = new string[0];
                    if (r.All == null) r.All = new string[0];
                    if (r.None == null) r.None = new string[0];
                    if (r.Fixes == null) r.Fixes = new string[0];
                    if (r.Actions == null) r.Actions = new RuleAction[0];
                    r.AnyRx = CompileAll(r.Any, opts, timeout);
                    r.AllRx = CompileAll(r.All, opts, timeout);
                    r.NoneRx = CompileAll(r.None, opts, timeout);
                    engine._rules.Add(r);
                }
            }
            catch (Exception ex)
            {
                error = "Ошибка загрузки правил: " + ex.Message;
            }
            return engine;
        }

        private static Regex[] CompileAll(string[] patterns, RegexOptions opts, TimeSpan timeout)
        {
            List<Regex> list = new List<Regex>();
            foreach (string p in patterns)
            {
                if (string.IsNullOrEmpty(p)) continue;
                try { list.Add(new Regex(p, opts, timeout)); } catch { }
            }
            return list.ToArray();
        }

        public static string Normalize(string text)
        {
            if (text == null) return "";
            string s = text.Replace('\u00A0', ' ');
            s = s.Replace('ё', 'е').Replace('Ё', 'Е');
            // убираем частый мусор OCR вокруг строк
            s = Regex.Replace(s, "[ \\t]+", " ");
            return s;
        }

        public List<RuleMatch> Match(string ocrText)
        {
            List<RuleMatch> result = new List<RuleMatch>();
            string text = Normalize(ocrText);
            if (text.Trim().Length == 0) return result;

            foreach (Rule r in _rules)
            {
                string evidence = null;
                bool ok = true;

                if (r.AnyRx.Length > 0)
                {
                    bool anyHit = false;
                    foreach (Regex rx in r.AnyRx)
                    {
                        Match m = SafeMatch(rx, text);
                        if (m != null && m.Success)
                        {
                            anyHit = true;
                            if (evidence == null) evidence = Snippet(m.Value);
                            break;
                        }
                    }
                    if (!anyHit) ok = false;
                }

                if (ok && r.AllRx.Length > 0)
                {
                    foreach (Regex rx in r.AllRx)
                    {
                        Match m = SafeMatch(rx, text);
                        if (m == null || !m.Success) { ok = false; break; }
                        if (evidence == null) evidence = Snippet(m.Value);
                    }
                }

                if (ok && r.NoneRx.Length > 0)
                {
                    foreach (Regex rx in r.NoneRx)
                    {
                        Match m = SafeMatch(rx, text);
                        if (m != null && m.Success) { ok = false; break; }
                    }
                }

                if (ok)
                {
                    // Правило без единого шаблона не должно срабатывать
                    if (r.AnyRx.Length == 0 && r.AllRx.Length == 0) continue;
                    RuleMatch rm = new RuleMatch();
                    rm.Rule = r;
                    rm.Evidence = evidence ?? "";
                    result.Add(rm);
                }
            }

            result.Sort(delegate(RuleMatch a, RuleMatch b) { return b.Rule.SeverityRank.CompareTo(a.Rule.SeverityRank); });
            return result;
        }

        private static Match SafeMatch(Regex rx, string text)
        {
            try { return rx.Match(text); } catch { return null; }
        }

        private static string Snippet(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, "\\s+", " ").Trim();
            if (s.Length > 140) s = s.Substring(0, 140) + "…";
            return s;
        }
    }
}
