using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ОТДЕЛЬНОЕ ОКНО «КД СПОСОБНОСТЕЙ» ПОВЕРХ ИГРЫ ============================

        private CooldownForm _cooldownForm = null;
        private readonly Dictionary<string, double> _abilityMaxCooldown = new Dictionary<string, double>();

        /// <summary>Понятное имя способности для панели КД: Track / Amplify Damage / Blade Fury / Shuriken Toss и т.п.</summary>
        private string AbilityDisplayName(GsiState st, string internalName)
        {
            if (string.IsNullOrEmpty(internalName)) return "";
            string disp;
            if (VisionAbilityCatalog.IsVisionAbility(internalName, out disp)) return disp;
            string n = internalName.Trim();
            if (n.StartsWith("item_", StringComparison.OrdinalIgnoreCase)) return PrettyAbilityName(n.Substring(5));
            string heroKey = st != null ? (st.HeroNpcName ?? "") : "";
            if (heroKey.StartsWith("npc_dota_hero_", StringComparison.OrdinalIgnoreCase)) heroKey = heroKey.Substring("npc_dota_hero_".Length);
            if (heroKey.Length > 0 && n.StartsWith(heroKey + "_", StringComparison.OrdinalIgnoreCase))
                n = n.Substring(heroKey.Length + 1);
            return PrettyAbilityName(n);
        }

        private static string PrettyAbilityName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string[] parts = raw.Split(new char[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                string p = parts[i];
                if (p.Length > 0) sb.Append(char.ToUpperInvariant(p[0]) + p.Substring(1));
            }
            return sb.ToString();
        }

        private void UpdateAbilityMaxCooldown(GsiState st)
        {
            if (st == null || st.Abilities == null) return;
            foreach (GsiAbility ab in st.Abilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.Name) || ab.Level <= 0 || ab.Passive) continue;
                string key = ab.Slot + "|" + ab.Name;
                double cur;
                if (!_abilityMaxCooldown.TryGetValue(key, out cur) || ab.Cooldown > cur)
                    _abilityMaxCooldown[key] = ab.Cooldown;
            }
        }

        private List<CooldownForm.CooldownRow> BuildCooldownRows(GsiState st)
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>();
            if (st == null || st.Abilities == null) return rows;
            foreach (GsiAbility ab in st.Abilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.Name) || ab.Level <= 0 || ab.Passive) continue;
                bool chargeRow = ab.MaxCharges > 0 && ab.Charges < ab.MaxCharges;
                if (!(ab.Cooldown > 0.5) && !chargeRow) continue;
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Name = AbilityDisplayName(st, ab.Name);
                r.Remaining = ab.Cooldown;
                double total;
                string key = ab.Slot + "|" + ab.Name;
                if (_abilityMaxCooldown.TryGetValue(key, out total) && total > 0.05) r.Total = total;
                else r.Total = Math.Max(ab.Cooldown, 1.0);
                if (r.Total < r.Remaining) r.Total = r.Remaining;
                r.Charges = ab.Charges;
                r.MaxCharges = ab.MaxCharges;
                r.Ultimate = ab.Ultimate;
                rows.Add(r);
            }
            return rows;
        }

        private bool IsCooldownPanelMatch(GsiState st)
        {
            return st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0 && !st.IsMenuState &&
                   st.Abilities != null && st.Abilities.Count > 0;
        }

        /// <summary>Обновляет отдельное окно «КД способностей» (показывается во время матча, если включено в настройках).</summary>
        private void UpdateCooldownPanel(GsiState st)
        {
            try
            {
                bool show = _settings != null && _settings.CooldownPanelEnabled && IsCooldownPanelMatch(st);
                if (!show)
                {
                    if (_cooldownForm != null && _cooldownForm.Visible) _cooldownForm.Hide();
                    return;
                }
                if (_cooldownForm == null)
                {
                    _cooldownForm = new CooldownForm();
                    _cooldownForm.MovedByUser += delegate { SaveCooldownPanelCustomPosition(); };
                }
                UpdateAbilityMaxCooldown(st);
                List<CooldownForm.CooldownRow> rows = BuildCooldownRows(st);
                _cooldownForm.ApplyLook(_settings.OverlayScale / 100f, _settings.OverlayOpacity);
                bool wasVisible = _cooldownForm.Visible;
                _cooldownForm.SetRows(rows);
                bool interactive = _overlay != null && _overlay.IsInteractive;
                if (_cooldownForm.IsInteractive != interactive) _cooldownForm.SetInteractive(interactive);
                if (!wasVisible)
                {
                    ApplyCooldownPanelPosition();
                    _cooldownForm.Show();
                }
                _cooldownForm.KeepOnTop();
            }
            catch { }
        }

        private void ApplyCooldownPanelLookAndPosition()
        {
            try
            {
                if (_cooldownForm == null) return;
                if (_settings != null)
                    _cooldownForm.ApplyLook(_settings.OverlayScale / 100f, _settings.OverlayOpacity);
                ApplyCooldownPanelPosition();
                _cooldownForm.Invalidate();
                _cooldownForm.KeepOnTop();
            }
            catch { }
        }

        private void ApplyCooldownPanelPosition()
        {
            try
            {
                if (_cooldownForm == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings != null && _settings.CooldownPanelUseCustomPos)
                {
                    int x = _settings.CooldownPanelLeft;
                    int y = _settings.CooldownPanelTop;
                    if (x < scr.Left - _cooldownForm.Width + 80) x = scr.Left - _cooldownForm.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_cooldownForm.Location != want) _cooldownForm.Location = want;
                }
                else
                {
                    // по умолчанию — сверху по центру экрана (чтобы не мешать оверлею справа сверху)
                    int x = scr.Left + (scr.Width - _cooldownForm.Width) / 2;
                    int y = scr.Top + 18;
                    Point want = new Point(x, y);
                    if (_cooldownForm.Location != want) _cooldownForm.Location = want;
                }
            }
            catch { }
        }

        private void SaveCooldownPanelCustomPosition()
        {
            try
            {
                if (_cooldownForm == null || _settings == null) return;
                _settings.CooldownPanelUseCustomPos = true;
                _settings.CooldownPanelLeft = _cooldownForm.Location.X;
                _settings.CooldownPanelTop = _cooldownForm.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void SetCooldownPanelInteractive(bool on)
        {
            try
            {
                if (_cooldownForm == null) return;
                _cooldownForm.SetInteractive(on);
                if (_cooldownForm.Visible)
                {
                    if (!on) ApplyCooldownPanelPosition();
                    _cooldownForm.KeepOnTop();
                }
            }
            catch { }
        }
    }
}
