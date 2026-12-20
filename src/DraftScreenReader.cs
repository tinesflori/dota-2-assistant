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
            if (_safeModeActive) return;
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

        /// <summary>Результат одного кадра: голосование, определение своей стороны (свой герой / team_name), сохранение врагов.</summary>
        private void OnDraftFrameRead(DraftVisionFrame frame, string teamName, int ownHero, string matchId)
        {
            _draftScanBusy = false;
            if (frame == null) return;
            DraftVisionFrame settled = _draftVisionTracker.Vote(frame);

            bool ownRadiantKnown = false, ownRadiant = false;
            string tn = (teamName ?? "").Trim().ToLowerInvariant();
            if (tn == "radiant") { ownRadiantKnown = true; ownRadiant = true; }
            else if (tn == "dire") { ownRadiantKnown = true; ownRadiant = false; }

            bool? heroSideLeft = null;
            if (ownHero > 0)
            {
                for (int i = 0; i < 5; i++) if (settled.Left[i] == ownHero) { heroSideLeft = true; break; }
                if (!heroSideLeft.HasValue)
                    for (int i = 0; i < 5; i++) if (settled.Right[i] == ownHero) { heroSideLeft = false; break; }
            }
            if (!heroSideLeft.HasValue && !ownRadiantKnown) return;
            // Главный якорь — где на экране стоит НАШ герой (работает при любой раскладке верхней панели:
            // и «Radiant слева», и «своя команда слева»). Если свой герой ещё не распознан —
            // запасной якорь: Radiant слева, Dire справа.
            bool ownLeft = heroSideLeft.HasValue ? heroSideLeft.Value : ownRadiant;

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
            List<int> ownTeam = ownLeft ? left : right;
            List<int> oppTeam = ownLeft ? right : left;

            // Храним в каноническом виде (team2 = Radiant, team3 = Dire), чтобы совпадало с GSI-драфтом
            // и с team_name игрока: тогда смена стороны между матчами не переворачивает команды.
            if (ownRadiantKnown)
            {
                _savedDraftTeam2 = new List<int>(ownRadiant ? ownTeam : oppTeam);
                _savedDraftTeam3 = new List<int>(ownRadiant ? oppTeam : ownTeam);
            }
            else
            {
                // Сторона игрока ещё неизвестна: кладём лево/право как есть — ResolveDraftSides
                // всё равно найдёт нашу команду по герою (ownHero есть в одной из половин).
                _savedDraftTeam2 = new List<int>(left);
                _savedDraftTeam3 = new List<int>(right);
            }
            _savedDraftOwnHero = ownHero;
            _savedDraftMyTeam = ownRadiantKnown ? (ownRadiant ? "radiant" : "dire") : "";
            if (!string.IsNullOrEmpty(matchId) && matchId != "0") _savedDraftMatchId = matchId;
            else if (_savedDraftMatchId.Length > 0 && _savedDraftMatchId != "0")
            {
                // Новый экранный драфт без matchid: если прошлый сохранённый драфт был с реальным matchid
                // и уже устарел (прошлый матч), не позволяем ему «приклеиться» к новому драфту.
                double savedAge = _savedDraftAtUtc != DateTime.MinValue ? (DateTime.UtcNow - _savedDraftAtUtc).TotalSeconds : double.MaxValue;
                if (savedAge > 90) _savedDraftMatchId = "";
            }
            _savedDraftAtUtc = DateTime.UtcNow;
            _enemyHeroIds = new List<int>(enemies);
            try { UpdateCounterItemsText(); } catch { }

            GsiState cur = LiveState();
            try { UpdateDraftAssistant(cur); } catch { }
            try { UpdateAdviceContext(cur); } catch { }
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
