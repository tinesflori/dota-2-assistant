using System;
using System.Collections.Generic;
using System.Text;

namespace DotaAssistant
{
    /// <summary>Справочник вызванных способностей Invoker (10 скиллов + Invoke).</summary>
    public static class InvokerSkillCatalog
    {
        public class InvokedSpell
        {
            public string Key = "";
            public string Display = "";
            public double Cooldown;
        }

        public const double InvokeCooldown = 6.0;

        private static readonly Dictionary<string, InvokedSpell> Spells = Build();

        private static Dictionary<string, InvokedSpell> Build()
        {
            Dictionary<string, InvokedSpell> d = new Dictionary<string, InvokedSpell>(StringComparer.OrdinalIgnoreCase);
            Add(d, "invoker_cold_snap", "Cold Snap", 16.0);
            Add(d, "invoker_ghost_walk", "Ghost Walk", 35.0);
            Add(d, "invoker_tornado", "Tornado", 30.0);
            Add(d, "invoker_emp", "EMP", 30.0);
            Add(d, "invoker_alacrity", "Alacrity", 15.0);
            Add(d, "invoker_chaos_meteor", "Chaos Meteor", 25.0);
            Add(d, "invoker_sun_strike", "Sun Strike", 25.0);
            Add(d, "invoker_forge_spirit", "Forge Spirit", 30.0);
            Add(d, "invoker_ice_wall", "Ice Wall", 25.0);
            Add(d, "invoker_deafening_blast", "Deafening Blast", 40.0);
            return d;
        }

        private static void Add(Dictionary<string, InvokedSpell> d, string key, string display, double cooldown)
        {
            InvokedSpell s = new InvokedSpell();
            s.Key = key;
            s.Display = display;
            s.Cooldown = cooldown;
            d[key] = s;
        }

        public static bool TryGetInvoked(string gsiName, out InvokedSpell info)
        {
            info = null;
            if (string.IsNullOrEmpty(gsiName)) return false;
            return Spells.TryGetValue(gsiName.Trim(), out info);
        }

        public static bool IsEmptySlotName(string gsiName)
        {
            if (string.IsNullOrEmpty(gsiName)) return true;
            string n = gsiName.Trim().ToLowerInvariant();
            return n.StartsWith("invoker_empty", StringComparison.Ordinal) || n.IndexOf("empty", StringComparison.Ordinal) >= 0;
        }

        public static List<InvokedSpell> All
        {
            get
            {
                List<InvokedSpell> list = new List<InvokedSpell>(Spells.Values);
                list.Sort(delegate(InvokedSpell a, InvokedSpell b) { return string.Compare(a.Display, b.Display, StringComparison.Ordinal); });
                return list;
            }
        }
    }

    /// <summary>
    /// Отслеживает кулдауны способностей Invoker по GSI (блок abilities):
    /// - прямые cooldown-поля GSI для слотов/Invoke;
    /// - исчезновение/опустошение слота invoked-способности (каст) — локальный обратный отсчёт по базовому КД
    ///   (помечается «≈», если GSI не отдал точный остаток);
    /// - учитывает историю состояний GSI, чтобы не пропустить быстрый каст+Invoke между тиками UI.
    /// </summary>
    public class InvokerSkillTracker
    {
        public const int InvokerHeroId = 74;
        public const int MaxRows = 7;

        private class CooldownState
        {
            public double Remaining;
            public DateTime At;
            public double Total;
            public bool Approx;
        }

        private class SlotState
        {
            public string Spell = "";
            public bool HadCooldown;
            public double LastCooldown;
        }

        private readonly Dictionary<string, CooldownState> _cooldowns = new Dictionary<string, CooldownState>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SlotState> _slots = new Dictionary<string, SlotState>(StringComparer.Ordinal);
        private int _heroId = 0;
        private string _matchId = "";

        public int CooldownCount { get { return _cooldowns.Count; } }
        public int TrackedSlots { get { return _slots.Count; } }

        /// <summary>Событие при обнаружении каста invoked-способности (прямой КД GSI или опустевший слот).</summary>
        public event Action<string> SpellCast;

        public void Reset()
        {
            _cooldowns.Clear();
            _slots.Clear();
            _heroId = 0;
            _matchId = "";
        }

        private static string Norm(string name)
        {
            return string.IsNullOrEmpty(name) ? "" : name.Trim().ToLowerInvariant();
        }

