using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ДРАФТ-ПОМОЩНИК (v1.30.0) ============================
        // Во время выбора героя показывает: кого опасаться, кого взять в ответ (по матчапам врагов),
        // синергию с союзниками и винрейт выбранного героя. Всё считается локально по кэшу OpenDota.

        private string _draftAdviceText = "";
        private string _draftAdviceSig = "";
        private bool _draftAdviceBusy = false;
        private bool _draftAdvicePending = false;
        private int _draftLastOwn = 0;
        private int _draftLastPos = 0;
        private List<int> _draftLastAllies = new List<int>();
        private List<int> _draftLastEnemies = new List<int>();
        private Dictionary<int, OpenDota.HeroPubStat> _draftPubStats = null;
        private readonly object _draftDataLock = new object();
        private readonly Dictionary<int, Dictionary<int, double>> _draftEnemyMatchups = new Dictionary<int, Dictionary<int, double>>();
        private List<PickSuggestion> _draftPickSuggestions = new List<PickSuggestion>();

        private static bool IsDraftActive(GsiState st)
        {
            if (st == null) return false;
            // В драфте GSI может отдавать activity=playing при game_state=HERO_SELECTION — сначала проверяем фазу драфта.
            if (IsDraftPregameState(st.GameState)) return true;
            return false;
        }

        private static string JoinHeroNames(IList<int> ids, int max)
        {
            if (ids == null || ids.Count == 0) return "—";
            List<string> names = new List<string>();
            foreach (int id in ids)
            {
                if (id <= 0) continue;
                string n = OpenDota.HeroDisplayName(id);
                if (!string.IsNullOrEmpty(n) && !n.StartsWith("Герой #")) names.Add(n);
                if (names.Count >= max) break;
            }
            return names.Count > 0 ? string.Join(", ", names.ToArray()) : "—";
        }

        private static string MakeDraftSig(int own, int pos, IList<int> allies, IList<int> enemies)
        {
            List<int> a = allies != null ? new List<int>(allies) : new List<int>();
            List<int> e = enemies != null ? new List<int>(enemies) : new List<int>();
            a.Sort();
            e.Sort();
            StringBuilder sb = new StringBuilder();
            sb.Append(own).Append('|').Append(pos).Append('|');
            foreach (int id in a) sb.Append(id).Append(',');
            sb.Append('|');
            foreach (int id in e) sb.Append(id).Append(',');
            return sb.ToString();
        }

        private string ComposeDraftAdvice(bool loading)
        {
            StringBuilder sb = new StringBuilder();
            Dictionary<int, Dictionary<int, double>> matchupsSnap = new Dictionary<int, Dictionary<int, double>>();
            Dictionary<int, OpenDota.HeroPubStat> pubSnap = null;
            lock (_draftDataLock)
            {
                foreach (KeyValuePair<int, Dictionary<int, double>> kv in _draftEnemyMatchups)
                    if (kv.Value != null) matchupsSnap[kv.Key] = new Dictionary<int, double>(kv.Value);
                pubSnap = _draftPubStats;
            }
            sb.AppendLine(DraftAdvisor.ThreatsLine(_draftLastEnemies));
            sb.AppendLine(DraftAdvisor.PicksLine(_draftPickSuggestions, loading));
            sb.AppendLine(DraftAdvisor.SynergyLine(_draftLastOwn, _draftLastAllies));
            sb.AppendLine(DraftAdvisor.OwnHeroLine(_draftLastOwn, _draftLastPos, _draftLastEnemies, matchupsSnap, pubSnap));
            return sb.ToString().TrimEnd();
        }

        /// <summary>Обновить драфт-помощника (вызывать из UI-потока при смене драфта/героя).</summary>
        private void UpdateDraftAssistant(GsiState st)
        {
            try
            {
                if (!IsDraftActive(st))
                {
                    if (_draftAdviceText.Length > 0)
                    {
                        _draftAdviceText = "";
                        _draftAdviceSig = "";
                    }
                    return;
                }
                List<int> allies, enemies;
                ResolveDraftSides(st, out allies, out enemies);
                allies.Remove(st.HeroId);
                int own = st.HeroId;
                int pos = _settings != null ? _settings.PreferredPosition : 0;
                string sig = MakeDraftSig(own, pos, allies, enemies);
                if (sig == _draftAdviceSig && !_draftAdvicePending) return;
                _draftAdviceSig = sig;
                _draftLastOwn = own;
                _draftLastPos = pos;
                _draftLastAllies = new List<int>(allies);
                _draftLastEnemies = new List<int>(enemies);
                if (allies.Count == 0 && enemies.Count == 0)
                {
                    _draftPickSuggestions = new List<PickSuggestion>();
                    _draftAdviceText = "Ждём драфт: как только появятся герои — подскажу, кого опасаться и кого взять в ответ.";
                    return;
                }
                bool loading = enemies.Count > 0;
                _draftAdviceText = ComposeDraftAdvice(loading);
                if (_draftAdviceBusy)
                {
                    _draftAdvicePending = true;
                    return;
                }
                if (enemies.Count == 0 && _draftPubStats != null) return;
                _draftAdviceBusy = true;
                _draftAdvicePending = false;
                List<int> needEnemies = new List<int>();
                foreach (int e in enemies) if (e > 0) needEnemies.Add(e);
                int ownSnap = own;
                List<int> alliesSnap = new List<int>(allies);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        string err = "";
                        if (_draftPubStats == null)
                        {
                            Dictionary<int, OpenDota.HeroPubStat> ps = OpenDota.GetHeroPubStats(out err);
                            if (ps != null && ps.Count > 0) _draftPubStats = ps;
                        }
                        foreach (int eid in needEnemies)
                        {
                            lock (_draftDataLock)
                            {
                                Dictionary<int, double> existing;
                                if (_draftEnemyMatchups.TryGetValue(eid, out existing) && existing != null && existing.Count > 0) continue;
                            }
                            Dictionary<int, double> map = OpenDota.GetHeroMatchups(eid, out err);
                            lock (_draftDataLock) { _draftEnemyMatchups[eid] = map ?? new Dictionary<int, double>(); }
                        }
                        List<PickSuggestion> picks;
                        lock (_draftDataLock)
                        {
                            picks = DraftAdvisor.RankCounterPicks(ownSnap, alliesSnap, needEnemies,
                                _draftEnemyMatchups, _draftPubStats, pos, 3);
                        }
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                _draftAdviceBusy = false;
                                if (_draftAdviceSig == sig)
                                {
                                    _draftPickSuggestions = picks ?? new List<PickSuggestion>();
                                    _draftAdvicePending = false;
                                    _draftAdviceText = ComposeDraftAdvice(false);
                                    GsiState cur = LiveState();
                                    if (IsDraftActive(cur))
                                    {
                                        try { UpdateAdviceContext(cur); } catch { }
                                        if (_overlay != null && _overlay.Visible) try { TryUpdateOverlay(cur); } catch { }
                                    }
                                }
                                else
                                {
                                    _draftAdvicePending = true;
                                    _draftAdviceBusy = false;
                                    GsiState cur = LiveState();
                                    if (IsDraftActive(cur)) UpdateDraftAssistant(cur);
                                }
                            });
                        }
                        catch { _draftAdviceBusy = false; }
                    }
                    catch
                    {
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                _draftAdviceBusy = false;
                                if (_draftAdviceSig == sig)
                                {
                                    _draftAdvicePending = false;
                                    _draftAdviceText = ComposeDraftAdvice(false);
                                    GsiState cur = LiveState();
                                    if (IsDraftActive(cur))
                                    {
                                        try { UpdateAdviceContext(cur); } catch { }
                                        if (_overlay != null && _overlay.Visible) try { TryUpdateOverlay(cur); } catch { }
                                    }
                                }
                            });
                        }
                        catch { _draftAdviceBusy = false; }
                    }
                });
            }
            catch { }
        }

        /// <summary>Короткая строка для оверлея во время драфта (2–3 строки).</summary>
        private string DraftOverlayNext()
        {
            string threats = DraftAdvisor.ThreatsLine(_draftLastEnemies);
            if (threats.Length > 110) threats = threats.Substring(0, 107) + "…";
            string picks;
            if (_draftPickSuggestions != null && _draftPickSuggestions.Count > 0)
            {
                List<string> parts = new List<string>();
                foreach (PickSuggestion p in _draftPickSuggestions)
                {
                    if (p == null) continue;
                    parts.Add(p.Name + " " + p.CounterWinRate.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%");
                    if (parts.Count >= 2) break;
                }
                picks = "🎯 Взять в ответ: " + string.Join(" · ", parts.ToArray());
            }
            else picks = DraftAdvisor.PicksLine(_draftPickSuggestions, _draftAdviceBusy);
            return threats + "\r\n" + picks;
        }

        private string DraftOverlayComponents()
        {
            Dictionary<int, Dictionary<int, double>> matchupsSnap = new Dictionary<int, Dictionary<int, double>>();
            Dictionary<int, OpenDota.HeroPubStat> pubSnap = null;
            lock (_draftDataLock)
            {
                foreach (KeyValuePair<int, Dictionary<int, double>> kv in _draftEnemyMatchups)
                    if (kv.Value != null) matchupsSnap[kv.Key] = new Dictionary<int, double>(kv.Value);
                pubSnap = _draftPubStats;
            }
            string s1 = DraftAdvisor.SynergyLine(_draftLastOwn, _draftLastAllies);
            string s2 = DraftAdvisor.OwnHeroLine(_draftLastOwn, _draftLastPos, _draftLastEnemies, matchupsSnap, pubSnap);
            if (s1.Length > 130) s1 = s1.Substring(0, 127) + "…";
            if (s2.Length > 110) s2 = s2.Substring(0, 107) + "…";
            return s1 + "\r\n" + s2;
        }

        private string DraftOverlayTips()
        {
            List<string> parts = new List<string>();
            string enemyShort = EnemyCountersShort();
            if (enemyShort.Length > 0) parts.Add("• Контр-меры: " + enemyShort);
            List<int> enemies = new List<int>(_draftLastEnemies);
            if (enemies.Count > 0 && _settings != null)
            {
                try
                {
                    int pos = _draftLastPos > 0 ? _draftLastPos : 1;
                    List<CounterSuggestion> cs = CounterItems.Suggest(enemies, pos, null);
                    if (cs != null && cs.Count > 0)
                    {
                        List<string> names = new List<string>();
                        foreach (CounterSuggestion c in cs)
                        {
                            if (c == null || string.IsNullOrEmpty(c.Name)) continue;
                            names.Add(c.Name);
                            if (names.Count >= 3) break;
                        }
                        if (names.Count > 0) parts.Add("• Предметы против врагов: " + string.Join(", ", names.ToArray()));
                    }
                }
                catch { }
            }
            parts.Add("• Смотри на роли союзников: контроль + урон решают драфт");
            parts.Add("• После драфта помощник сам покажет билд и тайминги");
            return string.Join("\r\n", parts.ToArray());
        }
    }
}
