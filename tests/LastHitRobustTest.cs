using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class LastHitRobustTest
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
    static bool TrackBool(object t, string n) { return (bool)t.GetType().GetField(n, BindingFlags.Public | BindingFlags.Instance).GetValue(t); }
    static int TrackInt(object t, string n) { return (int)t.GetType().GetField(n, BindingFlags.Public | BindingFlags.Instance).GetValue(t); }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        // ---------- 1) OCR урона: якорь позиции и чтение на разных раскладках ----------
        string shotNew = @"C:\Temp\opencode\live_now_1221.png";
        string shotOld = @"C:\Temp\opencode\user_creep_shots\7A630224-C7E3-4570-BFEF-CFE351B4AC83.png.jpg";
        string shotRiki = @"C:\Temp\opencode\user_creep_shots2\30E706D8-F598-40D7-80E4-3D9C6E108068.png.jpg";
        HeroDamageReader.ResetLayoutAnchor();
        if (File.Exists(shotNew))
        {
            using (Bitmap b = new Bitmap(shotNew)) Check(HeroDamageReader.ReadFromScreenshot(b) == 240, "anchor: new layout reads 240 (208+32)");
            if (File.Exists(shotOld))
                using (Bitmap b = new Bitmap(shotOld)) Check(HeroDamageReader.ReadFromScreenshot(b) == 54, "anchor: layout switch falls back to full band and reads 54");
            using (Bitmap b = new Bitmap(shotNew)) Check(HeroDamageReader.ReadFromScreenshot(b) == 240, "anchor: back to new layout reads 240");
        }
        if (File.Exists(shotRiki))
        {
            using (Bitmap b = new Bitmap(shotRiki)) Check(HeroDamageReader.ReadFromScreenshot(b) == 962, "anchor: 3-digit + big bonus (62+900) reads 962");
            // повторное чтение того же кадра (якорь уже стоит) — стабильно 962
            using (Bitmap b = new Bitmap(shotRiki)) Check(HeroDamageReader.ReadFromScreenshot(b) == 962, "anchor: repeated read with anchor still 962");
        }
        HeroDamageReader.ResetLayoutAnchor();

        // ---------- 2) OCR урона: защита от мусорных скачков и устаревших чтений ----------
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
            try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
            AppSettings fs = GetField(f, "_settings") as AppSettings;
            fs.OverlayEnabled = false;
            MethodInfo ocr = typeof(MainForm).GetMethod("HandleLastHitOcrResult", BindingFlags.NonPublic | BindingFlags.Instance);
            SetField(f, "_lastHitActive", true);
            SetField(f, "_lastHitEpoch", 0);
            SetField(f, "_lastHitCurrentSig", "SIG-A");
            SetField(f, "_lastHitDamage", 100);
            SetField(f, "_lastHitDamageSig", "SIG-A");
            SetField(f, "_lastHitDamageAt", DateTime.Now.AddSeconds(-5));

            // плановое чтение без смены сигнатуры: подозрительный скачок 100 -> 250 не применяется сразу
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            Check((int)GetField(f, "_lastHitDamage") == 100 && (int)GetField(f, "_lastHitPendingDamage") == 250 && (int)GetField(f, "_lastHitPendingDamageCount") == 1, "suspicious jump 100->250 is held for confirmation (damage stays 100)");
            // другое значение — кандидат сбрасывается
            ocr.Invoke(f, new object[] { 0, "SIG-A", 260 });
            Check((int)GetField(f, "_lastHitDamage") == 100 && (int)GetField(f, "_lastHitPendingDamage") == 260 && (int)GetField(f, "_lastHitPendingDamageCount") == 1, "different suspicious value restarts confirmation (damage stays 100)");
            // 250 снова: это новая серия из 1 чтения, 2 чтения ещё не подтверждают
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            Check((int)GetField(f, "_lastHitDamage") == 100 && (int)GetField(f, "_lastHitPendingDamageCount") == 1, "pending reset by other value: 250 starts a new series");
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            Check((int)GetField(f, "_lastHitDamage") == 100 && (int)GetField(f, "_lastHitPendingDamageCount") == 2, "two identical readings are not enough for a suspicious jump (damage stays 100)");
            // OCR-пропуск сбрасывает серию подтверждения (нельзя «подтвердить» скачок через паузу)
            ocr.Invoke(f, new object[] { 0, "SIG-A", 0 });
            Check((int)GetField(f, "_lastHitPendingDamageCount") == 0 && (int)GetField(f, "_lastHitPendingDamage") == 0, "OCR miss resets suspicious confirmation");
            // серия из 4 чтений за >= 1 с подтверждает новый урон
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            SetField(f, "_lastHitPendingDamageFirstAt", DateTime.Now.AddSeconds(-1.1));
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            ocr.Invoke(f, new object[] { 0, "SIG-A", 250 });
            Check((int)GetField(f, "_lastHitDamage") == 250 && (int)GetField(f, "_lastHitPendingDamage") == 0 && (int)GetField(f, "_lastHitPendingDamageCount") == 0, "four consecutive readings over >=1s confirm the new damage 250");
            // небольшое изменение без смены сигнатуры принимается сразу (переключение Treads и т.п.)
            ocr.Invoke(f, new object[] { 0, "SIG-A", 270 });
            Check((int)GetField(f, "_lastHitDamage") == 270, "small change 250->270 accepted immediately");
            // устаревшее чтение со старой сигнатурой игнорируется
            ocr.Invoke(f, new object[] { 0, "SIG-OLD", 60 });
            Check((int)GetField(f, "_lastHitDamage") == 270, "stale OCR result with old signature ignored");
            // смена сигнатуры (купил предмет/уровень) — новый урон принимается сразу, даже большой
            SetField(f, "_lastHitCurrentSig", "SIG-B");
            ocr.Invoke(f, new object[] { 0, "SIG-B", 420 });
            Check((int)GetField(f, "_lastHitDamage") == 420 && (string)GetField(f, "_lastHitDamageSig") == "SIG-B", "signature change accepts new damage 420 immediately");
            // нулевое чтение не портит урон
            ocr.Invoke(f, new object[] { 0, "SIG-B", 0 });
            Check((int)GetField(f, "_lastHitDamage") == 420, "zero OCR reading keeps previous damage");
            // сомнительный скачок вниз (420 -> 42) тоже ждёт подтверждения
            ocr.Invoke(f, new object[] { 0, "SIG-B", 42 });
            Check((int)GetField(f, "_lastHitDamage") == 420 && (int)GetField(f, "_lastHitPendingDamage") == 42, "suspicious drop 420->42 held for confirmation");

            // ---------- 3) Тип крипа: смена только после серии одинаковых кадров, цвет не дёргается ----------
            SetField(f, "_lastHitDamage", 100);
            SetField(f, "_lastHitBonusHp", 0.0);
            SetField(f, "_lastHitPendingDamage", 0);
            SetField(f, "_lastHitPendingDamageCount", 0);
            MethodInfo upd = typeof(MainForm).GetMethod("UpdateLastHitTracks", BindingFlags.NonPublic | BindingFlags.Instance);
            DateTime now = DateTime.Now;
            Call(f, "ClearLastHitTracks");
            List<LastHitStarInfo> raw = new List<LastHitStarInfo>();
            // новый трек с кадром «ranged GREEN» стартует как melee (550 HP) и красный — без ложной ранней звезды
            raw.Add(new LastHitStarInfo { X = 700, Y = 350, Green = true, IsAlly = false, EstimatedHp = 50, Fill = 0.17, CreepType = LastHitVision.CreepRanged });
            upd.Invoke(f, new object[] { raw, now });
            System.Collections.IList tr = GetField(f, "_lastHitTracks") as System.Collections.IList;
            Check(tr.Count == 1 && !TrackBool(tr[0], "Green") && TrackInt(tr[0], "CreepType") == LastHitVision.CreepMelee, "new track starts as safe melee/red even if first frame misread as ranged");
            Call(f, "ClearLastHitTracks");

            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 500, Y = 300, Green = true, IsAlly = false, EstimatedHp = 40, Fill = 0.1, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(f, new object[] { raw, now });
            tr = GetField(f, "_lastHitTracks") as System.Collections.IList;
            Check(tr.Count == 1 && TrackBool(tr[0], "Green") && TrackInt(tr[0], "CreepType") == LastHitVision.CreepMelee, "tracker creates green melee track (type stored)");

            // ложная классификация: кадры «ranged» не меняют устойчивый тип melee; цвет считается
            // по устойчивому melee-HP (0.45×550=247 > 100) и остаётся стабильно красным, без заморозки
            for (int fi = 1; fi <= 4; fi++)
            {
                raw.Clear();
                raw.Add(new LastHitStarInfo { X = 502, Y = 300, Green = false, IsAlly = false, EstimatedHp = 150, Fill = 0.45, CreepType = LastHitVision.CreepRanged });
                upd.Invoke(f, new object[] { raw, now.AddMilliseconds(100 * fi) });
                Check(tr.Count == 1 && TrackInt(tr[0], "CreepType") == LastHitVision.CreepMelee && !TrackBool(tr[0], "Green") && TrackInt(tr[0], "TypeCandidateCount") == fi, "ranged frame " + fi + "/5: type stays melee, color from stable melee HP stays RED");
            }
            // пятый кадр подряд «ranged» — тип подтверждается, цвет пересчитывается (150 HP > 120 гистерезис)
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 502, Y = 300, Green = false, IsAlly = false, EstimatedHp = 150, Fill = 0.45, CreepType = LastHitVision.CreepRanged });
            upd.Invoke(f, new object[] { raw, now.AddMilliseconds(600) });
            Check(tr.Count == 1 && TrackInt(tr[0], "CreepType") == LastHitVision.CreepRanged && !TrackBool(tr[0], "Green"), "fifth consecutive ranged frame confirms type and drops green (150 HP > 100+bonus)");

            // ---------- 4) Гистерезис учитывает бонус HP обучения ----------
            SetField(f, "_lastHitDamage", 100);
            SetField(f, "_lastHitBonusHp", 20.0);
            Call(f, "ClearLastHitTracks");
            tr = GetField(f, "_lastHitTracks") as System.Collections.IList;
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 600, Y = 400, Green = true, IsAlly = false, EstimatedHp = 99, Fill = 99.0 / 550.0, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(f, new object[] { raw, now.AddMilliseconds(300) });
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 600, Y = 400, Green = false, IsAlly = false, EstimatedHp = 120, Fill = 120.0 / 550.0, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(f, new object[] { raw, now.AddMilliseconds(400) });
            Check(tr.Count == 1 && TrackBool(tr[0], "Green"), "hysteresis includes learned bonus + armor 2: 120 HP kept green at 100 raw dmg + 20 bonus (limit ~125.9)");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 600, Y = 400, Green = false, IsAlly = false, EstimatedHp = 135, Fill = 135.0 / 550.0, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(f, new object[] { raw, now.AddMilliseconds(500) });
            Check(tr.Count == 1 && !TrackBool(tr[0], "Green"), "135 HP drops green after armor 2 (above 100 raw*0.893*1.12+8+bonus20 ~125.9)");

            // ---------- 5) Диагностика ластхита: отчёт сохраняется и содержит данные ----------
            SetField(f, "_lastHitActive", false);
            // зовём сохранение отчёта напрямую (в демо-режиме авто-детект отключён)
            Call(f, "LhDiagOcr", "тестовая строка OCR");
            string rep = (string)Call(f, "SaveLastHitDiagFile", "unit", "юнит-тест", false);
            Check(rep.Length > 0 && File.Exists(rep) && rep.Contains("last_hit_unit_"), "diagnostic report file saved: " + rep);
            if (File.Exists(rep))
            {
                string txt = File.ReadAllText(rep, Encoding.UTF8);
                Check(txt.Contains("диагностика ластхита") && txt.Contains("Урон (текущий): 100") && txt.Contains("Причина: юнит-тест"), "report contains header, current damage and reason");
                Check(txt.Contains("Последние чтения урона") && txt.Contains("Последние события трекера") && txt.Contains("Текущие треки звёзд"), "report contains OCR/events/tracks sections");
                try { File.Delete(rep); } catch { }
            }
            Check(GetField(f, "_trayLastHitDiagItem") != null, "tray has last-hit diagnostics item");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL LAST HIT ROBUST TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
