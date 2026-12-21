using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class LastHitLearningTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n)
    {
        Type t = o.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (f != null) return f.GetValue(o);
            t = t.BaseType;
        }
        return null;
    }
    static void SetField(object o, string n, object v)
    {
        Type t = o.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (f != null) { f.SetValue(o, v); return; }
            t = t.BaseType;
        }
    }
    static object Call(object o, string n, params object[] args)
    {
        return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args);
    }
    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }
    static void DeleteDir(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    static CreepBarInfo MkBar(double fill, bool ally, int type)
    {
        CreepBarInfo b = new CreepBarInfo();
        b.Fill = fill; b.IsAlly = ally; b.CreepType = type; b.Width = 80; b.FilledPixels = (int)Math.Round(fill * 80);
        return b;
    }
    static LastHitLearningData DataWith(int heroId, params double[] latencies)
    {
        LastHitLearningData d = new LastHitLearningData();
        LastHitProfile gp = new LastHitProfile(); gp.HeroId = 0;
        LastHitProfile hp = new LastHitProfile(); hp.HeroId = heroId;
        foreach (double ms in latencies)
        {
            gp.LatencySamples++; gp.SumLatencyMs += ms; gp.Hits++;
            hp.LatencySamples++; hp.SumLatencyMs += ms; hp.Hits++;
        }
        d.Profiles.Add(gp);
        if (heroId > 0) d.Profiles.Add(hp);
        return d;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        string learnDir = AppPaths.LearningDir;
        string backupDir = Path.Combine(Path.GetTempPath(), "da_learning_backup_" + Guid.NewGuid().ToString("N"));
        bool hadLearning = Directory.Exists(learnDir);
        if (hadLearning) { try { CopyDir(learnDir, backupDir); DeleteDir(learnDir); } catch { } }

        try
        {
            // ---------- 1) Настройки ----------
            AppSettings defs = new AppSettings();
            Check(defs.LastHitLearningEnabled, "default LastHitLearningEnabled = true");

            // ---------- 2) Формула сдвига сигнала ----------
            Check(LastHitLearning.ComputeLeadMs(600, 4) == 0, "lead = 0 while samples < 5");
            Check(LastHitLearning.ComputeLeadMs(180, 10) == 0, "lead = 0 at good 180 ms reaction");
            Check(LastHitLearning.ComputeLeadMs(100, 10) == 0, "lead = 0 for fast reaction 100 ms");
            Check(LastHitLearning.ComputeLeadMs(430, 5) == 200, "lead 430 ms -> 200 ms: " + LastHitLearning.ComputeLeadMs(430, 5));
            Check(LastHitLearning.ComputeLeadMs(1000, 10) == 0, "implausible avg 1000 ms (pause/false star) gives no lead: " + LastHitLearning.ComputeLeadMs(1000, 10));
            Check(LastHitLearning.ComputeLeadMs(800, 10) == 300, "lead capped at 300 ms (step 20): " + LastHitLearning.ComputeLeadMs(800, 10));
            Check(LastHitLearning.ComputeLeadMs(244, 10) == 60, "lead rounded to 20 ms: " + LastHitLearning.ComputeLeadMs(244, 10));
            Check(LastHitLearning.ComputeLeadMs(double.NaN, 10) == 0, "lead 0 for NaN");

            // ---------- 3) Ранний сигнал: запас HP и ShouldHit ----------
            Check(Math.Abs(LastHitLearning.EffectiveBonusHp(100, 0)) < 0.001, "no bonus at lead 0");
            Check(Math.Abs(LastHitLearning.EffectiveBonusHp(100, 200) - 12.0) < 0.001, "bonus HP 100 dmg @200 ms capped at 12: " + LastHitLearning.EffectiveBonusHp(100, 200));
            Check(Math.Abs(LastHitLearning.EffectiveBonusHp(100, 400) - 12.0) < 0.001, "bonus HP capped at 12% of damage: " + LastHitLearning.EffectiveBonusHp(100, 400));
            Check(LastHitLearning.EffectiveDamage(100, 0) == 100 && LastHitLearning.EffectiveDamage(100, 200) == 112 && LastHitLearning.EffectiveDamage(100, 400) == 112, "effective damage 100 -> 112 cap: " + LastHitLearning.EffectiveDamage(100, 200) + " / " + LastHitLearning.EffectiveDamage(100, 400));
            CreepBarInfo bar = MkBar(105.0 / 550.0, false, LastHitVision.CreepMelee); // 105 HP; 100 raw vs armor 2 = 89.29 (+бонус 20 -> 107.14)
            Check(!LastHitVision.ShouldHit(bar, 100, 0), "105 HP vs 100 raw melee (89.29 after armor 2): no signal without bonus");
            Check(LastHitVision.ShouldHit(bar, 100, 0, 20.0), "105 HP: early signal with +20 bonus HP (107.14 after armor 2)");
            CreepBarInfo far = MkBar(115.0 / 550.0, false, LastHitVision.CreepMelee); // 115 HP > 107.14
            Check(!LastHitVision.ShouldHit(far, 100, 0, 20.0), "115 HP still above 107.14 after armor 2 -> red");
            CreepBarInfo deny = MkBar(0.60, true, LastHitVision.CreepRanged); // 144 HP, above 50%
            Check(!LastHitVision.ShouldHit(deny, 200, 0, 60.0), "deny 50% rule holds even with bonus HP");
            CreepBarInfo denyLow = MkBar(0.20, true, LastHitVision.CreepRanged); // 60 HP (ranged max 300), below 50%
            Check(!LastHitVision.ShouldHit(denyLow, 55, 0), "deny 60 HP vs 55 dmg: no signal without bonus");
            Check(LastHitVision.ShouldHit(denyLow, 55, 0, 10.0), "deny below 50% gets early signal with +10 bonus HP");

            // ---------- 4) Профиль: запись, смешивание, промахи, сохранение ----------
            LastHitLearning.Clear();
            LastHitLearning.RecordSample(8, 300);
            LastHitLearning.RecordSample(8, 400);
            LastHitLearning.RecordSample(44, 500);
            LastHitLearning.RecordMiss(8);
            LastHitLearningData d = LastHitLearning.Load();
            LastHitProfile gp = LastHitLearning.FindProfile(d, 0);
            LastHitProfile h8 = LastHitLearning.FindProfile(d, 8);
            LastHitProfile h44 = LastHitLearning.FindProfile(d, 44);
            Check(gp != null && gp.LatencySamples == 3 && gp.Hits == 3 && gp.Misses == 1 && Math.Abs(gp.SumLatencyMs - 1200) < 0.001, "global profile: 3 samples sum 1200, 1 miss");
            Check(h8 != null && h8.LatencySamples == 2 && Math.Abs(h8.AvgLatencyMs - 350) < 0.001 && h8.Misses == 1, "hero 8 profile: 2 samples avg 350, 1 miss");
            Check(h44 != null && h44.LatencySamples == 1 && Math.Abs(h44.AvgLatencyMs - 500) < 0.001 && h44.Misses == 0, "hero 44 profile: 1 sample avg 500, 0 miss");
            Check(LastHitLearning.GetLeadMs(d, 8) == 0, "lead still 0 with only 3 samples");
            Check(File.Exists(LastHitLearning.FilePath) && LastHitLearning.FilePath.EndsWith(Path.Combine("learning", "last_hit_profile.json")), "profile saved locally: " + LastHitLearning.FilePath);

            for (int i = 0; i < 3; i++) LastHitLearning.RecordSample(8, 400);
            LastHitLearning.ResetCache();
            LastHitLearningData d2 = LastHitLearning.Load();
            gp = LastHitLearning.FindProfile(d2, 0);
            Check(gp != null && gp.LatencySamples == 6 && gp.Hits == 6 && gp.Misses == 1 && Math.Abs(gp.AvgLatencyMs - 400.0) < 0.001, "profile persisted after ResetCache: 6 samples avg 400");
            double lead8 = LastHitLearning.GetLeadMs(d2, 8); // личный профиль 5 проб (ср. 380 мс) смешан с общим (400 мс) -> ср. ~392 -> 160 мс
            Check(lead8 == 160, "hero 8 lead (blended personal 380 ms + global 400 ms) = 160 ms: " + lead8);
            double leadOther = LastHitLearning.GetLeadMs(d2, 99);
            Check(leadOther == 180, "unknown hero uses global profile: " + leadOther);

            // смешивание личного и общего профиля: 8 личных проб по 200 мс + 10 общих по 500 мс (включая 8 личных → sum 5000)
            LastHitLearningData blend = new LastHitLearningData();
            LastHitProfile bg = new LastHitProfile(); bg.HeroId = 0; bg.LatencySamples = 10; bg.SumLatencyMs = 5000;
            LastHitProfile bh = new LastHitProfile(); bh.HeroId = 8; bh.LatencySamples = 8; bh.SumLatencyMs = 1600;
            blend.Profiles.Add(bg); blend.Profiles.Add(bh);
            double lb = LastHitLearning.GetLeadMs(blend, 8); // avg = 0.5*200 + 0.5*500 = 350 -> lead 136 -> 140
            Check(lb == 140, "blended hero/global lead for hero 8 = 140 ms: " + lb);
            Check(LastHitLearning.GetLeadMs(blend, 44) == 260, "hero without samples uses global avg 500 -> lead 260: " + LastHitLearning.GetLeadMs(blend, 44));
            LastHitLearningData fast = DataWith(8, 100, 120, 110, 90, 130, 105);
            Check(LastHitLearning.GetLeadMs(fast, 8) == 0, "fast player (avg ~109 ms) gets no shift");
            LastHitLearningData slow = DataWith(8, 420, 430, 440, 410, 425, 435);
            Check(LastHitLearning.GetLeadMs(slow, 8) == 200, "slow player (avg ~427 ms) gets 200 ms lead: " + LastHitLearning.GetLeadMs(slow, 8));

            // ложные ранние звёзды/паузы: слишком длинные задержки не попадают в профиль реакции
            LastHitLearning.Clear();
            LastHitLearning.RecordSample(8, 1200);
            LastHitLearning.RecordSample(8, 50);
            LastHitLearning.RecordSample(8, 400);
            LastHitLearningData clean = LastHitLearning.Load();
            LastHitProfile cgp = LastHitLearning.FindProfile(clean, 0);
            Check(cgp != null && cgp.Hits == 3 && cgp.LatencySamples == 1 && Math.Abs(cgp.AvgLatencyMs - 400) < 0.001, "only plausible latencies 80..800 ms counted (hits 3, samples 1 avg 400)");
            // если промахов намного больше добиваний — обучение не сдвигает сигнал раньше
            LastHitLearningData missHeavy = DataWith(8, 300, 400, 300, 400, 300);
            LastHitProfile mg = LastHitLearning.FindProfile(missHeavy, 0);
            mg.Misses = mg.Hits * 2 + 5;
            Check(LastHitLearning.GetLeadMs(missHeavy, 8) == 0, "miss-heavy profile pauses early signal (misses > 2*hits+4)");
            mg.Misses = 2;
            Check(LastHitLearning.GetLeadMs(missHeavy, 8) > 0, "profile with normal hits resumes early signal: " + LastHitLearning.GetLeadMs(missHeavy, 8));
            // миграция старого «отравленного» профиля (v1, средняя задержка 1116 мс) — замеры сброшены
            LastHitLearning.Clear();
            File.WriteAllText(LastHitLearning.FilePath, "{\"Version\":1,\"Profiles\":[{\"HeroId\":0,\"LatencySamples\":26,\"SumLatencyMs\":29025.759,\"Misses\":167,\"Hits\":26}],\"Sessions\":[]}", new UTF8Encoding(false));
            LastHitLearning.ResetCache();
            LastHitLearningData migrated = LastHitLearning.Load();
            LastHitProfile mgp = LastHitLearning.FindProfile(migrated, 0);
            Check(migrated.Version == LastHitLearning.DataVersion && mgp != null && mgp.LatencySamples == 0 && mgp.Hits == 26 && mgp.Misses == 167 && LastHitLearning.GetLeadMs(migrated, 74) == 0, "v1 poisoned profile migrated: latency samples reset, hits/misses kept, lead 0");

            // ---------- 5) Сводки ----------
            string sumLow = LastHitLearning.Summary(DataWith(8, 300, 350), 8);
            Check(sumLow.Contains("учится: 2/5"), "summary while learning: " + sumLow);
            string sumOk = LastHitLearning.Summary(slow, 8);
            Console.WriteLine("SUMMARY: " + sumOk);
            Check(sumOk.Contains("сигнал раньше на 200 мс") && sumOk.Contains("ср. 427 мс") && sumOk.Contains("6 проб"), "summary with lead: " + sumOk);
            Check(LastHitLearning.Summary(null, 8) == "", "summary null-safe");
            Check(LastHitLearning.Summary(fast, 8).Contains("темп идеальный"), "summary for fast player: " + LastHitLearning.Summary(fast, 8));
            string shortLow = LastHitLearning.ShortHint(DataWith(8, 300, 350), 8, DateTime.Now);
            Check(shortLow.Contains("🧠 2/5"), "short hint while learning: " + shortLow);

            // ---------- 6) История тренировок и прогресс за неделю ----------
            LastHitLearning.Clear();
            DateTime now = new DateTime(2026, 12, 20, 12, 0, 0);
            LastHitLearningData hist = new LastHitLearningData();
            LastHitSession sOld = new LastHitSession(); sOld.At = now.AddDays(-9).ToString("yyyy-MM-dd HH:mm"); sOld.Taken = 12; sOld.Missed = 8; // 60%
            LastHitSession sNew = new LastHitSession(); sNew.At = now.AddDays(-2).ToString("yyyy-MM-dd HH:mm"); sNew.Taken = 18; sNew.Missed = 2; // 90%
            LastHitSession sOld2 = new LastHitSession(); sOld2.At = now.AddDays(-20).ToString("yyyy-MM-dd HH:mm"); sOld2.Taken = 1; sOld2.Missed = 99; // вне окна 14 дней
            hist.Sessions.Add(sOld); hist.Sessions.Add(sNew); hist.Sessions.Add(sOld2);
            int la, pa, lc, pc;
            Check(LastHitLearning.WeekTrend(hist, now, out la, out pa, out lc, out pc) && la == 90 && pa == 60 && lc == 20 && pc == 20, "week trend: last 7d 90%, prev 7d 60%: " + la + "/" + pa + " counts " + lc + "/" + pc);
            string wt = LastHitLearning.WeekTrendText(hist, now);
            Console.WriteLine("WEEK: " + wt);
            Check(wt.Contains("за 7 дней: 90%") && wt.Contains("+30%") && wt.Contains("прошлой неделе: 60%") && wt.Contains("окон: 20"), "week trend text: " + wt);
            Check(LastHitLearning.WeekTrendText(new LastHitLearningData(), now) == "", "week trend empty without sessions");

            LastHitLearning.RecordSession(8, 20, 5, 7, 600);
            LastHitLearningData sd = LastHitLearning.Load();
            Check(sd.Sessions.Count == 1 && sd.Sessions[0].Taken == 20 && sd.Sessions[0].Missed == 5 && sd.Sessions[0].Accuracy == 80 && sd.Sessions[0].BestStreak == 7 && sd.Sessions[0].DurationSec == 600, "training session recorded: 80% accuracy");
            LastHitLearning.RecordSession(8, 0, 0, 0, 0);
            Check(LastHitLearning.Load().Sessions.Count == 1, "empty session ignored");
            Check(LastHitLearning.WeekTrendText(LastHitLearning.Load(), DateTime.Now).Contains("за 7 дней: 80%"), "saved session shows in week trend: " + LastHitLearning.WeekTrendText(LastHitLearning.Load(), DateTime.Now));
            string sh = LastHitLearning.ShortHint(sd, 8, DateTime.Now);
            Check(sh.Contains("7д 80%"), "short hint includes 7-day accuracy: " + sh);

            LastHitLearning.Clear();
            Check(!File.Exists(LastHitLearning.FilePath) && LastHitLearning.Load().Profiles.Count == 0 && LastHitLearning.Load().Sessions.Count == 0, "clear removes profile file and data");

            // ---------- 7) MainForm: трей, профиль в подсказке сигнала, панель тренировки ----------
            string settingsPath = AppPaths.SettingsFile;
            byte[] backup2 = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            MainForm f = new MainForm(true);
            IntPtr h = f.Handle;
            try
            {
                try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
                try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
                AppSettings fs = GetField(f, "_settings") as AppSettings;
                fs.LastHitLearningEnabled = true;
                ToolStripMenuItem tray = GetField(f, "_trayLastHitLearningItem") as ToolStripMenuItem;
                Check(tray != null && tray.Text == "Обучение ластхита: вкл", "tray item for last-hit learning exists: " + (tray != null ? tray.Text : "null"));
                Check(GetField(f, "_trayResetLearningItem") != null, "tray item to reset learning data exists");

                // профиль применяется: 6 проб по 400 мс → сигнал раньше на 180 мс (бонус HP 21.6% урона)
                LastHitLearningData prof = DataWith(8, 400, 400, 400, 400, 400, 400);
                SetField(f, "_lhLearning", prof);
                double lead = (double)Call(f, "CurrentLastHitLeadMs", 8);
                Check(lead == 180, "MainForm applies learned lead for hero: " + lead);
                Check(Math.Abs(LastHitLearning.EffectiveBonusHp(100, lead) - 12.0) < 0.01, "hero dmg 100 with learned lead -> +12 bonus HP cap");
                Call(f, "ToggleLastHitLearning");
                Check(!fs.LastHitLearningEnabled && tray.Text == "Обучение ластхита: выкл", "tray toggle disables learning: " + tray.Text);
                Check((double)Call(f, "CurrentLastHitLeadMs", 8) == 0.0, "disabled learning -> no lead shift");
                Call(f, "ToggleLastHitLearning");
                Check(fs.LastHitLearningEnabled && tray.Text == "Обучение ластхита: вкл", "tray toggle re-enables learning: " + tray.Text);
                Check((double)Call(f, "CurrentLastHitLeadMs", 8) == 180, "re-enabled learning -> lead back");

                // панель тренировки: подсказка показывает обучение, строк по-прежнему 6
                fs.LastHitTrainingEnabled = true;
                fs.LotusControllerEnabled = false; fs.RunesRoshanTrackerEnabled = false; fs.EnemyCooldownPanelEnabled = false; fs.InvokerCooldownPanelEnabled = false;
                fs.EnemyCooldownScale = 100; fs.EnemyCooldownOpacity = 86;
                Call(f, "ResetLastHitTrainingStats");
                GsiState m = new GsiState();
                m.Activity = "playing"; m.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; m.MatchId = "T1"; m.HeroId = 8; m.ClockTime = 300; m.HeroAlive = true; m.TeamName = "radiant";
                m.LastHits = 10; m.Denies = 2;
                SetField(f, "_demoState", m);
                Call(f, "UpdateLastHitCounters", m);
                Call(f, "UpdateLastHitTrainingPanel", m);
                Application.DoEvents();
                CooldownForm cf = GetField(f, "_trainingForm") as CooldownForm;
                Check(cf != null && cf.Visible, "training panel visible");
                if (cf != null)
                {
                    Console.WriteLine("TRAINING HINT: " + cf.Hint);
                    Check(cf.Hint.Contains("GSI-счётчики активны") && cf.Hint.Contains("раньше на 180 мс"), "training panel hint shows learned signal shift: " + cf.Hint);
                }
                fs.LastHitTrainingEnabled = false;
                try { Call(f, "UpdateLastHitTrainingPanel", m); } catch { }
            }
            finally
            {
                try { f.Close(); f.Dispose(); } catch { }
                try { if (backup2 != null) File.WriteAllBytes(settingsPath, backup2); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
            }
        }
        finally
        {
            try { LastHitLearning.ResetCache(); } catch { }
            try { DeleteDir(learnDir); } catch { }
            if (hadLearning) { try { CopyDir(backupDir, learnDir); } catch { } try { DeleteDir(backupDir); } catch { } }
        }

        Console.WriteLine(_fail == 0 ? "ALL LAST HIT LEARNING TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
