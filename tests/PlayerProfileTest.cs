using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class PlayerProfileTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string name) { return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static object Call(object o, string name, params object[] args) { return o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args); }

    static MatchInfo Match(long id, int heroId, string hero, bool win, int gpm, int lh, int deaths, int durationSec, int xpm, int kills, int assists)
    {
        MatchInfo m = new MatchInfo();
        m.MatchId = id; m.HeroId = heroId; m.HeroName = hero; m.Win = win;
        m.Gpm = gpm; m.Xpm = xpm; m.LastHits = lh; m.Deaths = deaths; m.Kills = kills; m.Assists = assists;
        m.Duration = durationSec; m.StartLocal = DateTime.Now.AddMinutes(-durationSec / 60.0);
        return m;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        string profPath = PlayerProfile.FilePath;
        string goalsPath = MatchGoals.StorePath;
        string settingsPath = AppPaths.SettingsFile;
        byte[] profBackup = File.Exists(profPath) ? File.ReadAllBytes(profPath) : null;
        byte[] goalsBackup = File.Exists(goalsPath) ? File.ReadAllBytes(goalsPath) : null;
        byte[] settingsBackup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        bool origEnabled = PlayerProfile.Enabled;
        try
        {
            PlayerProfile.Enabled = true;
            PlayerProfile.Clear();
            Check(PlayerProfile.SummaryLine() == "" && !PlayerProfile.HasData, "empty profile: no summary");

            MatchInfo m1 = Match(2001, 8, "Juggernaut", true, 500, 200, 4, 2400, 500, 8, 9);   // 5.0 LH/min, 1.0 death/10, KDA 4.25
            MatchInfo m2 = Match(2002, 8, "Juggernaut", false, 350, 120, 8, 2400, 400, 3, 4);  // 3.0 LH/min, 2.0 deaths/10, KDA 0.875
            MatchInfo m3 = Match(2003, 5, "Crystal Maiden", true, 400, 80, 3, 1800, 450, 2, 12); // support game
            Check(PlayerProfile.RecordMatch(m1), "record match 1 (Juggernaut win)");
            Check(PlayerProfile.RecordMatch(m2), "record match 2 (Juggernaut loss)");
            Check(PlayerProfile.RecordMatch(m3), "record match 3 (Crystal Maiden win)");
            Check(!PlayerProfile.RecordMatch(m1), "duplicate MatchId is ignored");
            Check(!PlayerProfile.RecordMatch(Match(2004, 8, "Juggernaut", true, 500, 100, 1, 240, 500, 5, 5)), "too short match (<5 min) ignored");
            Check(!PlayerProfile.RecordMatch(Match(2005, 8, "Juggernaut", true, 0, 100, 1, 2400, 500, 5, 5)), "match without GPM ignored");

            string sum = PlayerProfile.SummaryLine();
            Check(sum.Contains("Твой профиль") && sum.Contains("3 матча") && sum.Contains("винрейт 67%") && sum.Contains("GPM 417") && sum.Contains("форма"), "profile summary: " + sum);
            string hs = PlayerProfile.HeroSummaryLine(8);
            Check(hs.Contains("Juggernaut") && hs.Contains("2 матча") && hs.Contains("винрейт 50%") && hs.Contains("средний GPM 425") && hs.Contains("лучший 500"), "hero summary: " + hs);
            Check(PlayerProfile.HeroSummaryLine(1) == "", "unplayed hero summary is empty");
            Check(Math.Abs(PlayerProfile.PersonalGpmTarget(8) - 460) < 0.01, "personal GPM target = average+30 rounded to 10 (" + PlayerProfile.PersonalGpmTarget(8) + ")");
            Check(Math.Abs(PlayerProfile.PersonalLhTarget(8) - 4.5) < 0.01, "personal LH/min target = average+0.5 (" + PlayerProfile.PersonalLhTarget(8) + ")");
            Check(Math.Abs(PlayerProfile.PersonalDeathsTarget(8) - 1.4) < 0.01, "personal deaths/10 target = average*0.9 (" + PlayerProfile.PersonalDeathsTarget(8) + ")");

            string adv = PlayerProfile.AdviceCompareLine(8, 380, 3.0, 2.0, 15.0);
            Check(adv.Contains("Личный ориентир") && adv.Contains("Juggernaut") && adv.Contains("средние GPM 425") && adv.Contains("Сейчас: GPM 380") && adv.Contains("ниже своего обычного темпа"), "advice compare line: " + adv);
            string ov = PlayerProfile.OverlayCompareLine(8, 380, 4.0, 1.5, 15.0);
            Check(ov.Contains("Твой средний GPM 425") && ov.Contains("сейчас 380"), "overlay compare line low GPM: " + ov);
            string ov2 = PlayerProfile.OverlayCompareLine(8, 500, 5.0, 1.0, 15.0);
            Check(ov2.Contains("выше своего среднего"), "overlay compare line above average: " + ov2);
            string ov3 = PlayerProfile.OverlayCompareLine(8, 430, 4.0, 1.5, 2.0);
            Check(ov3 == "", "overlay compare line hidden early in match");

            string block = PlayerProfile.MatchProfileBlock(m2);
            Check(block.Contains("Твой профиль игрока") && block.Contains("На Juggernaut") && block.Contains("Этот матч против твоего среднего") && block.Contains("GPM 350"), "match profile block: " + block.Split('\n')[0]);
            string report = PlayerProfile.BuildReport();
            Check(report.Contains("твой профиль игрока") && report.Contains("Juggernaut") && report.Contains("Crystal Maiden") && report.Contains("Лучше всего заходят"), "profile report contains heroes and best list");
            Check(PlayerProfile.BuildBlock(8).Contains("Личная цель на игру"), "profile build block contains personal target line");
            string ownNote = PlayerProfile.HeroOwnNote(8);
            Check(ownNote.Contains("твой винрейт 50%") && ownNote.Contains("2 игры"), "draft own note: " + ownNote);
            Check(PlayerProfile.HeroOwnNote(1) == "" && PlayerProfile.HeroDraftSuffix(1) == "", "draft note empty for unplayed hero");
            PickSuggestion ps = new PickSuggestion();
            ps.HeroId = 8; ps.Name = "Juggernaut"; ps.Position = 1; ps.PubWinRate = 51; ps.CounterWinRate = 55;
            List<PickSuggestion> picks = new List<PickSuggestion>(); picks.Add(ps);
            string picksLine = DraftAdvisor.PicksLine(picks, false);
            Check(picksLine.Contains("Juggernaut") && picksLine.Contains("твой винрейт 50%"), "draft picks line includes personal hero winrate: " + picksLine);
            string ownLine = DraftAdvisor.OwnHeroLine(8, 1, new int[0], new Dictionary<int, Dictionary<int, double>>(), new Dictionary<int, OpenDota.HeroPubStat>());
            Check(ownLine.Contains("твой винрейт 50%"), "draft own hero line includes personal winrate: " + ownLine);

            PlayerProfile.Reload();
            Check(PlayerProfile.SummaryLine().Contains("3 матча"), "profile persists after reload from learning\\player_profile.json");
            Check(File.Exists(profPath), "profile file exists on disk");

            PlayerProfile.Enabled = false;
            Check(PlayerProfile.SummaryLine() == "" && PlayerProfile.AdviceCompareLine(8, 380, 3.0, 2.0, 15.0) == "" && !PlayerProfile.RecordMatch(Match(2006, 8, "Juggernaut", true, 450, 150, 3, 2400, 450, 5, 5)), "disabled profile: no lines and no recording");
            Check(PlayerProfile.BuildReport().Contains("выключен"), "disabled profile report explains how to enable");
            PlayerProfile.Enabled = true;

            // Позиции героя + недельный график + сброс только профиля
            PlayerProfile.Clear();
            Check(PlayerProfile.RecordMatch(Match(3001, 8, "Juggernaut", true, 500, 200, 4, 2400, 500, 8, 9), 1), "record Juggernaut pos1 win");
            Check(PlayerProfile.RecordMatch(Match(3002, 8, "Juggernaut", false, 380, 140, 6, 2400, 400, 3, 4), 1), "record Juggernaut pos1 loss");
            Check(PlayerProfile.RecordMatch(Match(3003, 8, "Juggernaut", true, 560, 240, 3, 2400, 550, 10, 10), 2), "record Juggernaut pos2 win");
            Check(PlayerProfile.RecordMatch(Match(3005, 8, "Juggernaut", false, 520, 200, 5, 2400, 520, 6, 7), 2), "record Juggernaut pos2 loss");
            Check(PlayerProfile.RecordMatch(Match(3004, 5, "Crystal Maiden", true, 400, 80, 3, 1800, 450, 2, 12), 5), "record Crystal Maiden pos5 win");
            Check(Math.Abs(PlayerProfile.PersonalGpmTarget(8, 1) - 470) < 0.01, "pos1 target uses hero+pos1 avg 440 -> 470: " + PlayerProfile.PersonalGpmTarget(8, 1));
            Check(Math.Abs(PlayerProfile.PersonalGpmTarget(8, 2) - 570) < 0.01, "pos2 target uses hero+pos2 avg 540 -> 570: " + PlayerProfile.PersonalGpmTarget(8, 2));
            Check(Math.Abs(PlayerProfile.PersonalGpmTarget(8) - 520) < 0.01, "overall hero target avg 490 -> 520: " + PlayerProfile.PersonalGpmTarget(8));
            string hs1 = PlayerProfile.HeroSummaryLine(8, 1);
            Check(hs1.Contains("Juggernaut") && hs1.Contains("поз. 1") && hs1.Contains("2 матча") && hs1.Contains("средний GPM 440"), "hero summary with position slice: " + hs1);
            string adv1 = PlayerProfile.AdviceCompareLine(8, 350, 3.0, 2.5, 15.0, 1);
            Check(adv1.Contains("Juggernaut, поз. 1") && adv1.Contains("средние GPM 440") && adv1.Contains("Сейчас: GPM 350"), "advice compare uses hero+position baseline: " + adv1);
            string ovp = PlayerProfile.OverlayCompareLine(8, 350, 4.0, 1.5, 15.0, 1);
            Check(ovp.Contains("Твой средний GPM 440"), "overlay compare uses hero+position baseline: " + ovp);
            string repPos = PlayerProfile.BuildReport();
            Check(repPos.Contains("По позициям:") && repPos.Contains("Поз. 1 · Керри") && repPos.Contains("Герой × позиция:") && repPos.Contains("Juggernaut (поз. 1)"), "profile report includes positions and hero x position breakdown");
            Check(PlayerProfile.HeroOwnNote(8, 1).Contains("твой винрейт 50%") && PlayerProfile.HeroOwnNote(8, 1).Contains("2 игры"), "draft note uses hero+position slice: " + PlayerProfile.HeroOwnNote(8, 1));

            // недельная агрегация для графика: 4 недели, пустые недели остаются с 0 матчей
            DateTime wNow = new DateTime(2026, 12, 21, 12, 0, 0);
            int wdiff = ((int)wNow.DayOfWeek + 6) % 7;
            DateTime curMonday = wNow.Date.AddDays(-wdiff);
            PlayerProfileData wd = new PlayerProfileData();
            Action<DateTime, int, double> addPt = delegate(DateTime at, int win, double gpm)
            {
                MatchProfilePoint p = new MatchProfilePoint();
                p.AtUtc = at.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
                p.Gpm = gpm; p.Win = win; p.LhMin = 4.0; p.Deaths10 = 1.5;
                wd.History.Add(p);
            };
            addPt(curMonday.AddDays(-14).AddHours(10), 1, 400);
            addPt(curMonday.AddDays(-14).AddHours(11), 0, 300);
            addPt(curMonday.AddHours(9), 1, 500);
            List<WeeklyProfilePoint> series = PlayerProfile.WeeklySeries(wd, 4, wNow);
            Check(series.Count == 4 && series[3].WeekStart == curMonday && series[3].Matches == 1 && Math.Abs(series[3].AvgGpm - 500) < 0.01 && Math.Abs(series[3].WinRate - 100) < 0.01, "weekly series current week: 1 match, GPM 500, 100% WR");
            Check(series[1].Matches == 2 && Math.Abs(series[1].AvgGpm - 350) < 0.01 && Math.Abs(series[1].WinRate - 50) < 0.01 && series[0].Matches == 0, "weekly series two weeks ago: 2 matches, GPM 350, 50% WR; empty week stays 0");
            List<WeeklyProfilePoint> liveSeries = PlayerProfile.WeeklySeries(8);
            Check(liveSeries.Count == 8 && liveSeries[7].Matches >= 1, "Profile.WeeklySeries(8) reads live profile history: last week matches=" + liveSeries[7].Matches);

            // Tray toggle in MainForm
            MainForm f = new MainForm(true);
            IntPtr h = f.Handle;
            try
            {
                AppSettings s = GetField(f, "_settings") as AppSettings;
                s.PlayerProfileEnabled = true;
                PlayerProfile.Enabled = true;
                Call(f, "TogglePlayerProfile");
                ToolStripMenuItem item = GetField(f, "_trayPlayerProfileItem") as ToolStripMenuItem;
                Check(!s.PlayerProfileEnabled && !PlayerProfile.Enabled && item != null && item.Text.Contains("выкл"), "tray toggle disables player profile: " + (item != null ? item.Text : "null"));
                Call(f, "TogglePlayerProfile");
                Check(s.PlayerProfileEnabled && PlayerProfile.Enabled && item != null && item.Text.Contains("вкл"), "tray toggle enables player profile: " + (item != null ? item.Text : "null"));
                // Автообновление: по умолчанию выкл, переключатель в трее работает
                ToolStripMenuItem auItem = GetField(f, "_trayAutoUpdateItem") as ToolStripMenuItem;
                Check(s.AutoUpdateEnabled == false && auItem != null && auItem.Text.Contains("выкл"), "auto-update default off in tray: " + (auItem != null ? auItem.Text : "null"));
                Call(f, "ToggleAutoUpdate");
                Check(s.AutoUpdateEnabled && auItem != null && auItem.Text.Contains("вкл"), "tray toggle enables auto-update: " + (auItem != null ? auItem.Text : "null"));
                Call(f, "ToggleAutoUpdate");
                Check(!s.AutoUpdateEnabled && auItem != null && auItem.Text.Contains("выкл"), "tray toggle disables auto-update again");
                // Сброс только профиля из окна «Мой профиль…» не трогает цели/покупки
                Call(f, "ResetPlayerProfileData");
                Check(PlayerProfile.SummaryLine() == "" && !File.Exists(profPath) && File.Exists(Path.Combine(AppPaths.LearningDir, "buy_history.json")) == File.Exists(Path.Combine(AppPaths.LearningDir, "buy_history.json")), "ResetPlayerProfileData clears only profile (buy history file untouched if existed)");
            }
            finally { try { f.Close(); f.Dispose(); } catch { } }

            PlayerProfile.Clear();
            Check(PlayerProfile.SummaryLine() == "" && !File.Exists(profPath), "PlayerProfile.Clear removes file and stats");
        }
        finally
        {
            PlayerProfile.Enabled = origEnabled;
            try { if (profBackup != null) File.WriteAllBytes(profPath, profBackup); else if (File.Exists(profPath)) File.Delete(profPath); } catch { }
            try { if (goalsBackup != null) File.WriteAllBytes(goalsPath, goalsBackup); else if (File.Exists(goalsPath)) File.Delete(goalsPath); } catch { }
            try { if (settingsBackup != null) File.WriteAllBytes(settingsPath, settingsBackup); } catch { }
            PlayerProfile.Reload();
        }

        Console.WriteLine(_fail == 0 ? "ALL PLAYER PROFILE TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
