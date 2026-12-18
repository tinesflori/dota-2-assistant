using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    public class CustomBuildItem
    {
        public int ItemId { get; set; }
        public string PhaseId { get; set; }
    }

    public class CustomBuild
    {
        public int HeroId { get; set; }
        public int Position { get; set; }
        public string HeroName { get; set; }
        public List<CustomBuildItem> Items { get; set; }
        public CustomBuild() { Items = new List<CustomBuildItem>(); HeroName = ""; }
    }

    public class BuildExport
    {
        public string App { get; set; }
        public int Version { get; set; }
        public int HeroId { get; set; }
        public int Position { get; set; }
        public string HeroName { get; set; }
        public List<CustomBuildItem> Items { get; set; }
        public BuildExport() { App = "DotaAssistantBuild"; Version = 1; HeroName = ""; Items = new List<CustomBuildItem>(); }
    }

    /// <summary>Пользовательские сборки (свои билды) по герою и позиции + экспорт/импорт кодом.</summary>
    public static class BuildStore
    {
        private static readonly object _lock = new object();
        public static string FilePath { get { return Path.Combine(AppPaths.Root, "custom_builds.json"); } }

        public static List<CustomBuild> LoadAll()
        {
            lock (_lock)
            {
                try
                {
                    if (File.Exists(FilePath))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        List<CustomBuild> list = ser.Deserialize<List<CustomBuild>>(File.ReadAllText(FilePath, Encoding.UTF8));
                        if (list != null) return list;
                    }
                }
                catch { }
                return new List<CustomBuild>();
            }
        }

        public static void SaveAll(List<CustomBuild> list)
        {
            lock (_lock)
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    File.WriteAllText(FilePath, ser.Serialize(list), new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public static CustomBuild Find(int heroId, int pos)
        {
            foreach (CustomBuild b in LoadAll())
            {
                if (b != null && b.HeroId == heroId && b.Position == pos && b.Items != null) return b;
            }
            return null;
        }

        /// <summary>Любая своя сборка героя (на случай режима «Авто», если сохранена под конкретной позицией).</summary>
        public static CustomBuild FindAnyForHero(int heroId)
        {
            CustomBuild found = null;
            foreach (CustomBuild b in LoadAll())
            {
                if (b == null || b.HeroId != heroId || b.Items == null || b.Items.Count == 0) continue;
                if (found != null) return null; // несколько сборок — не угадываем
                found = b;
            }
            return found;
        }

        public static void Save(CustomBuild b)
        {
            if (b == null) return;
            List<CustomBuild> list = LoadAll();
            list.RemoveAll(delegate(CustomBuild x) { return x != null && x.HeroId == b.HeroId && x.Position == b.Position; });
            list.Add(b);
            SaveAll(list);
        }

        public static void Delete(int heroId, int pos)
        {
            List<CustomBuild> list = LoadAll();
            list.RemoveAll(delegate(CustomBuild x) { return x != null && x.HeroId == heroId && x.Position == pos; });
            SaveAll(list);
        }

        public static string Export(CustomBuild b)
        {
            BuildExport e = new BuildExport();
            e.HeroId = b.HeroId;
            e.Position = b.Position;
            e.HeroName = b.HeroName ?? "";
            e.Items = new List<CustomBuildItem>();
            if (b.Items != null) foreach (CustomBuildItem it in b.Items) e.Items.Add(new CustomBuildItem { ItemId = it.ItemId, PhaseId = it.PhaseId });
            JavaScriptSerializer ser = new JavaScriptSerializer();
            string json = ser.Serialize(e);
            return "DAB1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        public static CustomBuild Import(string code, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrEmpty(code)) { error = "Пустой код сборки."; return null; }
                string s = code.Trim();
                if (s.StartsWith("DAB1:")) s = s.Substring(5);
                byte[] bytes = Convert.FromBase64String(s);
                string json = Encoding.UTF8.GetString(bytes);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 4 * 1024 * 1024;
                BuildExport e = ser.Deserialize<BuildExport>(json);
                if (e == null || e.HeroId <= 0 || e.Items == null || e.Items.Count == 0) { error = "Код сборки не распознан."; return null; }
                CustomBuild b = new CustomBuild();
                b.HeroId = e.HeroId;
                b.Position = Math.Max(1, Math.Min(5, e.Position <= 0 ? 1 : e.Position));
                b.HeroName = e.HeroName ?? OpenDota.HeroDisplayName(e.HeroId);
                foreach (CustomBuildItem it in e.Items)
                {
                    if (it == null || it.ItemId <= 0) continue;
                    if (OpenDota.FindItem(it.ItemId) == null) continue;
                    CustomBuildItem c = new CustomBuildItem();
                    c.ItemId = it.ItemId;
                    c.PhaseId = NormalizePhase(it.PhaseId);
                    b.Items.Add(c);
                }
                if (b.Items.Count == 0) { error = "В коде сборки нет известных предметов."; return null; }
                return b;
            }
            catch (Exception ex) { error = "Не удалось прочитать код сборки: " + ex.Message; return null; }
        }

        public static string NormalizePhase(string phaseId)
        {
            if (phaseId == "start" || phaseId == "early" || phaseId == "mid" || phaseId == "late") return phaseId;
            return "mid";
        }

        public static string PhaseName(string phaseId)
        {
            switch (NormalizePhase(phaseId))
            {
                case "start": return "Старт";
                case "early": return "Ранняя игра";
                case "mid": return "Середина";
                default: return "Поздняя игра";
            }
        }

        public static int PhaseOrder(string phaseId)
        {
            switch (NormalizePhase(phaseId))
            {
                case "start": return 0;
                case "early": return 1;
                case "mid": return 2;
                default: return 3;
            }
        }

        /// <summary>Превращает пользовательскую сборку в список BuildItem для таблицы/оверлея.</summary>
        public static List<BuildItem> ToBuildItems(CustomBuild cb)
        {
            List<BuildItem> res = new List<BuildItem>();
            if (cb == null || cb.Items == null) return res;
            foreach (CustomBuildItem ci in cb.Items)
            {
                ItemInfo info = OpenDota.FindItem(ci.ItemId);
                if (info == null) continue;
                BuildItem b = new BuildItem();
                b.ItemId = info.Id;
                b.Key = info.Key ?? "";
                b.Name = info.Name;
                b.Cost = info.Cost;
                b.PhaseId = NormalizePhase(ci.PhaseId);
                b.Phase = PhaseName(b.PhaseId);
                b.PhaseOrder = PhaseOrder(b.PhaseId);
                b.Count = 1;
                b.Frequency = "своя сборка";
                if (b.PhaseOrder == 0) { b.TargetMin = 0; b.TargetLabel = "старт (0:00)"; }
                else
                {
                    double cost = Math.Max(0, b.Cost);
                    double tm;
                    if (b.PhaseOrder == 1) { tm = cost / 250.0 + 2.0; if (tm < 4) tm = 4; if (tm > 12) tm = 12; }
                    else if (b.PhaseOrder == 2) { tm = 12.0 + cost / 450.0; if (tm < 14) tm = 14; if (tm > 28) tm = 28; }
                    else { tm = 22.0 + cost / 300.0; if (tm < 28) tm = 28; if (tm > 55) tm = 55; }
                    b.TargetMin = tm;
                    b.TargetLabel = "~" + ((int)Math.Round(tm)) + " мин";
                }
                res.Add(b);
            }
            return res;
        }
    }
}
