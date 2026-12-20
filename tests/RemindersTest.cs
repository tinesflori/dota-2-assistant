using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class RemindersTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

    static GsiItem Item(string key) { GsiItem it = new GsiItem(); it.Key = key; it.RawName = "item_" + key; return it; }
    static GsiState State(int clock, int gold, int deaths, int radiant, int dire, params string[] itemKeys)
    {
        GsiState st = new GsiState();
        st.Activity = "playing"; st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS";
        st.HeroId = 8; st.HeroAlive = true; st.HeroHealth = 1000; st.HeroMaxHealth = 1000;
        st.ClockTime = clock; st.Gold = gold; st.Deaths = deaths;
        st.RadiantScore = radiant; st.DireScore = dire; st.TeamName = "radiant";
        st.MatchId = "777";
        if (itemKeys != null) foreach (string k in itemKeys) st.Items.Add(Item(k));
        return st;
    }
    static void ClearEvent(MainForm f) { SetField(f, "_lastEventText", ""); SetField(f, "_lastEventAt", DateTime.MinValue); }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            // --- helper detection ---
            Check((bool)Call(f, "NeedsTpScroll", State(60, 100, 0, 0, 0)), "empty inventory -> needs TP");
            Check(!(bool)Call(f, "NeedsTpScroll", State(60, 100, 0, 0, 0, "tpscroll")), "tpscroll in inventory -> no TP reminder");
            Check(!(bool)Call(f, "NeedsTpScroll", State(60, 100, 0, 0, 0, "travel_boots")), "Boots of Travel -> no TP reminder");
            Check(!(bool)Call(f, "NeedsTpScroll", State(60, 100, 0, 0, 0, "travel_boots_2")), "Boots of Travel 2 -> no TP reminder");

            // --- TP reminder: fires at 45s, cooldown, gold wording ---
            Call(f, "ResetSituationalReminders");
            SetField(f, "_nextFarmAdviceAt", 99999); SetField(f, "_nextSoloAdviceAt", 99999);
            SetField(f, "_wasAlive", true); SetField(f, "_tpMissingSince", -1);
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(0, 100, 0, 0, 0));
            Check((string)GetField(f, "_lastEventText") == "", "no TP reminder before 45 sec");
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(46, 120, 0, 0, 0));
            string ev1 = (string)GetField(f, "_lastEventText");
            Check(ev1.Contains("Нет ТП") && ev1.Contains("купи свиток телепорта") && ev1.Contains("50 зол"), "TP reminder at 46s with gold>=50: " + ev1);
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(100, 120, 0, 0, 0));
            Check(!((string)GetField(f, "_lastEventText")).Contains("Нет ТП") && (int)GetField(f, "_lastTpRemindAt") == 46, "TP reminder cooldown works (no repeat at 100s)");
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(168, 12, 0, 0, 0));
            string ev2 = (string)GetField(f, "_lastEventText");
            Check(ev2.Contains("Нет ТП") && ev2.Contains("докупи свиток телепорта"), "TP reminder at 168s with gold<50 says 'докупи': " + ev2);

            // buy TP -> no reminder, missing state reset
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(200, 12, 0, 0, 0, "tpscroll"));
            Check((string)GetField(f, "_lastEventText") == "" && (int)GetField(f, "_tpMissingSince") == -1, "with TP scroll: no reminder, missing reset");

            // use TP again -> reminder after 30s missing & 120s since last
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(230, 80, 0, 0, 0));
            Check(!((string)GetField(f, "_lastEventText")).Contains("Нет ТП") && (int)GetField(f, "_tpMissingSince") == 230, "TP used: missing timer starts, no instant nag");
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(300, 80, 0, 0, 0));
            string ev3 = (string)GetField(f, "_lastEventText");
            Check(ev3.Contains("Нет ТП"), "TP reminder again after 30s missing + 120s cooldown: " + ev3);

            // --- Farm zone advice variants ---
            SetField(f, "_buildPosition", 1);
            string farmEarlyCore = (string)Call(f, "BuildFarmZoneAdvice", State(180, 100, 0, 0, 0));
            Check(farmEarlyCore.StartsWith("Где фармить:") && farmEarlyCore.Contains("безопасная линия") && farmEarlyCore.Contains("лес"), "farm early core: " + farmEarlyCore);
            SetField(f, "_buildPosition", 5);
            string farmEarlySup = (string)Call(f, "BuildFarmZoneAdvice", State(180, 100, 0, 0, 0));
            Check(farmEarlySup.StartsWith("Где фармить:") && farmEarlySup.Contains("пулль") && farmEarlySup.Contains("не забирай волну"), "farm early support: " + farmEarlySup);
            SetField(f, "_buildPosition", 1);
            string farmBehind = (string)Call(f, "BuildFarmZoneAdvice", State(600, 100, 0, 5, 18));
            Check(farmBehind.Contains("отстаёте") && farmBehind.Contains("безопасные волны"), "farm mid behind: " + farmBehind);
            string farmAhead = (string)Call(f, "BuildFarmZoneAdvice", State(600, 100, 0, 20, 8));
            Check(farmAhead.Contains("рядом с командой") && farmAhead.Contains("пушить"), "farm mid ahead: " + farmAhead);
            string farmLate = (string)Call(f, "BuildFarmZoneAdvice", State(1500, 100, 0, 0, 0));
            Check(farmLate.Contains("волны у своей вышки") && farmLate.Contains("объекты"), "farm late core: " + farmLate);

            // --- Solo safety variants ---
            SetField(f, "_buildPosition", 1);
            string soloBase = (string)Call(f, "BuildSoloSafetyAdvice", State(300, 100, 0, 0, 0));
            Check(soloBase.StartsWith("Ты один —") && soloBase.Contains("не выходи за реку") && soloBase.Contains("варда и ТП"), "solo base: " + soloBase);
            string soloRisk = (string)Call(f, "BuildSoloSafetyAdvice", State(600, 100, 4, 5, 15));
            Check(soloRisk.StartsWith("Ты один —") && soloRisk.Contains("не ходи в туман") && soloRisk.Contains("с командой"), "solo when many deaths/behind: " + soloRisk);
            SetField(f, "_buildPosition", 5);
            string soloSup = (string)Call(f, "BuildSoloSafetyAdvice", State(300, 100, 0, 0, 0));
            Check(soloSup.Contains("держись рядом с кором"), "solo support: " + soloSup);

            // --- Scheduling via EvaluateCoachEvents ---
            Call(f, "ResetSituationalReminders");
            SetField(f, "_wasAlive", true);
            SetField(f, "_buildPosition", 1);
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(149, 100, 0, 0, 0, "tpscroll"));
            Check((string)GetField(f, "_lastEventText") == "", "no farm reminder before 2:30");
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(150, 100, 0, 0, 0, "tpscroll"));
            string sev1 = (string)GetField(f, "_lastEventText");
            Check(sev1.StartsWith("Где фармить:") && (int)GetField(f, "_nextFarmAdviceAt") == 390, "farm reminder at 2:30, next at 6:30: " + sev1);
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(200, 100, 0, 0, 0, "tpscroll"));
            Check((string)GetField(f, "_lastEventText") == "", "no farm/solo reminder at 3:20");
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(270, 100, 0, 0, 0, "tpscroll"));
            string sev2 = (string)GetField(f, "_lastEventText");
            Check(sev2.StartsWith("Ты один —") && (int)GetField(f, "_nextSoloAdviceAt") == 750, "solo reminder at 4:30, next at 12:30: " + sev2);
            ClearEvent(f);
            Call(f, "EvaluateCoachEvents", State(390, 100, 0, 0, 0, "tpscroll"));
            string sev3 = (string)GetField(f, "_lastEventText");
            Check(sev3.StartsWith("Где фармить:") && (int)GetField(f, "_nextFarmAdviceAt") == 630, "second farm reminder at 6:30, next at 10:30: " + sev3);
            // dead: farm/solo reminders are skipped, TP still can fire
            Call(f, "ResetSituationalReminders");
            SetField(f, "_wasAlive", true);
            SetField(f, "_buildPosition", 1);
            ClearEvent(f);
            GsiState dead = State(150, 100, 0, 0, 0, "tpscroll");
            dead.HeroAlive = false; dead.HeroHealth = 0; dead.RespawnSeconds = 20;
            Call(f, "EvaluateCoachEvents", dead);
            Check(!((string)GetField(f, "_lastEventText")).StartsWith("Где фармить:") && (int)GetField(f, "_nextFarmAdviceAt") == 150, "dead: farm advice postponed (death event only): " + (string)GetField(f, "_lastEventText"));

            // --- Reset for new match resets situational timers ---
            SetField(f, "_nextFarmAdviceAt", 9999); SetField(f, "_nextSoloAdviceAt", 9999); SetField(f, "_tpMissingSince", 500); SetField(f, "_lastTpRemindAt", 400);
            Call(f, "ResetCoachForNewMatch");
            Check((int)GetField(f, "_nextFarmAdviceAt") == 150 && (int)GetField(f, "_nextSoloAdviceAt") == 270 && (int)GetField(f, "_tpMissingSince") == -1 && (int)GetField(f, "_lastTpRemindAt") == -9999, "ResetCoachForNewMatch resets reminders");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL REMINDERS TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
