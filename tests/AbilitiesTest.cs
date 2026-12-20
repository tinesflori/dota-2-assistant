using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class AbilitiesTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }
    static void ClearEvent(MainForm f) { SetField(f, "_lastEventText", ""); SetField(f, "_lastEventAt", DateTime.MinValue); }

    static GsiAbility Ab(string slot, string name, int level, double cd, int charges, int maxCharges, bool passive, bool active)
    {
        GsiAbility a = new GsiAbility();
        a.Slot = slot; a.Name = name; a.Level = level; a.Cooldown = cd; a.Charges = charges; a.MaxCharges = maxCharges; a.Passive = passive; a.AbilityActive = active;
        return a;
    }
    static GsiAbility Ab(string slot, string name, int level, double cd)
    {
        return Ab(slot, name, level, cd, 0, 0, false, false);
    }
    static GsiState St(int heroId, params GsiAbility[] abs)
    {
        GsiState st = new GsiState();
        st.Activity = "playing"; st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS";
        st.HeroId = heroId; st.HeroAlive = true; st.HeroHealth = 1000; st.HeroMaxHealth = 1000;
        st.ClockTime = 300; st.Gold = 100; st.TeamName = "radiant";
        foreach (GsiAbility a in abs) st.Abilities.Add(a);
        return st;
    }
    static string Eval(MainForm f, GsiState st)
    {
        ClearEvent(f);
        Call(f, "EvaluateVisionAbilities", st);
        return (string)GetField(f, "_lastEventText");
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        // 1) config and JSON parsing
        string cfg = GsiServer.BuildConfig(59231);
        Check(cfg.Contains("\"abilities\"     \"1\""), "GSI config enables abilities block");
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":420,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"},\"player\":{\"accountid\":\"1\",\"activity\":\"playing\",\"gold\":100,\"team_name\":\"radiant\"},\"hero\":{\"id\":73,\"name\":\"npc_dota_hero_bounty_hunter\",\"level\":6,\"alive\":true,\"health\":900,\"max_health\":1000},\"items\":{},\"abilities\":{" +
            "\"ability2\":{\"name\":\"bounty_hunter_jinada\",\"level\":4,\"can_cast\":false,\"passive\":true,\"ability_active\":false,\"cooldown\":0,\"charges\":0,\"max_charges\":0,\"ultimate\":false}," +
            "\"ability0\":{\"name\":\"bounty_hunter_track\",\"level\":1,\"can_cast\":true,\"passive\":false,\"ability_active\":false,\"cooldown\":2.5,\"charges\":0,\"max_charges\":0,\"ultimate\":true}," +
            "\"ability1\":{\"name\":\"bounty_hunter_shuriken_toss\",\"level\":4,\"can_cast\":true,\"passive\":false,\"ability_active\":false,\"cooldown\":0,\"charges\":0,\"max_charges\":0,\"ultimate\":false}," +
            "\"ability3\":{\"name\":\"bounty_hunter_wind_walk\",\"level\":2,\"can_cast\":true,\"passive\":false,\"ability_active\":true,\"cooldown\":0,\"charges\":2,\"max_charges\":3,\"ultimate\":false}}}";
        GsiState parsed = GsiServer.Parse(json);
        Check(parsed != null && parsed.Abilities.Count == 4, "Parse abilities count: " + (parsed != null ? parsed.Abilities.Count : -1));
        if (parsed != null && parsed.Abilities.Count == 4)
        {
            // sorted by slot order ability0,1,2,3
            Check(parsed.Abilities[0].Slot == "ability0" && parsed.Abilities[0].Name == "bounty_hunter_track" && parsed.Abilities[0].Level == 1 && Math.Abs(parsed.Abilities[0].Cooldown - 2.5) < 0.001 && parsed.Abilities[0].Ultimate && !parsed.Abilities[0].Passive && parsed.Abilities[0].CanCast, "Parse ability0 Track fields");
            Check(parsed.Abilities[1].Name == "bounty_hunter_shuriken_toss" && Math.Abs(parsed.Abilities[1].Cooldown) < 0.001 && !parsed.Abilities[1].Ultimate, "Parse ability1 Shuriken fields");
            Check(parsed.Abilities[2].Name == "bounty_hunter_jinada" && parsed.Abilities[2].Passive && !parsed.Abilities[2].CanCast, "Parse ability2 passive flag");
            Check(parsed.Abilities[3].Name == "bounty_hunter_wind_walk" && parsed.Abilities[3].Charges == 2 && parsed.Abilities[3].MaxCharges == 3 && parsed.Abilities[3].AbilityActive, "Parse ability3 charges/active");
        }

        // 2) catalog
        string disp;
        Check(VisionAbilityCatalog.IsVisionAbility("bounty_hunter_track", out disp) && disp == "Track", "catalog Track");
        Check(VisionAbilityCatalog.IsVisionAbility("slardar_amplify_damage", out disp) && disp == "Amplify Damage", "catalog Amplify Damage");
        Check(VisionAbilityCatalog.IsVisionAbility("slardar_corrosive_haze", out disp) && disp == "Corrosive Haze", "catalog Corrosive Haze");
        Check(VisionAbilityCatalog.IsVisionAbility("zuus_thundergods_wrath", out disp) && disp == "Thundergod's Wrath", "catalog Thundergod's Wrath");
        Check(VisionAbilityCatalog.IsVisionAbility("spectre_haunt", out disp) && disp == "Haunt", "catalog Haunt");
        Check(VisionAbilityCatalog.IsVisionAbility("templar_assassin_psionic_trap", out disp) && disp == "Psionic Trap", "catalog Psionic Trap");
        Check(VisionAbilityCatalog.IsVisionAbility("puck_illusory_orb", out disp) && disp == "Illusory Orb", "catalog Illusory Orb");
        Check(VisionAbilityCatalog.IsVisionAbility("rattletrap_rocket_flare", out disp) && disp == "Rocket Flare", "catalog Rocket Flare");
        Check(VisionAbilityCatalog.IsVisionAbility("batrider_firefly", out disp) && disp == "Firefly", "catalog Firefly");
        Check(VisionAbilityCatalog.IsVisionAbility("winter_wyvern_arctic_burn", out disp) && disp == "Arctic Burn", "catalog Arctic Burn");
        Check(VisionAbilityCatalog.IsVisionAbility("vengefulspirit_wave_of_terror", out disp) && disp == "Wave of Terror", "catalog Wave of Terror");
        Check(VisionAbilityCatalog.IsVisionAbility("some_new_hero_vision_spell", out disp) && disp.Length > 0, "catalog keyword fallback vision: " + disp);
        Check(!VisionAbilityCatalog.IsVisionAbility("juggernaut_blade_fury", out disp), "catalog rejects Blade Fury");
        Check(!VisionAbilityCatalog.IsVisionAbility("item_ward_observer", out disp), "catalog rejects item_ward_observer");

        // 3) cast / cooldown / ready detection
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            Call(f, "ResetVisionAbilityTracking");
            string ev = Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 0)));
            Check(ev == "", "first tick initializes without event: '" + ev + "'");
            ev = Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 5.0)));
            Check(ev.Contains("Track") && ev.Contains("использован") && ev.Contains("КД 5 сек"), "Track cast announces cooldown: " + ev);
            ev = Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 4.08)));
            Check(ev == "", "no duplicate announce while cooldown ticks: '" + ev + "'");
            ev = Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 0)));
            Check(ev.Contains("Track") && ev.Contains("снова доступна"), "Track ready announced: " + ev);

            // non-vision ability ignored
            Call(f, "ResetVisionAbilityTracking");
            Eval(f, St(73, Ab("ability0", "juggernaut_blade_fury", 1, 0)));
            ev = Eval(f, St(73, Ab("ability0", "juggernaut_blade_fury", 1, 8)));
            Check(ev == "", "non-vision ability ignored: '" + ev + "'");

            // passive vision-named ignored
            Call(f, "ResetVisionAbilityTracking");
            Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 0, 0, 0, true, false)));
            ev = Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 5, 0, 0, true, false)));
            Check(ev == "", "passive ability ignored: '" + ev + "'");

            // unlearned ability ignored
            Call(f, "ResetVisionAbilityTracking");
            Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 0, 0)));
            ev = Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 0, 5)));
            Check(ev == "", "level 0 ability ignored: '" + ev + "'");

            // charge ability
            Call(f, "ResetVisionAbilityTracking");
            Eval(f, St(73, Ab("ability3", "rattletrap_rocket_flare", 4, 0, 2, 2, false, false)));
            ev = Eval(f, St(73, Ab("ability3", "rattletrap_rocket_flare", 4, 12, 1, 2, false, false)));
            Check(ev.Contains("Rocket Flare") && ev.Contains("КД 12 сек") && ev.Contains("осталось зарядов: 1"), "charge ability cast announces cd+charges: " + ev);
            ev = Eval(f, St(73, Ab("ability3", "rattletrap_rocket_flare", 4, 11.2, 1, 2, false, false)));
            Check(ev == "", "no duplicate while charge ability cd ticks: '" + ev + "'");
            ev = Eval(f, St(73, Ab("ability3", "rattletrap_rocket_flare", 4, 0, 2, 2, false, false)));
            Check(ev.Contains("Rocket Flare") && ev.Contains("заряд восстановлен") && ev.Contains("2 из 2"), "charge restored announced: " + ev);

            // slot name change resets tracking (no cast event)
            Call(f, "ResetVisionAbilityTracking");
            Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 0)));
            ev = Eval(f, St(73, Ab("ability0", "zuus_thundergods_wrath", 1, 5)));
            Check(ev == "", "ability name change in slot treated as new (no event): '" + ev + "'");
            ev = Eval(f, St(73, Ab("ability0", "zuus_thundergods_wrath", 1, 80)));
            Check(ev.Contains("Thundergod's Wrath") && ev.Contains("КД 80 сек"), "second cast after rename announced: " + ev);

            // hero change resets tracking
            Call(f, "ResetVisionAbilityTracking");
            Eval(f, St(73, Ab("ability0", "bounty_hunter_track", 1, 0)));
            ev = Eval(f, St(8, Ab("ability0", "bounty_hunter_track", 1, 5)));
            Check(ev == "", "hero change resets ability tracking: '" + ev + "'");
            ev = Eval(f, St(8, Ab("ability0", "bounty_hunter_track", 1, 0)));
            Check(ev.Contains("Track") && ev.Contains("снова доступна"), "ready after hero change when cd ends: " + ev);

            // 4) overlay cooldown tip
            string tip = (string)Call(f, "GetVisionCooldownTip", St(73, Ab("ability0", "bounty_hunter_track", 1, 3.2), Ab("ability3", "rattletrap_rocket_flare", 4, 0, 1, 2, false, false), Ab("ability1", "juggernaut_blade_fury", 1, 4)));
            Check(tip == "КД способности: Track — КД 4 сек; Rocket Flare — заряды 1/2.", "overlay tip cooldown+charges: " + tip);
            Check((string)Call(f, "GetVisionCooldownTip", St(73, Ab("ability0", "bounty_hunter_track", 1, 0))) == "", "overlay tip empty when ready");
            Check((string)Call(f, "GetVisionCooldownTip", St(73, Ab("ability0", "bounty_hunter_track", 0, 5))) == "", "overlay tip ignores unlearned");
            Check((string)Call(f, "GetVisionCooldownTip", St(73, Ab("ability0", "bounty_hunter_track", 1, 5, 0, 0, true, false))) == "", "overlay tip ignores passive");

            // 5) integration through EvaluateCoachEvents (cast event survives as last event)
            Call(f, "ResetCoachForNewMatch");
            SetField(f, "_wasAlive", true);
            SetField(f, "_nextFarmAdviceAt", 99999);
            SetField(f, "_nextSoloAdviceAt", 99999);
            SetField(f, "_lastTpRemindAt", 300);
            ClearEvent(f);
            GsiState s1 = St(73, Ab("ability0", "bounty_hunter_track", 1, 0));
            s1.ClockTime = 300; s1.Items.Add(new GsiItem { Id = 46, Key = "tpscroll" });
            Call(f, "EvaluateCoachEvents", s1);
            ClearEvent(f);
            GsiState s2 = St(73, Ab("ability0", "bounty_hunter_track", 1, 5));
            s2.ClockTime = 301; s2.Items.Add(new GsiItem { Id = 46, Key = "tpscroll" });
            Call(f, "EvaluateCoachEvents", s2);
            string iev = (string)GetField(f, "_lastEventText");
            Check(!iev.Contains("Track использован"), "EvaluateCoachEvents does not announce OWN abilities anymore: '" + iev + "'");
            Call(f, "ResetCoachForNewMatch");
            Check(((Dictionary<string, object>)null) == null, "sanity");
            System.Collections.ICollection states = GetField(f, "_abilityStates") as System.Collections.ICollection;
            Check(states != null && states.Count == 0, "ResetCoachForNewMatch clears ability states");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL ABILITIES TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
