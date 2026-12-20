using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class RunesTrainingTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }
    static List<CooldownForm.CooldownRow> Rows(CooldownForm f) { return (List<CooldownForm.CooldownRow>)GetField(f, "_rows"); }

    static GsiState Match(string mid, int clock, int heroId)
    {
        GsiState st = new GsiState();
        st.Activity = "playing";
        st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS";
        st.HeroId = heroId;
        st.ClockTime = clock;
        st.MatchId = mid;
        st.HeroAlive = true;
        st.TeamName = "radiant";
        return st;
    }

    static GsiState WithCounters(string mid, int clock, int lh, int denies)
    {
        GsiState st = Match(mid, clock, 8);
        st.LastHits = lh;
        st.Denies = denies;
        return st;
    }

    static void AddAegis(GsiState st)
    {
        GsiItem it = new GsiItem();
        it.Id = 185; it.RawName = "item_aegis"; it.Key = "aegis"; it.Slot = "main"; it.Order = 1;
        st.Items.Add(it);
    }

    static string RowText(List<CooldownForm.CooldownRow> rows)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < rows.Count; i++)
            sb.Append("[" + i + "] " + rows[i].Name + " | " + rows[i].CustomRight + " | rem=" + rows[i].Remaining.ToString("0") + " total=" + rows[i].Total.ToString("0") + "; ");
        return sb.ToString();
    }

    static CooldownForm.CooldownRow FindRow(List<CooldownForm.CooldownRow> rows, string namePrefix)
    {
        foreach (CooldownForm.CooldownRow r in rows) if (r.Name != null && r.Name.StartsWith(namePrefix)) return r;
        return null;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();

        // ================= 1) Расписание рун =================
        RiverRuneSnapshot rv = RuneSchedule.ComputeRiver(0);
        Check(rv.NextSpawnAt == 120 && rv.Remaining == 120 && rv.Total == 120 && !rv.IsPower && rv.TypeName == "Water" && rv.CompletedCount == 0, "river 0:00 -> Water at 2:00 in 2:00: " + RowRiver(rv));
        rv = RuneSchedule.ComputeRiver(119);
        Check(rv.NextSpawnAt == 120 && rv.Remaining == 1 && !rv.IsPower && rv.CompletedCount == 0, "river 1:59 -> Water in 1s");
        rv = RuneSchedule.ComputeRiver(120);
        Check(rv.NextSpawnAt == 240 && rv.Remaining == 120 && !rv.IsPower && rv.CompletedCount == 1, "river 2:00 -> next Water at 4:00, completed 1");
        rv = RuneSchedule.ComputeRiver(240);
        Check(rv.NextSpawnAt == 360 && rv.Remaining == 120 && rv.IsPower && rv.TypeName == "Power" && rv.CompletedCount == 2, "river 4:00 -> first Power at 6:00, completed 2");
        rv = RuneSchedule.ComputeRiver(359);
        Check(rv.NextSpawnAt == 360 && rv.Remaining == 1 && rv.IsPower && rv.CompletedCount == 2, "river 5:59 -> Power in 1s");
        rv = RuneSchedule.ComputeRiver(360);
        Check(rv.NextSpawnAt == 480 && rv.Remaining == 120 && rv.IsPower && rv.CompletedCount == 3, "river 6:00 -> next Power at 8:00, completed 3");
        rv = RuneSchedule.ComputeRiver(480);
        Check(rv.NextSpawnAt == 600 && rv.Remaining == 120 && rv.IsPower && rv.CompletedCount == 4, "river 8:00 -> next Power at 10:00, completed 4");
        rv = RuneSchedule.ComputeRiver(1489);
        Check(rv.NextSpawnAt == 1560 && rv.Remaining == 71 && rv.IsPower && rv.CompletedCount == 12, "river 24:49 -> Power at 26:00 in 1:11: " + RowRiver(rv));

        BountyRuneSnapshot bn = RuneSchedule.ComputeBounty(0);
        Check(bn.NextSpawnAt == 240 && bn.Remaining == 240 && bn.Total == 240 && bn.CompletedCount == 0, "bounty 0:00 -> 4:00 in 4:00");
        bn = RuneSchedule.ComputeBounty(239);
        Check(bn.Remaining == 1 && bn.CompletedCount == 0, "bounty 3:59 -> 1s");
        bn = RuneSchedule.ComputeBounty(240);
        Check(bn.NextSpawnAt == 480 && bn.Remaining == 240 && bn.CompletedCount == 1, "bounty 4:00 -> next 8:00");
        bn = RuneSchedule.ComputeBounty(1489);
        Check(bn.NextSpawnAt == 1680 && bn.Remaining == 191 && bn.CompletedCount == 6, "bounty 24:49 -> 28:00 in 3:11: " + RuneSchedule.FormatClock(bn.Remaining));

        Check(RuneSchedule.FormatClock(0) == "00:00" && RuneSchedule.FormatClock(71) == "01:11" && RuneSchedule.FormatClock(1560) == "26:00", "runes FormatClock mm:ss");
        Check(RuneSchedule.RoshanMinSeconds(1, false) == 480 && RuneSchedule.RoshanMaxSeconds(1, false) == 660, "Roshan death 1 normal 8:00-11:00");
        Check(RuneSchedule.RoshanMinSeconds(2, false) == 420 && RuneSchedule.RoshanMaxSeconds(2, false) == 600, "Roshan death 2 normal 7:00-10:00");
        Check(RuneSchedule.RoshanMinSeconds(3, false) == 360 && RuneSchedule.RoshanMaxSeconds(3, false) == 540, "Roshan death 3 normal 6:00-9:00");
        Check(RuneSchedule.RoshanMinSeconds(4, false) == 300 && RuneSchedule.RoshanMaxSeconds(4, false) == 480 && RuneSchedule.RoshanMinSeconds(7, false) == 300 && RuneSchedule.RoshanMaxSeconds(7, false) == 480, "Roshan death 4+ normal capped 5:00-8:00");
        Check(RuneSchedule.RoshanMinSeconds(1, true) == 240 && RuneSchedule.RoshanMaxSeconds(1, true) == 330, "Roshan death 1 turbo 4:00-5:30");
        Check(RuneSchedule.RoshanMinSeconds(4, true) == 150 && RuneSchedule.RoshanMaxSeconds(4, true) == 240 && RuneSchedule.RoshanMinSeconds(6, true) == 150 && RuneSchedule.RoshanMaxSeconds(6, true) == 240, "Roshan death 4+ turbo capped 2:30-4:00");

        // ================= 2) Панель рун и Рошана =================
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        System.Windows.Forms.Timer scanT = GetField(f, "_lotusScanTimer") as System.Windows.Forms.Timer;
        if (scanT != null) scanT.Stop();
        System.Windows.Forms.Timer liveT = GetField(f, "_liveTimer") as System.Windows.Forms.Timer;
        if (liveT != null) liveT.Stop();
        try
        {
            SetField(f, "_gsi", null);
            SetField(f, "_demoState", null);
            AppSettings st = GetField(f, "_settings") as AppSettings;
            st.RunesRoshanTrackerEnabled = true;
            st.LotusTurboMode = false;
            st.LotusControllerEnabled = false;
            st.EnemyCooldownPanelEnabled = false;
            st.InvokerCooldownPanelEnabled = false;
            st.LastHitTrainingEnabled = false;
            st.EnemyCooldownScale = 100; st.EnemyCooldownOpacity = 86;
            Check(st.RunesRoshanTrackerEnabled && !st.LotusTurboMode && !st.LastHitTrainingEnabled, "settings defaults: runes on, training off (in test), turbo off");

            // Вне матча панель скрыта
            GsiState menu = new GsiState(); menu.Activity = "menu";
            Call(f, "UpdateRuneTrackerPanel", menu);
            Application.DoEvents();
            CooldownForm rf = GetField(f, "_runesForm") as CooldownForm;
            Check(rf == null || !rf.Visible, "runes panel hidden outside match");

            // Матч, 0:00
            GsiState m = Match("777", 0, 8);
            Call(f, "UpdateRuneTrackerPanel", m);
            Application.DoEvents();
            rf = GetField(f, "_runesForm") as CooldownForm;
            Check(rf != null && rf.Visible, "runes panel visible in match");
            if (rf != null)
            {
                Check(rf.Title == "РУНЫ И РОШАН" && rf.RowsClickable && rf.RowCount == 3, "runes panel title/clickable/3 rows: " + rf.Title + " rows=" + rf.RowCount);
                List<CooldownForm.CooldownRow> rows = Rows(rf);
                Check(rows[0].Name == "Руны в реке · Water" && rows[0].CustomRight == "02:00" && Math.Abs(rows[0].Remaining - 120) < 0.01 && Math.Abs(rows[0].Total - 120) < 0.01, "row river: " + rows[0].Name + " " + rows[0].CustomRight);
                Check(rows[1].Name == "Бонусные руны" && rows[1].CustomRight == "04:00" && Math.Abs(rows[1].Total - 240) < 0.01, "row bounty: " + rows[1].Name + " " + rows[1].CustomRight);
                Check(rows[2].Name == "Рошан (клик = убит)" && rows[2].CustomRight == "жив" && rows[2].Key == "roshan", "row Roshan alive + clickable key: " + rows[2].Name + " " + rows[2].CustomRight + " key=" + rows[2].Key);
                Check(rows[0].Key == "" && rows[1].Key == "", "river/bounty rows non-clickable keys empty");

                // 1:59 -> 2:00: вспышка «РУНА В РЕКЕ / СПАВН!»
                SetField(f, "_demoState", Match("777", 119, 8));
                Call(f, "UpdateRuneTrackerPanel", Match("777", 119, 8));
                Check(Rows(rf)[0].CustomRight == "00:01", "river at 1:59 -> 00:01");
                SetField(f, "_demoState", Match("777", 120, 8));
                Call(f, "UpdateRuneTrackerPanel", Match("777", 120, 8));
                rows = Rows(rf);
                Check(rows[0].Name == "РУНА В РЕКЕ" && rows[0].CustomRight == "СПАВН!" && rows[0].Remaining == 0 && rows[0].Total == 0, "river spawn flash at 2:00: " + rows[0].Name + " / " + rows[0].CustomRight);
                Check(rows[0].Name == "РУНА В РЕКЕ" && rows[1].CustomRight == "02:00", "bounty unaffected by river flash: " + rows[1].CustomRight);

                // 4:00 -> следующий тип Power (6:00)
                SetField(f, "_demoState", Match("777", 240, 8));
                Call(f, "UpdateRuneTrackerPanel", Match("777", 240, 8));
                Check(Rows(rf)[0].Name == "Руны в реке · Power" && Rows(rf)[0].CustomRight == "02:00", "river 4:00 -> Power at 6:00: " + Rows(rf)[0].Name + " " + Rows(rf)[0].CustomRight);

                // Рошан: клик по строке = убит, окно 8:00–11:00
                GsiState m100 = Match("777", 100, 8);
                SetField(f, "_demoState", m100);
                Call(f, "UpdateRuneTrackerPanel", m100);
                Call(f, "OnRuneRowClicked", "roshan");
                Application.DoEvents();
                rows = Rows(rf);
                Check(rows[2].Name == "Рошан 09:40–12:40" && rows[2].CustomRight == "08:00" && Math.Abs(rows[2].Remaining - 480) < 0.01 && Math.Abs(rows[2].Total - 480) < 0.01, "Roshan click -> window 09:40-12:40, min countdown 08:00: " + rows[2].Name + " " + rows[2].CustomRight);
                // Быстрый двойной клик (в пределах 5 с игрового времени) игнорируется
                GsiState m103 = Match("777", 103, 8);
                SetField(f, "_demoState", m103);
                Call(f, "UpdateRuneTrackerPanel", m103);
                Call(f, "OnRuneRowClicked", "roshan");
                rows = Rows(rf);
                Check(rows[2].CustomRight == "07:57" && Math.Abs(rows[2].Remaining - 477) < 0.01, "Roshan rapid second click ignored: " + rows[2].CustomRight);
                // Минимум прошёл, максимум ещё нет
                GsiState m580 = Match("777", 580, 8);
                SetField(f, "_demoState", m580);
                Call(f, "UpdateRuneTrackerPanel", m580);
                rows = Rows(rf);
                Check(rows[2].Name == "Рошан: мог встать" && rows[2].CustomRight == "03:00" && rows[2].Remaining == 0, "Roshan after min: could respawn, max in 03:00: " + rows[2].Name + " " + rows[2].CustomRight);
                GsiState m760 = Match("777", 760, 8);
                SetField(f, "_demoState", m760);
                Call(f, "UpdateRuneTrackerPanel", m760);
                rows = Rows(rf);
                Check(rows[2].Name == "Рошан: точно жив" && rows[2].CustomRight == "жив!", "Roshan after max: definitely alive: " + rows[2].Name + " " + rows[2].CustomRight);
                // Второй Рошан: окно 7:00–10:00
                GsiState m800 = Match("777", 800, 8);
                SetField(f, "_demoState", m800);
                Call(f, "UpdateRuneTrackerPanel", m800);
                Call(f, "OnRuneRowClicked", "roshan");
                rows = Rows(rf);
                Check(rows[2].CustomRight == "07:00" && rows[2].Name == "Рошан 20:20–23:20", "Roshan death 2 -> 7:00-10:00: " + rows[2].Name + " " + rows[2].CustomRight);
                // Turbo: окно вдвое меньше (death 2 -> 3:30–5:00)
                st.LotusTurboMode = true;
                Call(f, "UpdateRuneTrackerPanel", m800);
                rows = Rows(rf);
                Check(rows[2].CustomRight == "03:30" && Math.Abs(rows[2].Total - 210) < 0.01, "Roshan death 2 turbo -> 3:30-5:00: " + rows[2].Name + " " + rows[2].CustomRight);
                st.LotusTurboMode = false;

                // Аегис из GSI: первое состояние с Аегисом не запускает таймер Рошана, показывает срок Аегиса
                GsiState ma = Match("888", 1000, 8);
                AddAegis(ma);
                Call(f, "UpdateRuneTrackerPanel", ma);
                Application.DoEvents();
                rows = Rows(rf);
                Check(rows.Count == 4 && rows[2].Name == "Рошан (клик = убит)" && rows[3].Name == "Аегис (у тебя)" && rows[3].CustomRight == "05:00" && Math.Abs(rows[3].Remaining - 300) < 0.01, "match start with Aegis: Roshan alive, Aegis 05:00 row: " + RowText(rows));
                GsiState ma2 = Match("888", 1130, 8);
                AddAegis(ma2);
                Call(f, "UpdateRuneTrackerPanel", ma2);
                rows = Rows(rf);
                Check(rows.Count == 4 && rows[3].CustomRight == "02:50" && rowText(rows).Contains("Аегис (у тебя)"), "Aegis ticks down: " + rows[3].CustomRight);

                // Появление Аегиса (false -> true) автоматически запускает таймер Рошана
                GsiState mn0 = Match("889", 1000, 8);
                Call(f, "UpdateRuneTrackerPanel", mn0);
                GsiState mn1 = Match("889", 1010, 8);
                AddAegis(mn1);
                Call(f, "UpdateRuneTrackerPanel", mn1);
                rows = Rows(rf);
                Check(rows.Count == 4 && rows[2].CustomRight == "08:00" && rows[2].Name == "Рошан 24:50–27:50" && rows[3].CustomRight == "05:00", "Aegis pickup auto-starts Roshan timer: " + RowText(rows));
                GsiState mn2 = Match("889", 1310, 8);
                AddAegis(mn2);
                Call(f, "UpdateRuneTrackerPanel", mn2);
                rows = Rows(rf);
                Check(rows.Count == 3 && rows[2].CustomRight == "03:00" && rows[2].Name.StartsWith("Рошан "), "Aegis expires after 5:00 -> row hidden, Roshan min in 03:00: " + RowText(rows));

                // Сброс при новом матче
                GsiState mn3 = Match("890", 100, 8);
                Call(f, "UpdateRuneTrackerPanel", mn3);
                rows = Rows(rf);
                Check(rows[2].Name == "Рошан (клик = убит)" && rows[2].CustomRight == "жив" && rows[1].CustomRight == "02:20", "new match resets Roshan timer and row: " + rows[2].Name + " " + rows[2].CustomRight);

                // Масштаб/прозрачность и перетаскивание
                st.EnemyCooldownScale = 125; st.EnemyCooldownOpacity = 70;
                Call(f, "ApplyCooldownPanelLookAndPosition");
                Application.DoEvents();
                Check(rf.Width == (int)Math.Round(246 * 1.25) && Math.Abs(rf.Opacity - 0.70) < 0.02, "runes panel follows cooldown scale/opacity: " + rf.Width + "x" + rf.Height + " op=" + rf.Opacity.ToString("0.00"));
                st.EnemyCooldownScale = 100; st.EnemyCooldownOpacity = 86;
                Call(f, "ApplyCooldownPanelLookAndPosition");
                rf.Location = new Point(-3955, -3965);
                Call(f, "SaveRuneTrackerCustomPosition");
                Check(st.RunesRoshanUseCustomPos && st.RunesRoshanLeft == -3955 && st.RunesRoshanTop == -3965, "runes custom position saved: " + st.RunesRoshanLeft + "," + st.RunesRoshanTop);
                st.RunesRoshanUseCustomPos = false;

                // Трей: вкл/выкл
                ToolStripMenuItem tray = GetField(f, "_trayRunesItem") as ToolStripMenuItem;
                Check(tray != null && tray.Text.Contains("вкл"), "tray item for runes tracker exists: " + (tray != null ? tray.Text : "null"));
                SetField(f, "_demoState", mn3);
                Call(f, "ToggleRuneTracker");
                Application.DoEvents();
                Check(!st.RunesRoshanTrackerEnabled && tray.Text.Contains("выкл") && !rf.Visible, "tray toggle disables runes tracker: " + tray.Text);
                Call(f, "ToggleRuneTracker");
                Application.DoEvents();
                Check(st.RunesRoshanTrackerEnabled && tray.Text.Contains("вкл") && rf.Visible, "tray toggle enables runes tracker again: " + tray.Text);

                // Вне матча скрывается
                Call(f, "UpdateRuneTrackerPanel", (object)null);
                Application.DoEvents();
                Check(!rf.Visible, "runes panel hides when GSI lost");
            }
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
        }

        // ================= 3) Тренировка ластхита =================
        string reportsDir = AppPaths.ReportsDir;
        HashSet<string> reportsBefore = new HashSet<string>(Directory.Exists(reportsDir) ? Directory.GetFiles(reportsDir, "last_hit_training_*.txt") : new string[0]);
        MainForm tf = new MainForm(true);
        IntPtr th = tf.Handle;
        System.Windows.Forms.Timer tLive = GetField(tf, "_liveTimer") as System.Windows.Forms.Timer;
        if (tLive != null) tLive.Stop();
        System.Windows.Forms.Timer tLast = GetField(tf, "_lastHitTimer") as System.Windows.Forms.Timer;
        if (tLast != null) tLast.Stop();
        System.Windows.Forms.Timer tScan = GetField(tf, "_lotusScanTimer") as System.Windows.Forms.Timer;
        if (tScan != null) tScan.Stop();
        // Останавливаем и таймеры мини-карты/сканирования, чтобы не трогали экран в тесте
        try { Call(tf, "DisposeLotusShrineTracker"); } catch { }
        try
        {
            SetField(tf, "_gsi", null);
            SetField(tf, "_demoState", null);
            AppSettings ts = GetField(tf, "_settings") as AppSettings;
            ts.LastHitTrainingEnabled = true;
            ts.LastHitHelperEnabled = true;
            ts.LastHitParticlesEnabled = false;
            ts.LotusControllerEnabled = false;
            ts.RunesRoshanTrackerEnabled = false;
            ts.EnemyCooldownPanelEnabled = false;
            ts.InvokerCooldownPanelEnabled = false;
            ts.EnemyCooldownScale = 100; ts.EnemyCooldownOpacity = 86;
            Call(tf, "UpdateTrainingTrayText");

            GsiState m = WithCounters("T1", 100, 10, 2);
            SetField(tf, "_demoState", m);
            // Первый вызов UpdateLastHitCounters — базовая линия
            Call(tf, "UpdateLastHitCounters", m);
            Check((bool)Call(tf, "GsiCountersActive"), "training: GSI counters active after baseline");
            Call(tf, "UpdateLastHitTrainingPanel", m);
            Application.DoEvents();
            CooldownForm cf = GetField(tf, "_trainingForm") as CooldownForm;
            Check(cf != null && cf.Visible && cf.Title == "ТРЕНИРОВКА ЛАСТХИТА" && cf.RowsClickable, "training panel visible/clickable: " + (cf != null ? cf.Title : "null"));
            if (cf != null)
            {
                List<CooldownForm.CooldownRow> rows = Rows(cf);
                Check(rows.Count == 6, "training panel has 6 rows: " + rows.Count);
                Check(rows[0].Name == "Взято ластхитов" && rows[0].CustomRight == "0" && rows[1].CustomRight == "0" && rows[3].CustomRight == "—" && rows[4].CustomRight == "0/0" && rows[5].Key == "reset", "training initial zeros: " + RowText(rows));

                // Упущенная возможность: зелёная звезда исчезла, счётчик не вырос -> через 1.8с промах
                Call(tf, "OnLastHitTrainingStarVanished", false);
                IList pend = GetField(tf, "_trainingPending") as IList;
                Check(pend != null && pend.Count == 1, "training pending miss registered on green star vanish: " + (pend != null ? pend.Count : -1));
                object p0 = pend[0];
                p0.GetType().GetField("At").SetValue(p0, DateTime.Now.AddSeconds(-3.0));
                Call(tf, "UpdateLastHitTrainingPanel", m);
                rows = Rows(cf);
                Check(rows[4].CustomRight == "1/0" && rows[2].CustomRight == "0" && rows[3].CustomRight == "0%", "training missed last hit expires -> missed 1/0, accuracy 0%: " + RowText(rows));

                // Успешный ластхит по GSI (LastHits 10 -> 11)
                Call(tf, "OnTrainingRowClicked", "reset");
                GsiState m2 = WithCounters("T1", 101, 11, 2);
                SetField(tf, "_demoState", m2);
                Call(tf, "UpdateLastHitCounters", m2);
                Call(tf, "UpdateLastHitTrainingPanel", m2);
                rows = Rows(cf);
                Check(rows[0].CustomRight == "1" && rows[2].CustomRight == "1" && rows[2].Name == "Серия (лучшая 1)" && rows[3].CustomRight == "100%", "training success -> taken 1, streak 1, accuracy 100%: " + RowText(rows));

                // Промах не должен идти в счёт, если успех GSI пришёл раньше исчезновения звезды (suppress)
                Call(tf, "OnTrainingRowClicked", "reset");
                GsiState m3 = WithCounters("T1", 102, 12, 2);
                SetField(tf, "_demoState", m3);
                Call(tf, "UpdateLastHitCounters", m3);
                Call(tf, "OnLastHitTrainingStarVanished", false); // поглощается suppress, не pending
                Call(tf, "UpdateLastHitTrainingPanel", m3);
                pend = GetField(tf, "_trainingPending") as IList;
                rows = Rows(cf);
                Check(pend.Count == 0 && rows[0].CustomRight == "1" && rows[4].CustomRight == "0/0" && rows[3].CustomRight == "100%", "training success-before-vanish suppresses false miss: pending=" + pend.Count + " " + RowText(rows));

                // Денаи: успех по Denies и промах деная
                Call(tf, "OnTrainingRowClicked", "reset");
                Call(tf, "OnLastHitTrainingStarVanished", true);
                GsiState m4 = WithCounters("T1", 103, 12, 3);
                SetField(tf, "_demoState", m4);
                Call(tf, "UpdateLastHitCounters", m4);
                Call(tf, "OnLastHitTrainingStarVanished", true);
                pend = GetField(tf, "_trainingPending") as IList;
                object p1 = pend[0];
                p1.GetType().GetField("At").SetValue(p1, DateTime.Now.AddSeconds(-3.0));
                Call(tf, "UpdateLastHitTrainingPanel", m4);
                rows = Rows(cf);
                Check(rows[1].CustomRight == "1" && rows[4].CustomRight == "0/1" && rows[3].CustomRight == "50%" && rows[2].CustomRight == "0", "training deny success + missed deny -> deny 1, missed 0/1, accuracy 50%: " + RowText(rows));

                // Серия: 2 успеха подряд, потом промах, потом успех
                Call(tf, "OnTrainingRowClicked", "reset");
                GsiState m5 = WithCounters("T1", 104, 14, 3); // +2 ластхита
                SetField(tf, "_demoState", m5);
                Call(tf, "UpdateLastHitCounters", m5);
                Call(tf, "UpdateLastHitTrainingPanel", m5);
                rows = Rows(cf);
                Check(rows[0].CustomRight == "2" && rows[2].CustomRight == "2" && rows[2].Name == "Серия (лучшая 2)" && rows[3].CustomRight == "100%", "training +2 success -> streak 2 best 2: " + RowText(rows));
                // два «поздних» исчезновения поглощаются suppress, третье — реальная упущенная возможность
                Call(tf, "OnLastHitTrainingStarVanished", false);
                Call(tf, "OnLastHitTrainingStarVanished", false);
                Call(tf, "OnLastHitTrainingStarVanished", false);
                pend = GetField(tf, "_trainingPending") as IList;
                Check(pend.Count == 1, "training suppress consumes two late vanishes, third pending: " + pend.Count);
                object p2 = pend[0];
                p2.GetType().GetField("At").SetValue(p2, DateTime.Now.AddSeconds(-3.0));
                Call(tf, "UpdateLastHitTrainingPanel", m5);
                rows = Rows(cf);
                Check(rows[2].CustomRight == "0" && rows[2].Name == "Серия (лучшая 2)" && rows[4].CustomRight == "1/0" && rows[3].CustomRight == "67%", "training miss resets streak to 0, keeps best 2, accuracy 67%: " + RowText(rows));

                // Масштаб/прозрачность и сохранение позиции
                ts.EnemyCooldownScale = 125; ts.EnemyCooldownOpacity = 70;
                Call(tf, "ApplyCooldownPanelLookAndPosition");
                Application.DoEvents();
                Check(cf.Width == (int)Math.Round(246 * 1.25) && Math.Abs(cf.Opacity - 0.70) < 0.02, "training panel follows cooldown scale/opacity: " + cf.Width + "x" + cf.Height + " op=" + cf.Opacity.ToString("0.00"));
                ts.EnemyCooldownScale = 100; ts.EnemyCooldownOpacity = 86;
                Call(tf, "ApplyCooldownPanelLookAndPosition");
                cf.Location = new Point(-3955, -3965);
                Call(tf, "SaveTrainingCustomPosition");
                Check(ts.LastHitTrainingUseCustomPos && ts.LastHitTrainingLeft == -3955 && ts.LastHitTrainingTop == -3965, "training custom position saved: " + ts.LastHitTrainingLeft + "," + ts.LastHitTrainingTop);
                ts.LastHitTrainingUseCustomPos = false;

                // Новый матч сбрасывает статистику
                GsiState mNew = WithCounters("T2", 100, 0, 0);
                SetField(tf, "_demoState", mNew);
                Call(tf, "UpdateLastHitTrainingPanel", mNew);
                rows = Rows(cf);
                Check(rows[0].CustomRight == "0" && rows[1].CustomRight == "0" && rows[2].Name == "Серия (лучшая 0)" && rows[3].CustomRight == "—" && rows[4].CustomRight == "0/0", "new match resets training stats: " + RowText(rows));

                // Выключаем помощника ластхита — панель тренировки пишет «Включите помощника ластхита»
                ts.LastHitHelperEnabled = false;
                Call(tf, "UpdateLastHitTrainingPanel", mNew);
                Application.DoEvents();
                Check(cf.RowCount == 0 && cf.EmptyText.Contains("Включите помощника"), "training panel asks to enable last-hit helper: " + cf.EmptyText);
                ts.LastHitHelperEnabled = true;
                Call(tf, "UpdateLastHitTrainingPanel", mNew);
                Check(cf.RowCount == 6, "training rows return after helper enabled");

                // Трей: выключение пишет отчёт и скрывает панель
                Call(tf, "UpdateLastHitCounters", mNew); // базовая линия нового матча T2 (0/0)
                GsiState m6 = WithCounters("T2", 101, 2, 1);
                SetField(tf, "_demoState", m6);
                Call(tf, "UpdateLastHitCounters", m6);
                Call(tf, "UpdateLastHitTrainingPanel", m6);
                ToolStripMenuItem trayT = GetField(tf, "_trayTrainingItem") as ToolStripMenuItem;
                Check(trayT != null && trayT.Text == "Тренировка ластхита: вкл", "tray item for training exists: " + (trayT != null ? trayT.Text : "null"));
                Call(tf, "ToggleLastHitTraining");
                Application.DoEvents();
                Check(!ts.LastHitTrainingEnabled && trayT.Text == "Тренировка ластхита: выкл" && !cf.Visible, "tray toggle disables training and hides panel: " + trayT.Text);
                string[] reportsAfter = Directory.Exists(reportsDir) ? Directory.GetFiles(reportsDir, "last_hit_training_*.txt") : new string[0];
                string newReport = null;
                foreach (string rp in reportsAfter) if (!reportsBefore.Contains(rp)) { newReport = rp; break; }
                Check(newReport != null, "training report file created on disable: " + (newReport ?? "none"));
                if (newReport != null)
                {
                    string txt = File.ReadAllText(newReport, Encoding.UTF8);
                    Check(txt.Contains("Взято ластхитов: 2") && txt.Contains("Денаев: 1") && txt.Contains("Точность: 100%") && txt.Contains("Лучшая серия: 3"), "training report content correct: " + txt.Replace("\r", "").Replace("\n", " | ").Substring(0, Math.Min(220, txt.Length)));
                }
                // Включаем обратно — статистика обнуляется
                Call(tf, "ToggleLastHitTraining");
                Application.DoEvents();
                rows = Rows(cf);
                Check(ts.LastHitTrainingEnabled && trayT.Text == "Тренировка ластхита: вкл" && cf.Visible && rows[0].CustomRight == "0" && rows[3].CustomRight == "—", "tray toggle re-enables training with fresh stats: " + RowText(rows));

                // Вне матча панель скрывается
                Call(tf, "UpdateLastHitTrainingPanel", (object)null);
                Application.DoEvents();
                Check(!cf.Visible, "training panel hides when GSI lost");
            }
        }
        finally
        {
            try { tf.Close(); tf.Dispose(); } catch { }
            try
            {
                foreach (string rp in Directory.GetFiles(reportsDir, "last_hit_training_*.txt"))
                    if (!reportsBefore.Contains(rp)) File.Delete(rp);
            }
            catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL RUNES & TRAINING TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }

    static string RowRiver(RiverRuneSnapshot rv) { return rv.TypeName + " next=" + rv.NextSpawnAt + " rem=" + rv.Remaining + " total=" + rv.Total + " completed=" + rv.CompletedCount; }
    static string rowText(List<CooldownForm.CooldownRow> r) { return RowText(r); }
}
