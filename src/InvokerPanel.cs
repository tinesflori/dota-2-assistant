using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Комбо-панель скиллов Invoker: интерактивный конструктор комбо (список 10 вызванных способностей,
    /// 6 комбо по 6 слотов, Eul/Refresher, авто-переключение по кастам GSI) и CD-панель.
    /// Появляется в матче за Invoker; данные кулдаунов берутся из GSI abilities.
    /// </summary>
    public partial class MainForm
    {
        private InvokerComboForm _invokerForm = null;
        private InvokerComboModel _invokerComboModel = null;
        private bool _invokerComboEventsHooked = false;
        private ToolStripMenuItem _trayInvokerCooldownItem = null;
        private readonly InvokerSkillTracker _invokerSkills = new InvokerSkillTracker();
        private long _invokerLastSeq = 0;
        private GsiState _invokerDemoSeen = null;

        private void UpdateInvokerCooldownTrayText()
        {
            try
            {
                if (_trayInvokerCooldownItem == null || _settings == null) return;
                _trayInvokerCooldownItem.Text = _settings.InvokerCooldownPanelEnabled ? "Панель скиллов Invoker: вкл" : "Панель скиллов Invoker: выкл";
            }
            catch { }
        }

        private void ToggleInvokerCooldownPanel()
        {
            try
            {
                if (_settings == null) return;
                _settings.InvokerCooldownPanelEnabled = !_settings.InvokerCooldownPanelEnabled;
                _settings.Save();
                UpdateInvokerCooldownTrayText();
                UpdateInvokerCooldownPanel(LiveState());
                if (!_settings.InvokerCooldownPanelEnabled && _invokerForm != null && _invokerForm.Visible) _invokerForm.Hide();
                SetFoot(_settings.InvokerCooldownPanelEnabled
                    ? "Комбо-панель Invoker включена (появляется в матче за Invoker, двигать за заголовок)"
                    : "Комбо-панель Invoker выключена");
            }
            catch { }
        }

        private InvokerComboModel EnsureInvokerComboModel()
        {
            if (_invokerComboModel == null)
            {
                _invokerComboModel = InvokerComboModel.FromSettings(
                    _settings != null ? _settings.InvokerComboData : "",
                    _settings == null || _settings.InvokerComboAutoSwitcher,
                    _settings != null ? _settings.InvokerComboSelected : 0);
            }
            return _invokerComboModel;
        }

        private void SaveInvokerComboSettings()
        {
            try
            {
                if (_settings == null) return;
                InvokerComboModel m = EnsureInvokerComboModel();
                string data = m.Serialize();
                if (string.Equals(_settings.InvokerComboData ?? "", data, StringComparison.Ordinal) &&
                    _settings.InvokerComboAutoSwitcher == m.AutoSwitcher &&
                    _settings.InvokerComboSelected == m.SelectedCombo) return;
                _settings.InvokerComboData = data;
                _settings.InvokerComboAutoSwitcher = m.AutoSwitcher;
                _settings.InvokerComboSelected = m.SelectedCombo;
                _settings.Save();
            }
            catch { }
        }

        /// <summary>Авто-переключение шагов комбо при касте invoked-способности (событие трекера GSI).</summary>
        private void OnInvokerSpellCast(string key)
        {
            try
            {
                InvokerComboModel m = EnsureInvokerComboModel();
                if (!m.OnSpellCast(key)) return;
                SaveInvokerComboSettings();
                if (_invokerForm != null) _invokerForm.RefreshFromModel();
                SetFoot("Invoker: каст " + InvokerComboCatalog.DisplayName(key) + " · комбо #" + (m.SelectedCombo + 1) + ", шаг " + (m.ActiveSlot + 1));
            }
            catch { }
        }

        private void SaveInvokerCooldownPanelCustomPosition()
        {
            try
            {
                if (_invokerForm == null || _settings == null) return;
                _settings.InvokerCooldownUseCustomPos = true;
                _settings.InvokerCooldownLeft = _invokerForm.Location.X;
                _settings.InvokerCooldownTop = _invokerForm.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void ApplyInvokerCooldownPanelPosition()
        {
            try
            {
                if (_invokerForm == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings != null && _settings.InvokerCooldownUseCustomPos)
                {
                    int x = _settings.InvokerCooldownLeft;
                    int y = _settings.InvokerCooldownTop;
                    if (x < scr.Left - _invokerForm.Width + 80) x = scr.Left - _invokerForm.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_invokerForm.Location != want) _invokerForm.Location = want;
                }
                else
                {
                    int x = scr.Left + (scr.Width - _invokerForm.Width) / 2;
                    int y = scr.Top + 18;
                    if (_cooldownForm != null && _cooldownForm.Visible && _settings != null && _settings.EnemyCooldownPanelEnabled)
                    {
                        Rectangle cb = _cooldownForm.Bounds;
                        // Если окно «КД врагов» уже стоит сверху по центру — панель Invoker встаёт под ним.
                        if (x < cb.Right + 8 && x + _invokerForm.Width > cb.Left - 8) y = Math.Max(y, cb.Bottom + 4);
                    }
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_invokerForm.Location != want) _invokerForm.Location = want;
                }
            }
            catch { }
        }

        private void UpdateInvokerCooldownPanel(GsiState st)
        {
            try
            {
                if (!_invokerComboEventsHooked)
                {
                    _invokerSkills.SpellCast += OnInvokerSpellCast;
                    _invokerComboEventsHooked = true;
                }
                bool fromGsi = _gsi != null && _gsi.Current != null;
                GsiState useSt = st;
                if (_gsi != null)
                {
                    List<GsiState> hist = _gsi.GetStatesAfter(_invokerLastSeq);
                    for (int i = 0; i < hist.Count; i++)
                    {
                        GsiState hs = hist[i];
                        if (hs == null) continue;
                        _invokerLastSeq = hs.Sequence;
                        if (hs.HeroId == InvokerSkillTracker.InvokerHeroId) _invokerSkills.Observe(hs, DateTime.Now);
                        else _invokerSkills.Reset();
                    }
                    if (fromGsi)
                    {
                        GsiState cur = _gsi.Current;
                        if (cur != null) useSt = cur;
                    }
                }
                if (!fromGsi && st != null)
                {
                    if (!object.ReferenceEquals(st, _invokerDemoSeen))
                    {
                        _invokerDemoSeen = st;
                        if (st.HeroId == InvokerSkillTracker.InvokerHeroId) _invokerSkills.Observe(st, DateTime.Now);
                        else _invokerSkills.Reset();
                    }
                    useSt = st;
                }
                else if (!fromGsi && st == null)
                {
                    _invokerDemoSeen = null;
                    _invokerSkills.Reset();
                }

                bool show = _settings != null && _settings.InvokerCooldownPanelEnabled && useSt != null &&
                            useSt.HeroId == InvokerSkillTracker.InvokerHeroId &&
                            useSt.IsPlaying && useSt.ClockTime >= 0 && !useSt.IsMenuState;
                if (!show)
                {
                    if (_invokerForm != null && _invokerForm.Visible) _invokerForm.Hide();
                    return;
                }
                if (_invokerForm == null)
                {
                    _invokerForm = new InvokerComboForm(EnsureInvokerComboModel());
                    _invokerForm.ShowInTaskbar = false;
                    _invokerForm.MovedByUser += delegate { SaveInvokerCooldownPanelCustomPosition(); };
                    _invokerForm.Changed += delegate { SaveInvokerComboSettings(); };
                }
                List<CooldownForm.CooldownRow> rows = _invokerSkills.BuildRows(useSt, DateTime.Now);
                _invokerForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                bool wasVisible = _invokerForm.Visible;
                _invokerForm.UpdateLive(rows);
                if (!wasVisible)
                {
                    ApplyInvokerCooldownPanelPosition();
                    _invokerForm.Show();
                }
                _invokerForm.KeepOnTop();
            }
            catch { }
        }
    }
}