        private static DateTime SnapshotAt(GsiState st, DateTime now)
        {
            DateTime at = st != null ? st.ReceivedAt : DateTime.MinValue;
            if (at == DateTime.MinValue || at > now.AddSeconds(2)) at = now;
            return at;
        }

        private static double RemainingAt(CooldownState s, DateTime now)
        {
            if (s == null) return 0;
            double rem = s.Remaining - (now - s.At).TotalSeconds;
            return rem > 0 ? rem : 0;
        }

        private static GsiAbility FindInvoke(GsiState st)
        {
            if (st == null || st.Abilities == null) return null;
            foreach (GsiAbility ab in st.Abilities)
                if (ab != null && string.Equals(Norm(ab.Name), "invoker_invoke", StringComparison.Ordinal)) return ab;
            return null;
        }

        /// <summary>Обработать новое состояние GSI (вызывать по порядку поступления состояний).</summary>
        public void Observe(GsiState st, DateTime now)
        {
            if (st == null) return;
            if (st.HeroId != InvokerHeroId)
            {
                Reset();
                return;
            }
            string mid = st.MatchId ?? "";
            if (_heroId != st.HeroId || (_matchId.Length > 0 && mid.Length > 0 && !string.Equals(_matchId, mid, StringComparison.Ordinal)))
                Reset();
            _heroId = st.HeroId;
            if (mid.Length > 0) _matchId = mid;

            DateTime at = SnapshotAt(st, now);
            if (_cooldowns.Count > 0)
            {
                List<string> expired = new List<string>();
                foreach (KeyValuePair<string, CooldownState> kv in _cooldowns)
                    if (RemainingAt(kv.Value, at) <= 0.05) expired.Add(kv.Key);
                for (int i = 0; i < expired.Count; i++) _cooldowns.Remove(expired[i]);
            }
            if (st.Abilities == null)
            {
                _slots.Clear();
                return;
            }

            Dictionary<string, SlotState> current = new Dictionary<string, SlotState>(StringComparer.Ordinal);
            List<string> castEvents = new List<string>();
            foreach (GsiAbility ab in st.Abilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.Name) || ab.Passive) continue;
                string key = Norm(ab.Name);
                InvokerSkillCatalog.InvokedSpell info;
                if (!InvokerSkillCatalog.TryGetInvoked(key, out info)) continue;
                string slot = ab.Slot ?? "";
                if (slot.Length == 0) continue;
                SlotState ss;
                if (!current.TryGetValue(slot, out ss))
                {
                    ss = new SlotState();
                    ss.Spell = key;
                    current[slot] = ss;
                }
                ss.LastCooldown = ab.Cooldown;
                if (ab.Cooldown > 0.05)
                {
                    SlotState prevDirect;
                    bool wasReadySame = _slots.TryGetValue(slot, out prevDirect) && prevDirect != null &&
                                        string.Equals(prevDirect.Spell, key, StringComparison.OrdinalIgnoreCase) &&
                                        prevDirect.LastCooldown <= 0.05;
                    ss.HadCooldown = true;
                    CooldownState cs = new CooldownState();
                    cs.Remaining = ab.Cooldown;
                    cs.At = at;
                    cs.Total = Math.Max(info.Cooldown, ab.Cooldown);
                    cs.Approx = false;
                    _cooldowns[key] = cs;
                    if (wasReadySame) castEvents.Add(key);
                }
            }

            // Если тот же скилл остаётся в слоте и до этого уже наблюдался его прямой КД — не считаем
            // последующее опустошение слота новым кастом.
            foreach (KeyValuePair<string, SlotState> kv in current)
            {
                SlotState old;
                if (_slots.TryGetValue(kv.Key, out old) && old != null && old.Spell == kv.Value.Spell && old.HadCooldown)
                    kv.Value.HadCooldown = true;
            }

            // Каст invoked-способности: слот был занят готовым скиллом и опустел/исчез.
            // Замена на другой invoked-скилл (Invoke) кастом не считается.
            foreach (KeyValuePair<string, SlotState> pv in _slots)
            {
                SlotState prev = pv.Value;
                if (prev == null || string.IsNullOrEmpty(prev.Spell)) continue;
                SlotState cur;
                current.TryGetValue(pv.Key, out cur);
                if (cur != null && cur.Spell == prev.Spell) continue;
                if (cur != null) continue; // заменён другим скиллом — это Invoke, а не каст
                if (prev.HadCooldown) continue;
                CooldownState existing;
                double rem = _cooldowns.TryGetValue(prev.Spell, out existing) ? RemainingAt(existing, at) : 0;
                if (rem > 0.05) continue;
                InvokerSkillCatalog.InvokedSpell info;
                if (!InvokerSkillCatalog.TryGetInvoked(prev.Spell, out info)) continue;
                CooldownState cs = new CooldownState();
                cs.Remaining = info.Cooldown;
                cs.At = at;
                cs.Total = info.Cooldown;
                cs.Approx = true;
                _cooldowns[prev.Spell] = cs;
                castEvents.Add(prev.Spell);
            }

