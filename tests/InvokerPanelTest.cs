using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class InvokerPanelTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

    static GsiAbility Ab(string slot, string name, int level, double cd, bool passive)
    {
        GsiAbility a = new GsiAbility();
        a.Slot = slot; a.Name = name; a.Level = level; a.Cooldown = cd; a.Passive = passive;
        return a;
    }
    static GsiAbility Ab(string slot, string name, int level, double cd) { return Ab(slot, name, level, cd, false); }

    static GsiState St(string matchId, DateTime receivedAt, params GsiAbility[] abs)
    {
        GsiState st = new GsiState();
        st.Activity = "playing";
        st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS";
        st.MatchId = matchId;
        st.HeroId = 74;
        st.HeroNpcName = "npc_dota_hero_invoker";
        st.ClockTime = 300;
        st.HeroAlive = true;
        st.TeamName = "radiant";
        st.ReceivedAt = receivedAt;
        foreach (GsiAbility a in abs) st.Abilities.Add(a);
        return st;
    }

    static string RowDebug(List<CooldownForm.CooldownRow> rows)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) sb.Append("; ");
            CooldownForm.CooldownRow r = rows[i];
            sb.Append(r.Name + " " + (r.Approx ? "≈" : "") + ((int)Math.Ceiling(Math.Max(0, r.Remaining))) + "s");
        }
        return sb.ToString();
    }

    static CooldownForm.CooldownRow FindRow(List<CooldownForm.CooldownRow> rows, string name)
    {
        foreach (CooldownForm.CooldownRow r in rows) if (r.Name == name) return r;
        return null;
    }

    static string BuildJson(string slot4, double cd4, string slot5, double cd5, double invokeCd)
    {
        return "{\"provider\":{\"appid\":570}," +
            "\"map\":{\"matchid\":\"777\",\"clock_time\":300,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"}," +
            "\"player\":{\"accountid\":\"1\",\"activity\":\"playing\",\"gold\":100,\"team_name\":\"radiant\"}," +
            "\"hero\":{\"id\":74,\"name\":\"npc_dota_hero_invoker\",\"level\":6,\"alive\":true,\"health\":900,\"max_health\":1000}," +
            "\"abilities\":{" +
            "\"ability0\":{\"name\":\"invoker_quas\",\"level\":4}," +
            "\"ability1\":{\"name\":\"invoker_wex\",\"level\":4}," +
            "\"ability2\":{\"name\":\"invoker_exort\",\"level\":4}," +
            "\"ability3\":{\"name\":\"invoker_invoke\",\"level\":1,\"cooldown\":" + invokeCd.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}," +
            "\"ability4\":{\"name\":\"" + slot4 + "\",\"level\":0,\"cooldown\":" + cd4.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}," +
            "\"ability5\":{\"name\":\"" + slot5 + "\",\"level\":0,\"cooldown\":" + cd5.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}}";
    }

    static string ShotNameCombo(string toggler)
    {
        return toggler;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        // 1) Каталог invoked-способностей Invoker
        string disp;
        InvokerSkillCatalog.InvokedSpell info;
        Check(InvokerSkillCatalog.TryGetInvoked("invoker_cold_snap", out info) && info.Display == "Cold Snap" && info.Cooldown > 5, "catalog Cold Snap");
        Check(InvokerSkillCatalog.TryGetInvoked("invoker_chaos_meteor", out info) && info.Display == "Chaos Meteor", "catalog Chaos Meteor");
        Check(InvokerSkillCatalog.TryGetInvoked("invoker_deafening_blast", out info) && info.Display == "Deafening Blast", "catalog Deafening Blast");
        Check(!InvokerSkillCatalog.TryGetInvoked("invoker_quas", out info), "catalog rejects Quas (orb, not invoked spell)");
        Check(!InvokerSkillCatalog.TryGetInvoked("juggernaut_blade_fury", out info), "catalog rejects non-invoker ability");
        Check(InvokerSkillCatalog.All.Count == 10, "catalog has 10 invoked spells: " + InvokerSkillCatalog.All.Count);
        Check(InvokerSkillCatalog.IsEmptySlotName("invoker_empty1") && InvokerSkillCatalog.IsEmptySlotName(""), "empty slot names detected");
        AppSettings defs = new AppSettings();
        Check(defs.InvokerCooldownPanelEnabled && !defs.InvokerCooldownUseCustomPos, "settings defaults: Invoker panel on, default position");

        // 2) GSI JSON parse: abilities 0..5 Invoker + invoked spell in slot
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":420,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"},\"player\":{\"accountid\":\"1\",\"activity\":\"playing\",\"gold\":100,\"team_name\":\"radiant\"},\"hero\":{\"id\":74,\"name\":\"npc_dota_hero_invoker\",\"level\":6,\"alive\":true,\"health\":900,\"max_health\":1000},\"items\":{},\"abilities\":{" +
            "\"ability0\":{\"name\":\"invoker_quas\",\"level\":4,\"passive\":false}," +
            "\"ability1\":{\"name\":\"invoker_wex\",\"level\":4,\"passive\":false}," +
            "\"ability2\":{\"name\":\"invoker_exort\",\"level\":4,\"passive\":false}," +
            "\"ability3\":{\"name\":\"invoker_invoke\",\"level\":1,\"cooldown\":0,\"passive\":false}," +
            "\"ability4\":{\"name\":\"invoker_cold_snap\",\"level\":0,\"cooldown\":12.5,\"passive\":false}," +
            "\"ability5\":{\"name\":\"invoker_empty2\",\"level\":0,\"cooldown\":0,\"passive\":false}}}";
        GsiState parsed = GsiServer.Parse(json);
        Check(parsed != null && parsed.HeroId == 74 && parsed.Abilities.Count == 6, "parse Invoker GSI abilities count: " + (parsed != null ? parsed.Abilities.Count : -1));
        if (parsed != null && parsed.Abilities.Count == 6)
        {
            Check(parsed.Abilities[3].Name == "invoker_invoke" && parsed.Abilities[4].Name == "invoker_cold_snap" && Math.Abs(parsed.Abilities[4].Cooldown - 12.5) < 0.001 && parsed.Abilities[5].Name == "invoker_empty2", "parse Invoker ability4 Cold Snap cooldown 12.5");
        }

        // 3) Трекер: готовые слоты и Invoke
        DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
        InvokerSkillTracker tr = new InvokerSkillTracker();
        GsiState sReady = St("777", t0,
            Ab("ability3", "invoker_invoke", 1, 0),
            Ab("ability4", "invoker_cold_snap", 0, 0),
            Ab("ability5", "invoker_empty2", 0, 0));
        tr.Observe(sReady, t0);
        List<CooldownForm.CooldownRow> rows = tr.BuildRows(sReady, t0);
        Console.WriteLine("ready rows: " + RowDebug(rows));
        Check(rows.Count == 2 && FindRow(rows, "Cold Snap") != null && FindRow(rows, "Invoke") != null, "ready Invoker: Cold Snap + Invoke rows");
        Check(FindRow(rows, "Cold Snap").Remaining == 0 && FindRow(rows, "Invoke").Remaining == 0, "ready rows show 0 cooldown");

        // 4) Каст: слот опустел -> локальный обратный отсчёт ≈16с, затем готово
        GsiState sCast = St("777", t0.AddSeconds(1),
            Ab("ability3", "invoker_invoke", 1, 0),
            Ab("ability4", "invoker_empty1", 0, 0),
            Ab("ability5", "invoker_empty2", 0, 0));
        tr.Observe(sCast, t0.AddSeconds(1));
        rows = tr.BuildRows(sCast, t0.AddSeconds(1));
        Console.WriteLine("after cast rows: " + RowDebug(rows));
        CooldownForm.CooldownRow cold = FindRow(rows, "Cold Snap");
        Check(cold != null && cold.Approx && cold.Remaining > 15.5 && cold.Remaining <= 16.01 && Math.Abs(cold.Total - 16.0) < 0.01, "cast Cold Snap -> approx 16s cooldown row: " + RowDebug(rows));
        rows = tr.BuildRows(sCast, t0.AddSeconds(5));
        cold = FindRow(rows, "Cold Snap");
        Check(cold != null && cold.Approx && Math.Abs(cold.Remaining - 12.0) < 0.15, "Cold Snap cooldown ticks locally (4s later ~12s): " + RowDebug(rows));
        rows = tr.BuildRows(sCast, t0.AddSeconds(17.1));
        Check(FindRow(rows, "Cold Snap") == null && FindRow(rows, "Invoke") != null && tr.CooldownCount == 0, "Cold Snap expires -> only ready Invoke: " + RowDebug(rows));

        // 5) Прямой cooldown из GSI для invoked-способности в слоте + локальный досчёт между состояниями
        InvokerSkillTracker tr2 = new InvokerSkillTracker();
        GsiState sTornado = St("778", t0,
            Ab("ability3", "invoker_invoke", 1, 0),
            Ab("ability4", "invoker_tornado", 0, 30.0),
            Ab("ability5", "invoker_empty2", 0, 0));
        tr2.Observe(sTornado, t0);
        rows = tr2.BuildRows(sTornado, t0);
        CooldownForm.CooldownRow tor = FindRow(rows, "Tornado");
        Check(tor != null && !tor.Approx && Math.Abs(tor.Remaining - 30.0) < 0.01, "GSI direct Tornado cooldown 30s: " + RowDebug(rows));
        rows = tr2.BuildRows(sTornado, t0.AddSeconds(2));
        tor = FindRow(rows, "Tornado");
        Check(tor != null && !tor.Approx && Math.Abs(tor.Remaining - 28.0) < 0.15, "direct cooldown ticks locally between GSI packets (~28s): " + RowDebug(rows));
        // слот опустел после наблюдавшегося прямого КД — не подменяем на ≈30с
        GsiState sTornadoEmpty = St("778", t0.AddSeconds(3), Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_empty1", 0, 0), Ab("ability5", "invoker_empty2", 0, 0));
        tr2.Observe(sTornadoEmpty, t0.AddSeconds(3));
        rows = tr2.BuildRows(sTornadoEmpty, t0.AddSeconds(3));
        tor = FindRow(rows, "Tornado");
        Check(tor != null && !tor.Approx && Math.Abs(tor.Remaining - 27.0) < 0.15, "slot empty after direct cooldown keeps direct countdown (~27s, not reset): " + RowDebug(rows));

        // 6) Замена слота другим invoked-скиллом (Invoke) — это не каст, КД не запускается
        InvokerSkillTracker tr3 = new InvokerSkillTracker();
        GsiState sA = St("779", t0, Ab("ability4", "invoker_cold_snap", 0, 0), Ab("ability5", "invoker_empty2", 0, 0), Ab("ability3", "invoker_invoke", 1, 0));
        tr3.Observe(sA, t0);
        GsiState sB = St("779", t0.AddSeconds(1), Ab("ability4", "invoker_chaos_meteor", 0, 0), Ab("ability5", "invoker_empty2", 0, 0), Ab("ability3", "invoker_invoke", 1, 0));
        tr3.Observe(sB, t0.AddSeconds(1));
        rows = tr3.BuildRows(sB, t0.AddSeconds(1));
        Check(FindRow(rows, "Chaos Meteor") != null && FindRow(rows, "Cold Snap") == null && tr3.CooldownCount == 0, "slot replaced by another invoked spell -> no false Cold Snap cooldown: " + RowDebug(rows));

        // 7) Invoke: прямой КД из GSI и локальный досчёт
        InvokerSkillTracker tr4 = new InvokerSkillTracker();
        GsiState sInv = St("780", t0, Ab("ability3", "invoker_invoke", 1, 5.0), Ab("ability4", "invoker_alacrity", 0, 0), Ab("ability5", "invoker_empty2", 0, 0));
        tr4.Observe(sInv, t0);
        rows = tr4.BuildRows(sInv, t0.AddSeconds(1));
        CooldownForm.CooldownRow inv = FindRow(rows, "Invoke");
        Check(inv != null && !inv.Approx && Math.Abs(inv.Remaining - 4.0) < 0.15, "Invoke direct cooldown 5s ticks to ~4s: " + RowDebug(rows));
        rows = tr4.BuildRows(sInv, t0.AddSeconds(6));
        inv = FindRow(rows, "Invoke");
        Check(inv != null && inv.Remaining == 0 && FindRow(rows, "Alacrity") != null, "Invoke cooldown ends -> ready row: " + RowDebug(rows));

        // 8) Сортировка активных КД по близости готовности
        InvokerSkillTracker tr5 = new InvokerSkillTracker();
        GsiState sSort = St("781", t0, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_cold_snap", 0, 0), Ab("ability5", "invoker_empty2", 0, 0));
        tr5.Observe(sSort, t0);
        // Cold Snap каст (слот 4 опустел) -> fallback 16; при этом в слот 5 заготовлен Tornado с прямым КД 10; Invoke 2
        GsiState sSort2 = St("781", t0.AddSeconds(1), Ab("ability3", "invoker_invoke", 1, 2.0), Ab("ability4", "invoker_empty1", 0, 0), Ab("ability5", "invoker_tornado", 0, 10.0));
        tr5.Observe(sSort2, t0.AddSeconds(1));
        rows = tr5.BuildRows(sSort2, t0.AddSeconds(1));
        Console.WriteLine("sorted active rows: " + RowDebug(rows));
        Check(rows[0].Name == "Invoke" && rows[1].Name == "Tornado" && rows[2].Name == "Cold Snap", "active cooldowns sorted by remaining (Invoke 2s, Tornado 10s, Cold Snap ~15s): " + RowDebug(rows));

        // 9) Смена героя/матча сбрасывает трекер
        GsiState sJug = new GsiState();
        sJug.HeroId = 8; sJug.MatchId = "782"; sJug.Activity = "playing"; sJug.ClockTime = 300; sJug.ReceivedAt = t0.AddSeconds(2);
        tr5.Observe(sJug, t0.AddSeconds(2));
        Check(tr5.CooldownCount == 0 && tr5.TrackedSlots == 0, "non-Invoker hero resets Invoker tracker");
        GsiState sNewMatch = St("999", t0.AddSeconds(3), Ab("ability4", "invoker_cold_snap", 0, 0), Ab("ability3", "invoker_invoke", 1, 0));
        InvokerSkillTracker tr6 = new InvokerSkillTracker();
        tr6.Observe(St("111", t0, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_tornado", 0, 25.0)), t0);
        Check(tr6.CooldownCount == 1, "tracker has active cooldown before match change");
        tr6.Observe(sNewMatch, t0.AddSeconds(3));
        Check(tr6.CooldownCount == 0 && FindRow(tr6.BuildRows(sNewMatch, t0.AddSeconds(3)), "Tornado") == null, "match change resets active cooldowns");

        // 10) История GSI (GsiServer): быстрые состояния доступны по Sequence
        GsiServer srv = new GsiServer(59232);
        srv.Start();
        Check(srv.StartError.Length == 0 && srv.Running, "GsiServer started on test port 59232: " + srv.StartError);
        try
        {
            using (WebClient wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                string[] jsons = new string[]
                {
                    BuildJson("invoker_cold_snap", 0, "invoker_empty2", 0, 0),
                    BuildJson("invoker_empty1", 0, "invoker_empty2", 0, 0),
                    BuildJson("invoker_chaos_meteor", 0, "invoker_empty2", 0, 3.0)
                };
                for (int i = 0; i < jsons.Length; i++) wc.UploadString("http://127.0.0.1:59232/", "POST", jsons[i]);
            }
            List<GsiState> hist = srv.GetStatesAfter(0);
            Check(hist != null && hist.Count == 3, "GSI history keeps 3 received states: " + (hist != null ? hist.Count : -1));
            if (hist != null && hist.Count == 3)
            {
                Check(hist[0].Sequence < hist[1].Sequence && hist[1].Sequence < hist[2].Sequence, "GSI history ordered by sequence");
                Check(hist[0].Abilities.Count > 4 && hist[0].Abilities[4].Name == "invoker_cold_snap" && hist[2].Abilities[4].Name == "invoker_chaos_meteor" && Math.Abs(hist[2].Abilities[3].Cooldown - 3.0) < 0.001, "GSI history preserves Invoker slot changes/cooldowns");
                List<GsiState> after1 = srv.GetStatesAfter(hist[0].Sequence);
                Check(after1.Count == 2 && after1[0].Sequence == hist[1].Sequence, "GetStatesAfter returns only newer states");
                // Проигрываем историю через трекер: каст Cold Snap (слот опустел) -> ≈16с, затем Invoke в Chaos Meteor
                InvokerSkillTracker trH = new InvokerSkillTracker();
                DateTime ht = DateTime.Now;
                trH.Observe(hist[0], ht);
                trH.Observe(hist[1], ht.AddMilliseconds(200));
                List<CooldownForm.CooldownRow> hr = trH.BuildRows(hist[1], ht.AddMilliseconds(200));
                CooldownForm.CooldownRow hc = FindRow(hr, "Cold Snap");
                Check(hc != null && hc.Approx && hc.Remaining > 15.5, "history replay detects Cold Snap cast via emptied slot: " + RowDebug(hr));
                trH.Observe(hist[2], ht.AddMilliseconds(400));
                hr = trH.BuildRows(hist[2], ht.AddMilliseconds(400));
                Check(FindRow(hr, "Cold Snap") != null && FindRow(hr, "Chaos Meteor") != null && FindRow(hr, "Invoke") != null, "history replay shows Cold Snap CD + new invoked Chaos Meteor + Invoke: " + RowDebug(hr));
            }
        }
        finally { try { srv.Stop(); srv.Dispose(); } catch { } }

        // 11) Комбо-конструктор Invoker: каталог, модель, авто-переключение, сериализация
        List<InvokerComboCatalog.SpellDef> ordered = InvokerComboCatalog.OrderedSpells();
        Check(ordered.Count == 10, "combo catalog has 10 invoked spells: " + ordered.Count);
        Check(ordered[0].Key == "invoker_cold_snap" && ordered[9].Key == "invoker_deafening_blast", "combo catalog order QWE");
        bool recipesOk = ordered.Count == 10;
        foreach (InvokerComboCatalog.SpellDef d in ordered)
            if (d.Recipe.Length != 3 || d.Abbrev.Length == 0 || d.Display.Length == 0) recipesOk = false;
        Check(recipesOk, "combo catalog recipes Q/W/E and abbrevs present");
        Check(InvokerComboCatalog.Recipe("invoker_chaos_meteor") == "WEE" && InvokerComboCatalog.Recipe(InvokerComboCatalog.ItemEul) == "", "recipe for spell and empty for item");
        Check(InvokerComboCatalog.IsItem("item_eul") && InvokerComboCatalog.IsItem("item_refresher") && !InvokerComboCatalog.IsItem("invoker_emp"), "item steps Eul/Refresher recognized");
        Check(InvokerComboCatalog.NormalizeKey(" INVOKER_SUN_STRIKE ") == "invoker_sun_strike" && InvokerComboCatalog.NormalizeKey("unknown") == "", "normalize keys");
        Check(InvokerComboCatalog.DisplayName("item_eul") == "Eul's Scepter" && InvokerComboCatalog.DisplayName("item_refresher") == "Refresher Orb", "item display names");
        Check(InvokerComboCatalog.IsValidStep("") && InvokerComboCatalog.IsValidStep("item_eul") && InvokerComboCatalog.IsValidStep("invoker_tornado") && !InvokerComboCatalog.IsValidStep("bad"), "IsValidStep validation");
        AppSettings comboDefs = new AppSettings();
        Check(comboDefs.InvokerComboAutoSwitcher && comboDefs.InvokerComboSelected == 0 && comboDefs.InvokerComboData == "", "settings defaults for Invoker combo model");
        Check(comboDefs.InvokerComboScale == 100 && comboDefs.InvokerComboOpacity == 90 && comboDefs.InvokerComboPosition == "top-center", "settings defaults for Invoker panel scale/opacity/position");
        Check(InvokerComboSettingsForm.PosToIndex("top-right") == 2 && InvokerComboSettingsForm.IndexToPos(3) == "bottom-center" && InvokerComboSettingsForm.IndexToPos(99) == "top-center", "Invoker settings position mapping");
        using (InvokerComboForm standalone = new InvokerComboForm(new InvokerComboModel()))
        {
            Check(standalone.Width == 420 && standalone.Height == 224, "compact Invoker form logical size 420x224: " + standalone.Width + "x" + standalone.Height);
            bool requested = false;
            standalone.SettingsRequested += delegate { requested = true; };
            MethodInfo md3 = typeof(InvokerComboForm).GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance);
            md3.Invoke(standalone, new object[] { new MouseEventArgs(MouseButtons.Right, 1, 50, 10, 0) });
            Check(requested, "right click on Invoker panel header requests settings dialog");
            standalone.ApplyLook(0.6f, 100);
            Check(standalone.Width == 252 && standalone.Height == 134, "Invoker panel 60% scale -> 252x134: " + standalone.Width + "x" + standalone.Height);
            standalone.ApplyLook(1.6f, 100);
            Check(standalone.Width == 672 && standalone.Height == 358, "Invoker panel 160% scale -> 672x358: " + standalone.Width + "x" + standalone.Height);
        }

        InvokerComboModel cm = new InvokerComboModel();
        Check(cm.AutoSwitcher && cm.SelectedCombo == 0 && cm.ActiveSlot == 0, "combo model defaults: auto on, combo #1, slot 1");
        Check(cm.ComboLength(0) == 4 && cm.GetStep(0, 0) == "item_eul" && cm.GetStep(0, 1) == "invoker_sun_strike" && cm.GetStep(0, 2) == "invoker_chaos_meteor" && cm.GetStep(0, 3) == "invoker_deafening_blast" && cm.GetStep(0, 4) == "", "default combo #1 Eul -> Sun Strike -> Chaos Meteor -> Deafening Blast");
        Check(cm.ComboLength(4) == 5 && cm.GetStep(4, 2) == "item_refresher", "default combo #5 contains Refresher step");
        Check(cm.ComboLength(5) == 3 && cm.GetStep(5, 0) == "invoker_ice_wall", "default combo #6 Ice Wall -> Deafening Blast -> Sun Strike");

        cm.SelectCombo(2);
        cm.ClearSelectedCombo();
        Check(cm.ComboLength(2) == 0 && cm.ActiveSlot == 0, "clear selected combo");
        Check(cm.AddStepToActive("invoker_sun_strike") && cm.GetStep(2, 0) == "invoker_sun_strike" && cm.ActiveSlot == 1, "add step to active slot advances slot");
        Check(cm.AddStepToActive("item_eul") && cm.GetStep(2, 1) == "item_eul", "add Eul item step");
        Check(!cm.AddStepToActive("bogus_spell") && cm.ActiveSlot == 2, "reject unknown step key");
        cm.SelectSlot(3);
        Check(cm.ActiveSlot == 3, "select slot 4");
        cm.SelectSlot(99);
        Check(cm.ActiveSlot == 5, "select slot clamps to last");
        cm.SetStep(2, 5, "invoker_emp");
        Check(cm.GetStep(2, 5) == "invoker_emp" && cm.ComboLength(2) == 2, "contiguous combo length stops at empty slot 3");
        cm.ClearSlot(2, 0);
        Check(cm.GetStep(2, 0) == "" && cm.ComboLength(2) == 0, "clear slot");

        string comboData = cm.Serialize();
        Check(comboData.Split(';').Length == 6 && comboData.Split(';')[0].Split(',').Length == 6, "serialize 6 combos x 6 slots");
        InvokerComboModel cm2 = InvokerComboModel.FromSettings(comboData, false, 4);
        Check(!cm2.AutoSwitcher && cm2.SelectedCombo == 4 && cm2.ComboLength(0) == 4 && cm2.ComboLength(5) == 3, "FromSettings restores combos, auto flag, selected combo");
        Check(cm2.GetStep(2, 5) == "invoker_emp" && cm2.GetStep(2, 0) == "" && cm2.GetStep(2, 1) == "item_eul", "FromSettings restores edited combo");
        InvokerComboModel cm3 = InvokerComboModel.FromSettings("broken;;;", true, 99);
        Check(cm3.SelectedCombo == 0 && cm3.ComboLength(0) == 4 && cm3.GetStep(0, 0) == "item_eul", "FromSettings invalid data falls back to defaults and clamps combo");

        InvokerComboModel am = new InvokerComboModel();
        am.SelectSlot(0);
        Check(!am.OnSpellCast("item_eul"), "auto-switch ignores item casts");
        Check(!am.OnSpellCast("invoker_tornado") && am.ActiveSlot == 0, "auto-switch ignores spell not in current combo");
        Check(am.OnSpellCast("invoker_sun_strike") && am.ActiveSlot == 2 && am.SelectedCombo == 0, "auto-switch skips Eul item: Sun Strike -> step 3");
        Check(am.OnSpellCast("invoker_chaos_meteor") && am.ActiveSlot == 3, "auto-switch -> step 4");
        Check(am.OnSpellCast("invoker_deafening_blast") && am.SelectedCombo == 1 && am.ActiveSlot == 0, "auto-switch after last step -> next combo slot 1");
        am.SelectCombo(4);
        Check(am.OnSpellCast("invoker_chaos_meteor") && am.ActiveSlot == 1, "combo #5: Meteor -> Deafening Blast");
        Check(am.OnSpellCast("invoker_deafening_blast") && am.ActiveSlot == 2, "combo #5: Deafening Blast -> Refresher step");
        Check(am.OnSpellCast("invoker_chaos_meteor") && am.ActiveSlot == 4, "combo #5: skips Refresher item, Meteor -> last Deafening Blast");
        Check(am.OnSpellCast("invoker_deafening_blast") && am.SelectedCombo == 5 && am.ActiveSlot == 0, "combo #5 finishes -> combo #6");
        am.AutoSwitcher = false;
        am.SelectCombo(0);
        am.SelectSlot(0);
        Check(!am.OnSpellCast("invoker_sun_strike") && am.ActiveSlot == 0, "auto-switch disabled: no progress");

        // Событие SpellCast трекера GSI: пустой слот после каста и прямой КД (без дублей)
        InvokerSkillTracker trEv = new InvokerSkillTracker();
        List<string> casts = new List<string>();
        trEv.SpellCast += delegate(string k) { casts.Add(k); };
        trEv.Observe(St("900", t0, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_cold_snap", 0, 0), Ab("ability5", "invoker_empty2", 0, 0)), t0);
        trEv.Observe(St("900", t0.AddSeconds(1), Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_empty1", 0, 0), Ab("ability5", "invoker_empty2", 0, 0)), t0.AddSeconds(1));
        Check(casts.Count == 1 && casts[0] == "invoker_cold_snap", "tracker SpellCast fires on emptied slot cast: " + string.Join(",", casts.ToArray()));
        InvokerSkillTracker trEv2 = new InvokerSkillTracker();
        List<string> casts2 = new List<string>();
        trEv2.SpellCast += delegate(string k) { casts2.Add(k); };
        trEv2.Observe(St("901", t0, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_tornado", 0, 0)), t0);
        trEv2.Observe(St("901", t0.AddSeconds(1), Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_tornado", 0, 30.0)), t0.AddSeconds(1));
        trEv2.Observe(St("901", t0.AddSeconds(2), Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_tornado", 0, 28.0)), t0.AddSeconds(2));
        Check(casts2.Count == 1 && casts2[0] == "invoker_tornado", "tracker SpellCast fires once for direct GSI cooldown cast: " + string.Join(",", casts2.ToArray()));

        // 12) Интеграция в MainForm: комбо-панель, GSI-касты, настройки, трей, клики
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            SetField(f, "_gsi", null);
            SetField(f, "_demoState", null);
            AppSettings s = GetField(f, "_settings") as AppSettings;
            s.InvokerCooldownPanelEnabled = true;
            s.InvokerPanelStyle = "combo"; // с v1.30.0 по умолчанию старая панель КД; этот блок проверяет комбо-режим
            s.EnemyCooldownPanelEnabled = true;
            s.EnemyCooldownScale = 100; s.EnemyCooldownOpacity = 86;
            s.InvokerComboScale = 100; s.InvokerComboOpacity = 86; s.InvokerComboPosition = "top-center";
            s.InvokerCooldownUseCustomPos = false; s.InvokerCooldownLeft = 0; s.InvokerCooldownTop = 0;
            s.InvokerComboData = ""; s.InvokerComboAutoSwitcher = true; s.InvokerComboSelected = 0;
            Rectangle scrBounds = Screen.PrimaryScreen.Bounds;

            // не Invoker -> панель скрыта
            GsiState jug = new GsiState();
            jug.Activity = "playing"; jug.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; jug.HeroId = 8; jug.ClockTime = 300; jug.MatchId = "555";
            jug.Abilities.Add(Ab("ability0", "juggernaut_blade_fury", 1, 5));
            Call(f, "UpdateInvokerCooldownPanel", jug);
            Application.DoEvents();
            InvokerComboForm invF = GetField(f, "_invokerForm") as InvokerComboForm;
            Check(invF == null || !invF.Visible, "invoker combo panel hidden for non-Invoker hero");

            // Invoker в матче -> панель видна
            GsiState invSt = St("777", DateTime.Now, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_cold_snap", 0, 0), Ab("ability5", "invoker_empty2", 0, 0));
            Call(f, "UpdateInvokerCooldownPanel", invSt);
            Application.DoEvents();
            invF = GetField(f, "_invokerForm") as InvokerComboForm;
            Check(invF != null && invF.Visible, "invoker combo panel visible for Invoker in match");
            if (invF != null)
            {
                Check(invF.Width == 420 && invF.Height == 224, "compact invoker combo panel logical size 420x224: " + invF.Width + "x" + invF.Height);
                Check(invF.Text.Contains("Invoker") && invF.Model != null && invF.Model.SelectedCombo == 0 && invF.Model.AutoSwitcher, "combo form bound to model defaults");
                Check(invF.Location.X == scrBounds.Left + (scrBounds.Width - invF.Width) / 2 && invF.Location.Y == scrBounds.Top + 18, "invoker combo panel default top-center position: " + invF.Location.X + "," + invF.Location.Y);

                // Каст Cold Snap в combo #3 (Cold Snap -> Alacrity -> Forge Spirit): авто-переключение по GSI
                invF.Model.SelectCombo(2);
                invF.Model.SelectSlot(0);
                invF.RefreshFromModel();
                GsiState invCast = St("777", DateTime.Now, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_empty1", 0, 0), Ab("ability5", "invoker_empty2", 0, 0));
                Call(f, "UpdateInvokerCooldownPanel", invCast);
                Application.DoEvents();
                Check(invF.Model.ActiveSlot == 1 && invF.Model.SelectedCombo == 2, "GSI cast Cold Snap advances combo #3 to Alacrity step: slot=" + invF.Model.ActiveSlot);
                GsiState invPrep = St("777", DateTime.Now, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_alacrity", 0, 0), Ab("ability5", "invoker_forge_spirit", 0, 0));
                Call(f, "UpdateInvokerCooldownPanel", invPrep);
                Application.DoEvents();
                GsiState invCast2 = St("777", DateTime.Now, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_empty1", 0, 0), Ab("ability5", "invoker_forge_spirit", 0, 0));
                Call(f, "UpdateInvokerCooldownPanel", invCast2);
                Application.DoEvents();
                Check(invF.Model.ActiveSlot == 2 && invF.Model.SelectedCombo == 2, "GSI cast Alacrity advances combo #3 to Forge Spirit step: slot=" + invF.Model.ActiveSlot);
                GsiState invCast3 = St("777", DateTime.Now, Ab("ability3", "invoker_invoke", 1, 0), Ab("ability4", "invoker_empty1", 0, 0), Ab("ability5", "invoker_empty2", 0, 0));
                Call(f, "UpdateInvokerCooldownPanel", invCast3);
                Application.DoEvents();
                Check(invF.Model.SelectedCombo == 3 && invF.Model.ActiveSlot == 0, "GSI cast Forge Spirit finishes combo #3 -> combo #4 slot 1: combo=" + invF.Model.SelectedCombo + " slot=" + invF.Model.ActiveSlot);
                Check(s.InvokerComboData != null && s.InvokerComboData.Length > 0 && s.InvokerComboSelected == 3, "combo progress/selection saved to settings");

                // Клики мышью по форме (логические координаты, масштаб 100%)
                MethodInfo md = typeof(InvokerComboForm).GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance);
                Check(md != null, "InvokerComboForm.OnMouseDown available for click tests");
                if (md != null)
                {
                    Action<int, int, MouseButtons> clickAt = delegate(int x, int y, MouseButtons btn)
                    {
                        md.Invoke(invF, new object[] { new MouseEventArgs(btn, 1, x, y, 0) });
                        Application.DoEvents();
                    };
                    clickAt(355, 42, MouseButtons.Left);
                    Check(invF.Model.SelectedCombo == 4 && s.InvokerComboSelected == 4, "click tab #5 selects combo 5 and saves: " + invF.Model.SelectedCombo);
                    clickAt(88, 76, MouseButtons.Left);
                    Check(invF.Model.GetStep(4, 0) == "invoker_tornado" && invF.Model.ActiveSlot == 1, "click ability adds step to active slot and advances: step0=" + invF.Model.GetStep(4, 0) + " active=" + invF.Model.ActiveSlot);
                    clickAt(217, 125, MouseButtons.Left);
                    Check(invF.Model.GetStep(4, 1) == "item_eul" && invF.Model.ActiveSlot == 2, "click Eul button adds item_eul step: step1=" + invF.Model.GetStep(4, 1) + " active=" + invF.Model.ActiveSlot);
                    Check(s.InvokerComboData != null && s.InvokerComboData.Contains("invoker_tornado") && s.InvokerComboData.Contains("item_eul"), "combo edits persisted to settings");
                    clickAt(205, 91, MouseButtons.Right);
                    Check(invF.Model.GetStep(4, 0) == "" && invF.Model.GetStep(4, 1) == "item_eul", "right click slot clears it");
                    clickAt(406, 10, MouseButtons.Left);
                    Check(!invF.Model.AutoSwitcher && !s.InvokerComboAutoSwitcher, "click AUTO disables auto-switcher and saves");
                    clickAt(406, 10, MouseButtons.Left);
                    Check(invF.Model.AutoSwitcher && s.InvokerComboAutoSwitcher, "click AUTO enables auto-switcher and saves");
                }
                string diskJson = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : "";
                Check(diskJson.Contains("InvokerComboData") && diskJson.Contains("InvokerComboAutoSwitcher") && diskJson.Contains("InvokerComboSelected"), "combo settings persisted to settings.json");

                // Размер/прозрачность панели Invoker — собственные настройки (не зависят от окна «КД врагов»)
                s.EnemyCooldownScale = 120; s.EnemyCooldownOpacity = 55;
                s.InvokerComboScale = 80; s.InvokerComboOpacity = 70;
                Call(f, "ApplyCooldownPanelLookAndPosition");
                Application.DoEvents();
                Check(invF.Width == 336 && invF.Height == 179 && Math.Abs(invF.Opacity - 0.70) < 0.02, "invoker panel scale/opacity use own settings (80% -> 336x179, 70%): " + invF.Width + "x" + invF.Height + " op=" + invF.Opacity.ToString("0.00"));
                s.InvokerComboScale = 100; s.InvokerComboOpacity = 86;
                Call(f, "ApplyCooldownPanelLookAndPosition");
                Application.DoEvents();
                Check(invF.Width == 420 && invF.Height == 224 && Math.Abs(invF.Opacity - 0.86) < 0.02, "invoker panel scale/opacity reset to 420x224 / 86%: " + invF.Width + "x" + invF.Height + " op=" + invF.Opacity.ToString("0.00"));

                // Положение: пресеты (сверху слева/справа/снизу по центру/сверху по центру) и своё перетаскиванием
                s.InvokerCooldownUseCustomPos = false; s.InvokerComboPosition = "top-left";
                Call(f, "ApplyInvokerCooldownPanelPosition");
                Application.DoEvents();
                Check(invF.Location.X == scrBounds.Left + 18 && invF.Location.Y == scrBounds.Top + 18, "invoker panel preset top-left: " + invF.Location.X + "," + invF.Location.Y);
                s.InvokerComboPosition = "top-right";
                Call(f, "ApplyInvokerCooldownPanelPosition");
                Application.DoEvents();
                Check(invF.Location.X == scrBounds.Right - invF.Width - 18 && invF.Location.Y == scrBounds.Top + 18, "invoker panel preset top-right: " + invF.Location.X + "," + invF.Location.Y);
                s.InvokerComboPosition = "bottom-center";
                Call(f, "ApplyInvokerCooldownPanelPosition");
                Application.DoEvents();
                Check(invF.Location.X == scrBounds.Left + (scrBounds.Width - invF.Width) / 2 && invF.Location.Y == scrBounds.Bottom - invF.Height - 70, "invoker panel preset bottom-center: " + invF.Location.X + "," + invF.Location.Y);
                s.InvokerComboPosition = "top-center";
                Call(f, "ApplyInvokerCooldownPanelPosition");
                Application.DoEvents();
                Check(invF.Location.X == scrBounds.Left + (scrBounds.Width - invF.Width) / 2 && invF.Location.Y == scrBounds.Top + 18, "invoker panel preset top-center: " + invF.Location.X + "," + invF.Location.Y);

                invF.Location = new Point(120, 140);
                Call(f, "SaveInvokerCooldownPanelCustomPosition");
                Check(s.InvokerCooldownUseCustomPos && s.InvokerComboPosition == "custom" && s.InvokerCooldownLeft == 120 && s.InvokerCooldownTop == 140, "invoker panel drag saves custom position: " + s.InvokerCooldownLeft + "," + s.InvokerCooldownTop);
                invF.Location = new Point(0, 0);
                Call(f, "ApplyInvokerCooldownPanelPosition");
                Application.DoEvents();
                Check(invF.Location.X == 120 && invF.Location.Y == 140, "invoker panel custom position restored: " + invF.Location.X + "," + invF.Location.Y);

                // Окно настроек панели Invoker
                AppSettings ts = new AppSettings();
                ts.InvokerCooldownPanelEnabled = true; ts.InvokerComboAutoSwitcher = true;
                ts.InvokerComboScale = 100; ts.InvokerComboOpacity = 90; ts.InvokerComboPosition = "top-center";
                ts.InvokerComboData = "keep"; ts.InvokerComboSelected = 2;
                using (InvokerComboSettingsForm dlg = new InvokerComboSettingsForm(ts))
                {
                    NumericUpDown nScale = GetField(dlg, "nudScale") as NumericUpDown;
                    NumericUpDown nOp = GetField(dlg, "nudOpacity") as NumericUpDown;
                    ComboBox cPos = GetField(dlg, "cboPos") as ComboBox;
                    CheckBox cAuto = GetField(dlg, "chkAuto") as CheckBox;
                    CheckBox cReset = GetField(dlg, "chkReset") as CheckBox;
                    CheckBox cShow = GetField(dlg, "chkShow") as CheckBox;
                    ComboBox cStyle = GetField(dlg, "cboStyle") as ComboBox;
                    Check(nScale != null && nOp != null && cPos != null && cAuto != null && cReset != null && cShow != null && cStyle != null, "Invoker settings dialog has all controls");
                    if (nScale != null && nOp != null && cPos != null && cAuto != null && cReset != null && cShow != null && cStyle != null)
                    {
                        Check(nScale.Minimum == 60 && nScale.Maximum == 160 && nOp.Minimum == 30 && nOp.Maximum == 100, "Invoker settings dialog scale 60-160 / opacity 30-100 ranges");
                        Check(cPos.Items.Count == 5 && cPos.SelectedIndex == 0 && cShow.Checked && cAuto.Checked && cStyle.Items.Count == 2 && cStyle.SelectedIndex == 0, "Invoker settings dialog loads current values (classic style by default)");
                        nScale.Value = 75; nOp.Value = 60; cPos.SelectedIndex = 2; cAuto.Checked = false; cShow.Checked = false; cReset.Checked = true; cStyle.SelectedIndex = 1;
                        MethodInfo ap = typeof(InvokerComboSettingsForm).GetMethod("ApplyTo", BindingFlags.NonPublic | BindingFlags.Instance);
                        ap.Invoke(dlg, new object[] { ts });
                        Check(!ts.InvokerCooldownPanelEnabled && !ts.InvokerComboAutoSwitcher && ts.InvokerComboScale == 75 && ts.InvokerComboOpacity == 60 && ts.InvokerComboPosition == "top-right" && !ts.InvokerCooldownUseCustomPos && ts.InvokerPanelStyle == "combo", "Invoker settings ApplyTo stores show/auto/scale/opacity/style/preset position");
                        Check(dlg.ResetCombosRequested && ts.InvokerComboData == "" && ts.InvokerComboSelected == 0, "Invoker settings reset combos option clears combo data");
                    }
                }
                // Применение настроек из окна к панели: сброс комбо и синхронизация модели
                s.InvokerComboScale = 75; s.InvokerComboOpacity = 60; s.InvokerComboPosition = "top-left"; s.InvokerCooldownUseCustomPos = false;
                s.InvokerComboData = ""; s.InvokerComboSelected = 2; s.InvokerComboAutoSwitcher = false;
                Call(f, "ReloadInvokerComboModel");
                Call(f, "ApplyCooldownPanelLookAndPosition");
                Call(f, "UpdateInvokerCooldownPanel", invCast3);
                Application.DoEvents();
                Check(invF.Width == 315 && invF.Height == 168 && Math.Abs(invF.Opacity - 0.60) < 0.02, "invoker panel applies 75% scale and 60% opacity: " + invF.Width + "x" + invF.Height + " op=" + invF.Opacity.ToString("0.00"));
                Check(invF.Location.X == scrBounds.Left + 18 && invF.Location.Y == scrBounds.Top + 18, "invoker panel applies top-left preset: " + invF.Location.X + "," + invF.Location.Y);
                Check(invF.Model.SelectedCombo == 2 && invF.Model.ComboLength(0) == 4 && !invF.Model.AutoSwitcher, "invoker settings reset/sync model: combo=" + invF.Model.SelectedCombo + " auto=" + invF.Model.AutoSwitcher);
                s.InvokerComboScale = 100; s.InvokerComboOpacity = 86; s.InvokerComboPosition = "top-center"; s.InvokerComboAutoSwitcher = true;

                // Трей: переключатель и настройки
                ToolStripMenuItem tray = GetField(f, "_trayInvokerCooldownItem") as ToolStripMenuItem;
                Check(tray != null && tray.Text.Contains("вкл"), "tray item for Invoker panel exists: " + (tray != null ? tray.Text : "null"));
                ToolStripMenuItem traySet = GetField(f, "_trayInvokerSettingsItem") as ToolStripMenuItem;
                Check(traySet != null && traySet.Text.Contains("Настройки панели Invoker"), "tray item for Invoker settings exists: " + (traySet != null ? traySet.Text : "null"));
                Call(f, "ToggleInvokerCooldownPanel");
                Application.DoEvents();
                Check(!s.InvokerCooldownPanelEnabled && tray.Text.Contains("выкл") && !invF.Visible, "tray toggle disables Invoker panel: " + tray.Text);
                SetField(f, "_demoState", invCast3);
                Call(f, "ToggleInvokerCooldownPanel");
                Application.DoEvents();
                Check(s.InvokerCooldownPanelEnabled && tray.Text.Contains("вкл") && invF.Visible, "tray toggle enables Invoker panel again: " + tray.Text);
            }
            // Возврат к не-Invoker скрывает панель
            Call(f, "UpdateInvokerCooldownPanel", jug);
            Application.DoEvents();
            invF = GetField(f, "_invokerForm") as InvokerComboForm;
            Check(invF != null && !invF.Visible, "invoker combo panel hides when hero changes away from Invoker");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL INVOKER PANEL TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
