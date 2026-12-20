using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DotaAssistant;

class CooldownPanelTest
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }
    static void UpdatePanel(MainForm f, GsiState st) { f.GetType().GetMethod("UpdateCooldownPanel", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { st }); }

    static void Shot(Form f, string path)
    {
        RECT r; GetWindowRect(f.Handle, out r);
        int w = r.Right - r.Left, hh = r.Bottom - r.Top;
        if (w <= 0 || hh <= 0) return;
        using (Bitmap bmp = new Bitmap(w, hh))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(58, 86, 62));
                IntPtr hdc = g.GetHdc();
                PrintWindow(f.Handle, hdc, 2);
                g.ReleaseHdc(hdc);
            }
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    static void MouseClick(CooldownForm cf, int x, int y)
    {
        MethodInfo md = typeof(CooldownForm).GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo mu = typeof(CooldownForm).GetMethod("OnMouseUp", BindingFlags.NonPublic | BindingFlags.Instance);
        MouseEventArgs e = new MouseEventArgs(MouseButtons.Left, 1, x, y, 0);
        md.Invoke(cf, new object[] { e });
        mu.Invoke(cf, new object[] { e });
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        AppSettings defs = new AppSettings();
        Check(defs.EnemyCooldownPanelEnabled, "defaults: enemy cooldown panel ON");
        Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
        int idBounty = 0, idSpectre = 0;
        foreach (KeyValuePair<int, HeroInfo> kv in meta)
        {
            if (kv.Value != null && kv.Value.Name == "Bounty Hunter") idBounty = kv.Key;
            if (kv.Value != null && kv.Value.Name == "Spectre") idSpectre = kv.Key;
        }
        Check(idBounty > 0 && idSpectre > 0, "hero ids Bounty Hunter=" + idBounty + " Spectre=" + idSpectre);

        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            // 1) enemy vision catalog
            EnemyVisionAbility ab;
            Check(EnemyVisionCatalog.TryMatch("Track", out ab) && ab.Display == "Track" && ab.OwnerHero == "Bounty Hunter" && ab.Cooldown == 5, "catalog Track (Bounty Hunter, 5s)");
            Check(EnemyVisionCatalog.TryMatch("bounty_hunter_track", out ab) && ab.Display == "Track", "catalog internal name bounty_hunter_track");
            Check(EnemyVisionCatalog.TryMatch("Thundergod's Wrath", out ab) && ab.OwnerHero == "Zeus" && ab.Cooldown == 90, "catalog Thundergod's Wrath (Zeus, 90s)");
            Check(EnemyVisionCatalog.TryMatch("Haunt", out ab) && ab.OwnerHero == "Spectre" && ab.Cooldown == 140, "catalog Haunt (Spectre, 140s)");
            Check(!EnemyVisionCatalog.TryMatch("Blade Fury", out ab), "catalog rejects non-vision Blade Fury");
            EnemyVisionAbility prim = EnemyVisionCatalog.PrimaryForHero("Slardar");
            Check(prim != null && prim.OwnerHero == "Slardar", "primary ability for Slardar: " + (prim != null ? prim.Display : "null"));

            // 2) GSI draft persisted across hero selection and used when draft block disappears later
            Check(GsiServer.BuildConfig(59231).Contains("\"draft\"         \"1\""), "GSI config enables draft block");
            SetField(f, "_savedDraftTeam2", new List<int>()); SetField(f, "_savedDraftTeam3", new List<int>()); SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_enemyHeroIds", new List<int>()); SetField(f, "_enemyPanelNames", new List<string>());
            GsiState draftSt = new GsiState();
            draftSt.Activity = "playing"; draftSt.GameState = "DOTA_GAMERULES_STATE_STRATEGY_TIME"; draftSt.MatchId = "777";
            draftSt.TeamName = "radiant"; draftSt.HeroId = 0;
            draftSt.DraftTeam2.Add(8); draftSt.DraftTeam3.Add(idSpectre); draftSt.DraftTeam3.Add(idBounty);
            Call(f, "UpdateEnemiesFromGsi", draftSt);
            List<int> gotEnemies = GetField(f, "_enemyHeroIds") as List<int>;
            Check(gotEnemies != null && gotEnemies.Contains(idSpectre) && gotEnemies.Contains(idBounty) && !gotEnemies.Contains(8), "draft captures enemy team: " + (gotEnemies != null ? string.Join(",", gotEnemies.ConvertAll(delegate(int x) { return x.ToString(); }).ToArray()) : "null"));
            // hero selection / next GSI states without draft block: saved draft still resolves enemy team
            GsiState noDraftSt = new GsiState();
            noDraftSt.Activity = "playing"; noDraftSt.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; noDraftSt.MatchId = "777";
            noDraftSt.TeamName = ""; noDraftSt.HeroId = 8; noDraftSt.ClockTime = 300; noDraftSt.HeroAlive = true;
            Call(f, "UpdateEnemiesFromGsi", noDraftSt);
            gotEnemies = GetField(f, "_enemyHeroIds") as List<int>;
            Check(gotEnemies != null && gotEnemies.Contains(idSpectre) && gotEnemies.Contains(idBounty) && !gotEnemies.Contains(8), "saved draft works when later GSI has no draft block (even TeamName empty, resolved by local hero)");
            List<int> resolved = (List<int>)Call(f, "GetEnemyHeroIds", noDraftSt);
            Check(resolved.Contains(idSpectre) && resolved.Contains(idBounty), "GetEnemyHeroIds uses saved draft teams");

            // 2.2) picker form + manual fallback instead of infinite 'waiting draft'
            EnemyPickerForm pf = new EnemyPickerForm("Bounty Hunter");
            pf.StartPosition = FormStartPosition.Manual; pf.Location = new Point(-4000, -4000);
            pf.Show(); Application.DoEvents();
            Check(pf.SelectedCsv == "Bounty Hunter", "picker preselects saved manual enemy: " + pf.SelectedCsv);
            pf.SetHeroChecked("Spectre", true);
            Check(pf.SelectedCsv == "Bounty Hunter,Spectre", "picker returns selected enemies csv: " + pf.SelectedCsv);
            pf.Close(); pf.Dispose();

            // 3) panel visible with no GSI/old overlay; clickable non-activating style
            AppSettings s = GetField(f, "_settings") as AppSettings;
            s.EnemyCooldownPanelEnabled = true; s.EnemyManualHeroes = "";
            s.EnemyCooldownScale = 100; s.EnemyCooldownOpacity = 86;
            s.EnemyCooldownUseCustomPos = true; s.EnemyCooldownLeft = -4000; s.EnemyCooldownTop = -4000;
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            UpdatePanel(f, null);
            Application.DoEvents();
            CooldownForm cf = GetField(f, "_cooldownForm") as CooldownForm;
            OverlayForm ov = ((OverlayService)GetField(f, "_overlayService")).Window;
            Check(cf != null && cf.Visible, "enemy cooldown window visible with no GSI/old overlay");
            Check(ov == null || !ov.Visible, "old overlay NOT forced/visible (window independent)");
            if (cf == null) { Console.WriteLine("FAILED: no cooldown form"); return 1; }
            Check(cf.RowCount == 0 && cf.Width == 210 && cf.Height == 54, "empty window size: " + cf.Width + "x" + cf.Height);
            string emptyText = cf.EmptyText;
            Check(emptyText == "Dota 2 не запущена" || emptyText == "Ожидание матча Dota 2", "empty text: " + emptyText);
            Check(cf.Location.X == scr.Left - cf.Width + 80 && cf.Location.Y == scr.Top, "custom pos clamped on-screen: " + cf.Location);
            cf.Location = new Point(-4000, -4000);
            int ex = GetWindowLong(cf.Handle, -20);
            Check((ex & 0x20) == 0 && (ex & 0x08000000) != 0 && (ex & 0x80) != 0 && (ex & 0x00000008) != 0, "window style: clickable, NOACTIVATE+TOOLWINDOW+TOPMOST, NOT transparent (0x" + ex.ToString("X8") + ")");
            Shot(cf, @"C:\Temp\opencode\ui_enemy_cooldown_empty.png");

            // 3.1) in match without draft and without manual list: picker row shown instead of infinite waiting
            GsiState matchSt = new GsiState();
            matchSt.Activity = "playing"; matchSt.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; matchSt.HeroId = 8; matchSt.ClockTime = 300; matchSt.TeamName = "radiant";
            SetField(f, "_savedDraftTeam2", new List<int>()); SetField(f, "_savedDraftTeam3", new List<int>()); SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_enemyHeroIds", new List<int>());
            UpdatePanel(f, matchSt);
            Application.DoEvents();
            Check(cf.RowCount == 1 && cf.GetRowsDebug().Contains("Выбрать врагов вручную"), "in match without draft: picker row instead of infinite wait: " + cf.GetRowsDebug());
            // manual selection path (also used when draft unavailable): ready rows appear instantly
            s.EnemyManualHeroes = "Bounty Hunter,Spectre";
            UpdatePanel(f, matchSt);
            Application.DoEvents();
            Check(cf.RowCount == 2, "manual enemy rows shown: " + cf.GetRowsDebug());
            Check(cf.GetRowsDebug() == "Bounty Hunter — Track ≈0s; Spectre — Haunt ≈0s", "ready rows debug: " + cf.GetRowsDebug());
            Check(cf.Width == 246 && cf.Height == 95, "2 ready rows size: " + cf.Width + "x" + cf.Height);
            cf.Location = new Point(-4000, -4000);
            Shot(cf, @"C:\Temp\opencode\ui_enemy_cooldown_ready.png");

            // 5) manual click on row starts cooldown INSTANTLY (no AI wait, no delay)
            MouseClick(cf, 50, 27); // header=22, first row 22..48
            Application.DoEvents();
            System.Collections.IDictionary entries = GetField(f, "_enemyCooldownEntries") as System.Collections.IDictionary;
            Check(entries != null && entries.Count == 1, "click on row starts cooldown instantly (entries=" + (entries != null ? entries.Count : -1) + ")");
            Check(cf.GetRowsDebug() == "Bounty Hunter — Track ≈5s; Spectre — Haunt ≈0s", "after click rows: " + cf.GetRowsDebug());
            ToolStripStatusLabel foot = GetField(f, "lblFoot") as ToolStripStatusLabel;
            string manEv = (string)GetField(f, "_lastEventText");
            Check(manEv.Contains("Враг Bounty Hunter применил Track") && manEv.Contains("КД примерно 5 сек"), "manual click announces enemy cast (voice/event): " + manEv);
            Check(foot != null && foot.Text.Contains("Bounty Hunter применил Track"), "foot confirmation: " + (foot != null ? foot.Text : "null"));
            string tip = (string)Call(f, "GetEnemyCooldownTip");
            Check(tip == "КД врагов: Bounty Hunter — Track — ≈5 сек.", "overlay tip after manual click: " + tip);

            // 6) second manual cast (Spectre | Haunt) also starts cooldown and announces
            SetField(f, "_lastEventText", "");
            Call(f, "OnCooldownRowClicked", "Spectre|Haunt");
            Application.DoEvents();
            UpdatePanel(f, null);
            Application.DoEvents();
            string ev = (string)GetField(f, "_lastEventText");
            Check(ev.Contains("Враг Spectre применил Haunt") && ev.Contains("140"), "second cast announced: " + ev);
            Check(cf.RowCount == 2 && cf.GetRowsDebug().Contains("Bounty Hunter — Track ≈5s") && cf.GetRowsDebug().Contains("Spectre — Haunt ≈140s"), "both enemy rows on cd: " + cf.GetRowsDebug());
            tip = (string)Call(f, "GetEnemyCooldownTip");
            Check(tip.StartsWith("КД врагов:") && tip.Contains("Bounty Hunter — Track — ≈5 сек") && tip.Contains("Spectre — Haunt — ≈140 сек"), "overlay tip both: " + tip);
            Shot(cf, @"C:\Temp\opencode\ui_enemy_cooldown_panel.png");

            // 7) own GSI abilities never appear
            GsiState own = new GsiState();
            own.Activity = "playing"; own.HeroId = 8; own.ClockTime = 300; own.HeroNpcName = "npc_dota_hero_juggernaut";
            own.Abilities.Add(new GsiAbility { Slot = "ability0", Name = "juggernaut_blade_fury", Level = 4, Cooldown = 8 });
            UpdatePanel(f, own);
            Application.DoEvents();
            Check(!cf.GetRowsDebug().Contains("Blade Fury") && cf.GetRowsDebug().Contains("Bounty Hunter — Track"), "own abilities not shown: " + cf.GetRowsDebug());

            // 8) expiry falls back to ready rows; empty without draft
            foreach (object o in entries.Values) { object e = o; e.GetType().GetField("CastAtUtc").SetValue(e, DateTime.UtcNow.AddMinutes(-10)); }
            UpdatePanel(f, null);
            Application.DoEvents();
            Check(entries.Count == 0 && cf.GetRowsDebug() == "Bounty Hunter — Track ≈0s; Spectre — Haunt ≈0s", "expired cooldowns -> ready rows: " + cf.GetRowsDebug());
            s.EnemyManualHeroes = "";
            SetField(f, "_enemyHeroIds", new List<int>());
            UpdatePanel(f, null);
            Application.DoEvents();
            Check(cf.RowCount == 0, "no manual/draft -> no rows");
            Call(f, "ResetEnemyCooldownTracker");
            Check(((System.Collections.ICollection)GetField(f, "_enemyCooldownEntries")).Count == 0, "ResetEnemyCooldownTracker clears entries");

            // 9) own toggle/scale/opacity independent from overlay
            s.EnemyCooldownPanelEnabled = false;
            UpdatePanel(f, null);
            Application.DoEvents();
            Check(!cf.Visible, "hidden when EnemyCooldownPanelEnabled=false");
            s.EnemyCooldownPanelEnabled = true;
            s.EnemyCooldownScale = 125; s.EnemyCooldownOpacity = 70;
            s.OverlayScale = 75; s.OverlayOpacity = 50;
            UpdatePanel(f, null);
            Application.DoEvents();
            Check(cf.Width == (int)Math.Round(210 * 1.25) && Math.Abs(cf.Opacity - 0.70) < 0.02, "own scale/opacity independent: " + cf.Width + "x" + cf.Height + " opacity=" + cf.Opacity.ToString("0.00"));
            s.EnemyCooldownScale = 100; s.EnemyCooldownOpacity = 86; s.OverlayScale = 100; s.OverlayOpacity = 86;
            UpdatePanel(f, null);
            Application.DoEvents();

            // 10) Ctrl+Shift+E does not force old overlay; window stays clickable/non-activating
            Call(f, "ToggleOverlayInteractive");
            Application.DoEvents();
            OverlayForm ov2 = ((OverlayService)GetField(f, "_overlayService")).Window;
            int exI = GetWindowLong(cf.Handle, -20);
            Check(ov2 == null || !ov2.Visible, "Ctrl+Shift+E with old overlay off does NOT show old overlay");
            Check((exI & 0x20) == 0 && (exI & 0x08000000) != 0, "window stays clickable/NOACTIVATE (0x" + exI.ToString("X8") + ")");
            Check(foot != null && foot.Text.Contains("Окно «КД врагов»"), "foot hint when overlay off: " + (foot != null ? foot.Text : "null"));
            cf.Location = new Point(-3950, -3960);
            Call(f, "SaveCooldownPanelCustomPosition");
            Check(s.EnemyCooldownUseCustomPos && s.EnemyCooldownLeft == -3950 && s.EnemyCooldownTop == -3960, "own custom pos saved: " + s.EnemyCooldownLeft + "," + s.EnemyCooldownTop);
            cf.Location = new Point(-4000, -4000);

            // 11) tray toggle
            System.Windows.Forms.ToolStripMenuItem trayItem = GetField(f, "_trayEnemyCooldownItem") as System.Windows.Forms.ToolStripMenuItem;
            Check(trayItem != null && trayItem.Text.Contains("вкл"), "tray item exists: " + (trayItem != null ? trayItem.Text : "null"));
            Call(f, "ToggleEnemyCooldownPanel");
            Application.DoEvents();
            Check(!s.EnemyCooldownPanelEnabled && trayItem.Text.Contains("выкл"), "tray toggle disables: " + trayItem.Text);
            Call(f, "ToggleEnemyCooldownPanel");
            Application.DoEvents();
            Check(s.EnemyCooldownPanelEnabled && cf.Visible && trayItem.Text.Contains("вкл"), "tray toggle enables: " + trayItem.Text);

            // 12) SettingsForm fits with new checkbox
            SettingsForm sf = new SettingsForm(new AppSettings());
            sf.StartPosition = FormStartPosition.Manual;
            sf.Location = new Point(-4000, -4000);
            sf.Show();
            Application.DoEvents();
            Thread.Sleep(250);
            Application.DoEvents();
            Check(sf.ClientSize.Width == 620 && sf.ClientSize.Height == 760, "SettingsForm compact size after AI removal: " + sf.ClientSize);
            Check(sf.GetType().GetField("chkEnemyAiScan", BindingFlags.NonPublic | BindingFlags.Instance) == null, "SettingsForm has no AI auto-scan checkbox");
            Shot(sf, @"C:\Temp\opencode\ui_settings_v1100.png");
            sf.Close(); sf.Dispose();

            s.EnemyCooldownPanelEnabled = false;
            UpdatePanel(f, null);
            Application.DoEvents();
        }
        finally
        {
            try { UpdatePanel(f, null); } catch { }
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL COOLDOWN PANEL TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