            _slots.Clear();
            foreach (KeyValuePair<string, SlotState> kv in current) _slots[kv.Key] = kv.Value;
            for (int i = 0; i < castEvents.Count; i++)
            {
                Action<string> ev = SpellCast;
                if (ev == null) continue;
                try { ev(castEvents[i]); } catch { }
            }
        }

        /// <summary>Строки для верхней панели: активные КД (ближайшие к готовности сверху), затем готовые слоты и Invoke.</summary>
        public List<CooldownForm.CooldownRow> BuildRows(GsiState st, DateTime now)
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>();
            if (st == null || st.HeroId != InvokerHeroId || st.Abilities == null || st.Abilities.Count == 0) return rows;

            List<string> expired = new List<string>();
            List<CooldownForm.CooldownRow> active = new List<CooldownForm.CooldownRow>();
            HashSet<string> included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, CooldownState> kv in _cooldowns)
            {
                double rem = RemainingAt(kv.Value, now);
                if (rem <= 0.05) { expired.Add(kv.Key); continue; }
                InvokerSkillCatalog.InvokedSpell info;
                if (!InvokerSkillCatalog.TryGetInvoked(kv.Key, out info)) continue;
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Name = info.Display;
                r.Remaining = rem;
                r.Total = kv.Value.Total > 0.05 ? kv.Value.Total : info.Cooldown;
                r.Approx = kv.Value.Approx;
                active.Add(r);
                included.Add(kv.Key);
            }
            for (int i = 0; i < expired.Count; i++) _cooldowns.Remove(expired[i]);

            // Invoke: прямой КД из GSI с локальным досчётом от времени получения состояния.
            GsiAbility invokeAb = FindInvoke(st);
            DateTime snapAt = SnapshotAt(st, now);
            double invokeRem = 0;
            if (invokeAb != null && invokeAb.Cooldown > 0.05)
            {
                invokeRem = invokeAb.Cooldown - Math.Max(0, (now - snapAt).TotalSeconds);
                if (invokeRem < 0) invokeRem = 0;
            }
            bool invokeActive = invokeRem > 0.05;
            if (invokeActive)
            {
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Name = "Invoke";
                r.Remaining = invokeRem;
                r.Total = Math.Max(InvokerSkillCatalog.InvokeCooldown, invokeRem);
                r.Approx = false;
                active.Add(r);
            }
            active.Sort(delegate(CooldownForm.CooldownRow a, CooldownForm.CooldownRow b) { return a.Remaining.CompareTo(b.Remaining); });
            for (int i = 0; i < active.Count && rows.Count < MaxRows; i++) rows.Add(active[i]);

            // Готовые текущие invoked-слоты (не больше двух).
            int readySlots = 0;
            foreach (GsiAbility ab in st.Abilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.Name) || ab.Passive) continue;
                string key = Norm(ab.Name);
                InvokerSkillCatalog.InvokedSpell info;
                if (!InvokerSkillCatalog.TryGetInvoked(key, out info)) continue;
                if (included.Contains(key)) continue;
                if (rows.Count >= MaxRows) break;
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Name = info.Display;
                r.Remaining = 0;
                r.Total = info.Cooldown;
                r.Approx = false;
                rows.Add(r);
                included.Add(key);
                readySlots++;
                if (readySlots >= 2) break;
            }
            if (!invokeActive && rows.Count < MaxRows)
            {
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Name = "Invoke";
                r.Remaining = 0;
                r.Total = InvokerSkillCatalog.InvokeCooldown;
                r.Approx = false;
                rows.Add(r);
            }
            return rows;
        }

        public string GetEmptyText(GsiState st)
        {
            if (st == null || st.HeroId != InvokerHeroId) return "Панель Invoker появится в матче за Invoker";
            if (st.Abilities == null || st.Abilities.Count == 0) return "Ожидание данных о способностях (GSI abilities)…";
            return "Нет данных о кулдаунах Invoker";
        }
    }
}
