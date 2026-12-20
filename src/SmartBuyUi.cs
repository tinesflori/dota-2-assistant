using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ УМНЫЙ ЗАКУП (v1.28.0) ============================

        private ToolStripMenuItem _traySmartBuyItem = null;

        /// <summary>Союзники из драфта (GSI/экран) + сам игрок. Пусто, если сторону определить нельзя.</summary>
        private List<int> GetAllyHeroIds(GsiState st)
        {
            List<int> res = new List<int>();
            if (st == null) return res;
            List<int> team2 = (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) ? st.DraftTeam2 : _savedDraftTeam2;
            List<int> team3 = (st.DraftTeam3 != null && st.DraftTeam3.Count > 0) ? st.DraftTeam3 : _savedDraftTeam3;
            bool? iAmRadiant = null;
            if (st.TeamName == "radiant") iAmRadiant = true;
            else if (st.TeamName == "dire") iAmRadiant = false;
            else if (st.HeroId > 0)
            {
                if (team2 != null && team2.Contains(st.HeroId)) iAmRadiant = true;
                else if (team3 != null && team3.Contains(st.HeroId)) iAmRadiant = false;
            }
            List<int> src = null;
            if (iAmRadiant == true) src = team2;
            else if (iAmRadiant == false) src = team3;
            if (src != null)
            {
                foreach (int id in src) if (id > 0 && !res.Contains(id)) res.Add(id);
            }
            int me = st.HeroId > 0 ? st.HeroId : _buildHeroId;
            if (me > 0 && !res.Contains(me)) res.Add(me);
            return res;
        }

        /// <summary>Собирает контекст и запускает «Умный закуп» (только правила/статистика, без сети).</summary>
        private SmartBuyResult ComputeSmartBuy(GsiState st)
        {
            SmartBuyContext c = new SmartBuyContext();
            int stHero = st != null && st.HeroId > 0 ? st.HeroId : 0;
            c.HeroId = stHero > 0 ? stHero : _buildHeroId;
            if (c.HeroId <= 0) return null;
            bool buildMatches = _buildHeroId == c.HeroId;
            c.Position = buildMatches && _buildPosition > 0 ? _buildPosition : (_settings != null ? _settings.PreferredPosition : 0);
            c.BuildItems = buildMatches && _buildItems != null ? _buildItems : new List<BuildItem>();
            c.Situational = buildMatches && _buildSituational != null ? _buildSituational : new List<SituationalItem>();
            c.EnemyHeroIds = _enemyHeroIds != null ? new List<int>(_enemyHeroIds) : new List<int>();
            c.Owned = CurrentOwnedSet(st);
            c.AllyHeroIds = GetAllyHeroIds(st);
            bool inGame = st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0 && st.HeroId == c.HeroId;
            if (inGame)
            {
                c.InGame = true;
                c.ClockSeconds = st.ClockTime;
                c.Gold = st.Gold;
                c.Gpm = st.Gpm;
                c.Kills = st.Kills;
                c.Deaths = st.Deaths;
                c.Assists = st.Assists;
                c.RadiantScore = st.RadiantScore;
                c.DireScore = st.DireScore;
                c.TeamName = st.TeamName ?? "";
            }
            if (_settings != null && _settings.SmartBuyEnabled)
            {
                try { c.Personal = BuyHistory.GetStats(c.HeroId, c.Position); } catch { c.Personal = null; }
            }
            return SmartBuy.Analyze(c);
        }

        /// <summary>Дописывает блок «🧠 Умный закуп» в общий текст вкладки билда.</summary>
        private void AppendSmartBuyInfo(StringBuilder sb, GsiState st)
        {
            if (_settings == null || !_settings.SmartBuyEnabled) return;
            SmartBuyResult r = null;
            try { r = ComputeSmartBuy(st); } catch { r = null; }
            if (r == null) return;
            sb.AppendLine();
            sb.AppendLine("━━━ 🧠 Умный закуп ━━━");
            if (r.Lines != null)
                foreach (string line in r.Lines) if (!string.IsNullOrEmpty(line)) sb.AppendLine(line);
            if (r.PersonalLines != null && r.PersonalLines.Count > 0)
            {
                foreach (string line in r.PersonalLines) if (!string.IsNullOrEmpty(line)) sb.AppendLine(line);
            }
            else
            {
                sb.AppendLine("📊 Личная статистика появится после матчей с GSI: какие предметы и на какой минуте ты покупаешь (хранится локально).");
            }
            sb.AppendLine("ℹ Умный закуп — правила и статистика, без ИИ. Вкл/выкл — в меню в трее.");
        }

        private void UpdateSmartBuyTrayText()
        {
            try
            {
                if (_traySmartBuyItem == null || _settings == null) return;
                _traySmartBuyItem.Text = _settings.SmartBuyEnabled ? "Умный закуп: вкл" : "Умный закуп: выкл";
            }
            catch { }
        }

        private void ToggleSmartBuy()
        {
            try
            {
                if (_settings == null) return;
                _settings.SmartBuyEnabled = !_settings.SmartBuyEnabled;
                _settings.Save();
                UpdateSmartBuyTrayText();
                GsiState st = LiveState();
                try { UpdateFarmAdvice(st); } catch { }
                try { UpdateAdviceContext(st); } catch { }
                if (_overlay != null && _overlay.Visible) TryUpdateOverlay(st);
                SetFoot(_settings.SmartBuyEnabled
                    ? "Умный закуп включён: приоритеты по врагам, темпу, золоту и твоей статистике"
                    : "Умный закуп выключен");
            }
            catch { }
        }
    }
}
