using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ АВТООПРЕДЕЛЕНИЕ ПИКА ВРАГОВ ПО ВЕРХНЕЙ ПАНЕЛИ (БЕЗ ИИ) ============================

        private readonly DraftVisionTracker _draftVisionTracker = new DraftVisionTracker();
        private bool _draftScanBusy = false;
        private DateTime _draftScanLast = DateTime.MinValue;
        private int[] _screenLeftSlots = new int[5];
        private int[] _screenRightSlots = new int[5];
        private string _lastAutoDraftFoot = "";

        private static bool IsDraftPregameState(string gs)
        {
            if (string.IsNullOrEmpty(gs)) return false;
            return gs == "DOTA_GAMERULES_STATE_HERO_SELECTION" ||
                   gs == "DOTA_GAMERULES_STATE_STRATEGY_TIME" ||
                   gs == "DOTA_GAMERULES_STATE_WAIT_FOR_PLAYERS_TO_LOAD" ||
                   gs == "DOTA_GAMERULES_STATE_PRE_GAME";
        }

        /// <summary>Очистка распознанного по экрану пика (новый матч / рестарт таймера).</summary>
        private void ResetScreenDraftState()
        {
            for (int i = 0; i < 5; i++) { _screenLeftSlots[i] = 0; _screenRightSlots[i] = 0; }
            _draftVisionTracker.Reset();
            _lastAutoDraftFoot = "";
        }

        /// <summary>
        /// Во время выбора героя / стратегии быстро читает верхнюю панель Dota 2 (5×5 портретов) без ИИ:
        /// кропы сравниваются с артом героев со Steam CDN. Это работает в All Pick, где GSI-драфт обычно пуст.
        /// </summary>
        private void DraftScreenTick(GsiState st)
        {
            if (st == null || !IsDraftPregameState(st.GameState)) return;
            if (!SteamLocator.IsDotaRunning()) return;
            if (!SteamLocator.IsDotaForeground()) return;
            if (_draftScanBusy) return;
            if ((DateTime.Now - _draftScanLast).TotalMilliseconds < 700) return;
            if (SystemGuard.AutoPaused("распознавание драфта")) return;
            if (HeroPortraits.CachedCount() < 20)
            {
                HeroPortraits.EnsureAllAsync();
                return;
            }
            _draftScanLast = DateTime.Now;
            _draftScanBusy = true;
            string teamName = st.TeamName ?? "";
            int ownHero = st.HeroId;
            string matchId = st.MatchId ?? "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                DraftVisionFrame frame = null;
                try
                {
                    Rectangle scr = Screen.PrimaryScreen.Bounds;
                    // Верхняя панель героев занимает только первые ~7% высоты экрана — снимаем полосу 10%,
                    // а не весь экран (в 10 раз меньше пикселей и памяти на каждом кадре драфта).
                    int stripH = Math.Max(80, (int)Math.Ceiling(scr.Height * 0.10));
                    if (stripH > scr.Height) stripH = scr.Height;
                    using (Bitmap bmp = new Bitmap(scr.Width, stripH, PixelFormat.Format24bppRgb))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                            g.CopyFromScreen(scr.Left, scr.Top, 0, 0, new Size(scr.Width, stripH), CopyPixelOperation.SourceCopy);
                        frame = DraftVision.ReadFrame(bmp, scr.Width, scr.Height);
                    }
                }
                catch { frame = null; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed) OnDraftFrameRead(frame, teamName, ownHero, matchId);
                    });
                }
                catch { _draftScanBusy = false; }
            });
        }

        private static List<int> UniqueSlots(int[] slots)
        {
            List<int> res = new List<int>();
            if (slots == null) return res;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] > 0 && !res.Contains(slots[i])) res.Add(slots[i]);
            return res;
        }

        private static List<int> UniqueEnemies(int[] enemySlots, int ownHero)
        {
            List<int> res = new List<int>();
            if (enemySlots == null) return res;
            for (int i = 0; i < enemySlots.Length; i++)
            {
                int id = enemySlots[i];
                if (id > 0 && id != ownHero && !res.Contains(id)) res.Add(id);
            }
            return res;
        }

        /// <summary>Результат одного кадра: голосование, определение своей стороны (team_name / свой герой), сохранение врагов.</summary>
        private void OnDraftFrameRead(DraftVisionFrame frame, string teamName, int ownHero, string matchId)
        {
            _draftScanBusy = false;
            if (frame == null) return;
            DraftVisionFrame settled = _draftVisionTracker.Vote(frame);

            bool? teamSideLeft = null;
            if (string.Equals(teamName, "radiant", StringComparison.OrdinalIgnoreCase)) teamSideLeft = true;
            else if (string.Equals(teamName, "dire", StringComparison.OrdinalIgnoreCase)) teamSideLeft = false;
            bool? heroSideLeft = null;
            if (ownHero > 0)
            {
                for (int i = 0; i < 5; i++) if (settled.Left[i] == ownHero) { heroSideLeft = true; break; }
                if (!heroSideLeft.HasValue)
                    for (int i = 0; i < 5; i++) if (settled.Right[i] == ownHero) { heroSideLeft = false; break; }
            }
            bool ownLeft;
            if (teamSideLeft.HasValue && heroSideLeft.HasValue)
            {
                // два независимых якоря стороны противоречат друг другу — не рискуем
                if (teamSideLeft.Value != heroSideLeft.Value) return;
                ownLeft = teamSideLeft.Value;
            }
            else if (teamSideLeft.HasValue) ownLeft = teamSideLeft.Value;
            else if (heroSideLeft.HasValue) ownLeft = heroSideLeft.Value;
            else return;

            bool changed = false;
            for (int i = 0; i < 5; i++)
            {
                if (settled.Left[i] > 0 && _screenLeftSlots[i] != settled.Left[i]) { _screenLeftSlots[i] = settled.Left[i]; changed = true; }
                if (settled.Right[i] > 0 && _screenRightSlots[i] != settled.Right[i]) { _screenRightSlots[i] = settled.Right[i]; changed = true; }
            }
            List<int> enemies = UniqueEnemies(ownLeft ? _screenRightSlots : _screenLeftSlots, ownHero);
            if (enemies.Count == 0) return;
            List<int> left = UniqueSlots(_screenLeftSlots);
            List<int> right = UniqueSlots(_screenRightSlots);
            if (left.Count == 0 || right.Count == 0) return;

            _savedDraftTeam2 = left;
            _savedDraftTeam3 = right;
            if (!string.IsNullOrEmpty(matchId) && matchId != "0") _savedDraftMatchId = matchId;
            _savedDraftAtUtc = DateTime.UtcNow;
            _enemyHeroIds = new List<int>(enemies);
            try { UpdateCounterItemsText(); } catch { }

            GsiState cur = LiveState();
            try { UpdateCooldownPanel(cur); } catch { }
            try { if (_overlay != null && _overlay.Visible) TryUpdateOverlay(cur); } catch { }

            if (changed)
            {
                List<string> names = new List<string>();
                foreach (int id in enemies)
                {
                    string n = OpenDota.HeroDisplayName(id);
                    if (!string.IsNullOrEmpty(n) && !n.StartsWith("Герой #")) names.Add(n);
                }
                string joined = string.Join(", ", names.ToArray());
                if (joined.Length > 0 && joined != _lastAutoDraftFoot)
                {
                    _lastAutoDraftFoot = joined;
                    SetFoot("Пик врагов определён автоматически: " + joined);
                }
            }
        }
    }
}
