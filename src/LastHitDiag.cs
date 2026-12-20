using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ДИАГНОСТИКА ЛАСТХИТА (v1.29.1) ============================
        // Лёгкий кольцевой журнал последних событий ластхита: чтения урона OCR, смены цвета/типа звёзд.
        // Если звёзды начинают часто мелькать (много смен цвета за 4 с) — автоматически сохраняет отчёт
        // и кадр экрана в reports\last_hit_flicker_*.txt/.png. Тестировщику достаточно прислать этот файл.
        // Вручную: трей → «Диагностика ластхита: сохранить отчёт».

        private const int LhDiagMaxOcr = 40;
        private const int LhDiagMaxEvents = 80;
        private readonly List<string> _lhDiagOcrLines = new List<string>();
        private readonly List<string> _lhDiagEventLines = new List<string>();
        private readonly List<DateTime> _lhDiagFlipTimes = new List<DateTime>();
        private DateTime _lhDiagLastAutoAt = DateTime.MinValue;
        private int _lhDiagWantShot = 0;
        private string _lhDiagShotBase = "";
        private string _lhDiagLastRawInfo = "";
        private ToolStripMenuItem _trayLastHitDiagItem = null;

        private static string CreepTypeLabel(int t)
        {
            if (t == LastHitVision.CreepRanged) return "ranged";
            if (t == LastHitVision.CreepSiege) return "siege";
            return "melee";
        }

        private static void LhDiagAdd(List<string> list, string text, int max)
        {
            try
            {
                list.Add(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + (text ?? ""));
                if (list.Count > max) list.RemoveRange(0, list.Count - max);
            }
            catch { }
        }

        private void LhDiagOcr(string text)
        {
            if (_demo) return;
            LhDiagAdd(_lhDiagOcrLines, text, LhDiagMaxOcr);
        }

        private void LhDiagEvent(string text)
        {
            if (_demo) return;
            LhDiagAdd(_lhDiagEventLines, text, LhDiagMaxEvents);
        }

        private void LhDiagColorFlip(LastHitTrack t, bool prevGreen, bool newGreen, LastHitStarInfo r, DateTime now)
        {
            if (_demo || t == null) return;
            string line = "цвет " + (prevGreen ? "зелёный" : "красный") + "→" + (newGreen ? "зелёный" : "красный") +
                " @ (" + ((int)Math.Round(t.X)).ToString(CultureInfo.InvariantCulture) + "," + ((int)Math.Round(t.Y)).ToString(CultureInfo.InvariantCulture) + ")" +
                " fill=" + (r != null ? r.Fill.ToString("0.000", CultureInfo.InvariantCulture) : "?") +
                " hp=" + (r != null ? r.EstimatedHp.ToString("0", CultureInfo.InvariantCulture) : "?") +
                " тип=" + CreepTypeLabel(t.CreepType) + (t.Ally ? " союзный" : " враг") +
                " урон=" + _lastHitDamage + "+" + _lastHitBonusHp.ToString("0.#", CultureInfo.InvariantCulture);
            LhDiagAdd(_lhDiagEventLines, line, LhDiagMaxEvents);
            _lhDiagFlipTimes.Add(now);
            while (_lhDiagFlipTimes.Count > 64) _lhDiagFlipTimes.RemoveAt(0);
            // Аномалия «мелькания»: 6+ смен цвета за 4 секунды.
            int recent = 0;
            for (int i = _lhDiagFlipTimes.Count - 1; i >= 0; i--)
                if ((now - _lhDiagFlipTimes[i]).TotalSeconds <= 4.0) recent++;
            if (recent >= 6 && (now - _lhDiagLastAutoAt).TotalSeconds > 45.0)
            {
                _lhDiagLastAutoAt = now;
                try
                {
                    string path = SaveLastHitDiagFile("flicker", "авто: " + recent + " смен цвета звёзд за 4 с", true);
                    if (path.Length > 0)
                    {
                        try { if (_tray != null && _settings != null && _settings.TrayNotifications) _tray.ShowBalloonTip(5000, "Dota 2 Помощник — диагностика ластхита", "Звёзды часто мелькают — сохранил отчёт: " + path, ToolTipIcon.Info); } catch { }
                    }
                }
                catch { }
            }
        }

        private void LhDiagAfterTracks(List<LastHitStarInfo> raw, DateTime now)
        {
            if (_demo) return;
            try
            {
                int melee = 0, ranged = 0, siege = 0, green = 0;
                if (raw != null)
                {
                    foreach (LastHitStarInfo r in raw)
                    {
                        if (r == null) continue;
                        if (r.CreepType == LastHitVision.CreepRanged) ranged++;
                        else if (r.CreepType == LastHitVision.CreepSiege) siege++;
                        else melee++;
                        if (r.Green) green++;
                    }
                }
                _lhDiagLastRawInfo = "сырых полосок: " + (raw != null ? raw.Count : 0) + " (melee " + melee + ", ranged " + ranged + ", siege " + siege + ", зелёных " + green + ")";
            }
            catch { }
        }

        private string BuildLastHitDiagText(string reason)
        {
            StringBuilder sb = new StringBuilder();
            GsiState st = LiveState();
            sb.AppendLine("Dota 2 Помощник — диагностика ластхита");
            sb.AppendLine("Время: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("Причина: " + (reason ?? ""));
            sb.AppendLine("Версия: v" + AppInfo.Version);
            if (st != null)
            {
                string hname = "";
                try { hname = OpenDota.HeroDisplayName(st.HeroId); } catch { }
                sb.AppendLine("Герой: " + hname + " (id " + st.HeroId + ") · время игры: " + FmtClock(st.ClockTime) + " · матч: " + (st.MatchId ?? ""));
            }
            else sb.AppendLine("Герой: нет данных GSI");
            try { sb.AppendLine("Экран: " + Screen.PrimaryScreen.Bounds.Width + "x" + Screen.PrimaryScreen.Bounds.Height + " · масштаб " + (Screen.PrimaryScreen.Bounds.Height / 1080.0).ToString("0.00", CultureInfo.InvariantCulture)); } catch { }
            sb.AppendLine("Урон (текущий): " + _lastHitDamage + " · бонус HP обучения: " + _lastHitBonusHp.ToString("0.#", CultureInfo.InvariantCulture) +
                " · сдвиг сигнала: " + _lastHitLeadMs.ToString("0", CultureInfo.InvariantCulture) + " мс");
            sb.AppendLine("Сигнатура урона: " + (_lastHitDamageSig ?? ""));
            sb.AppendLine("Активен: " + _lastHitActive + " · помощник: " + (_settings != null && _settings.LastHitHelperEnabled) +
                " · обучение: " + (_settings != null && _settings.LastHitLearningEnabled) +
                " · крипы в кадре: " + _lastHitBarsWereVisible + " · " + _lhDiagLastRawInfo);
            sb.AppendLine();
            sb.AppendLine("--- Последние чтения урона (OCR) ---");
            foreach (string s in _lhDiagOcrLines) sb.AppendLine(s);
            sb.AppendLine();
            sb.AppendLine("--- Последние события трекера (смены цвета/типа) ---");
            foreach (string s in _lhDiagEventLines) sb.AppendLine(s);
            sb.AppendLine();
            sb.AppendLine("--- Текущие треки звёзд ---");
            try
            {
                foreach (LastHitTrack t in _lastHitTracks)
                {
                    sb.AppendLine("(" + ((int)Math.Round(t.X)).ToString(CultureInfo.InvariantCulture) + "," + ((int)Math.Round(t.Y)).ToString(CultureInfo.InvariantCulture) + ") " +
                        (t.Green ? "GREEN" : "red") + (t.Ally ? " союзный" : " враг") + " тип=" + CreepTypeLabel(t.CreepType) +
                        " hp=" + t.Hp.ToString("0", CultureInfo.InvariantCulture) + " missed=" + t.Missed);
                }
            }
            catch { }
            return sb.ToString();
        }

        private string SaveLastHitDiagFile(string prefix, string reason, bool withShot)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.ReportsDir);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                string file = Path.Combine(AppPaths.ReportsDir, "last_hit_" + prefix + "_" + stamp + ".txt");
                string text = BuildLastHitDiagText(reason);
                File.WriteAllText(file, text, new UTF8Encoding(false));
                if (withShot)
                {
                    _lhDiagShotBase = Path.Combine(AppPaths.ReportsDir, "last_hit_" + prefix + "_" + stamp);
                    Interlocked.Exchange(ref _lhDiagWantShot, 1);
                }
                return file;
            }
            catch { return ""; }
        }

        /// <summary>Вызывается из фонового потока LastHitWorker: сохранить кадр экрана для отчёта (если запрошен).</summary>
        private void TrySaveLastHitDiagShot(Bitmap capBmp)
        {
            if (capBmp == null) return;
            if (Interlocked.CompareExchange(ref _lhDiagWantShot, 0, 1) != 1) return;
            string basePath = _lhDiagShotBase;
            if (string.IsNullOrEmpty(basePath)) return;
            try { capBmp.Save(basePath + ".png", ImageFormat.Png); } catch { }
        }

        /// <summary>Трей: вручную сохранить отчёт диагностики ластхита (+ кадр экрана следующим сканом).</summary>
        private void OnLastHitDiagClick()
        {
            try
            {
                string path = SaveLastHitDiagFile("diag", "вручную из трея", true);
                SetFoot(path.Length > 0 ? "Диагностика ластхита сохранена: " + path : "Не удалось сохранить диагностику ластхита");
                if (path.Length > 0 && _tray != null)
                {
                    try { _tray.ShowBalloonTip(5000, "Dota 2 Помощник — диагностика ластхита", "Отчёт сохранён: " + path, ToolTipIcon.Info); } catch { }
                }
            }
            catch { }
        }
    }
}
