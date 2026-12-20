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
        private CooldownForm _invokerClassicForm = null;
        private InvokerComboModel _invokerComboModel = null;
        private bool _invokerComboEventsHooked = false;
        private ToolStripMenuItem _trayInvokerCooldownItem = null;
        private ToolStripMenuItem _trayInvokerSettingsItem = null;
        private ToolStripMenuItem _trayInvokerStyleItem = null;
        private readonly InvokerSkillTracker _invokerSkills = new InvokerSkillTracker();
        private long _invokerLastSeq = 0;
        private GsiState _invokerDemoSeen = null;

        private bool IsComboInvokerStyle
        {
            get { return _settings != null && string.Equals(_settings.InvokerPanelStyle, "combo", StringComparison.OrdinalIgnoreCase); }
        }

        private Control ActiveInvokerForm
        {
            get { return IsComboInvokerStyle ? (Control)_invokerForm : (Control)_invokerClassicForm; }
        }

        private void HideInvokerForms()
        {
            if (_invokerForm != null && _invokerForm.Visible) _invokerForm.Hide();
            if (_invokerClassicForm != null && _invokerClassicForm.Visible) _invokerClassicForm.Hide();
        }

        private void DisposeInvokerComboForm()
        {
            try { if (_invokerForm != null) { _invokerForm.Close(); _invokerForm.Dispose(); _invokerForm = null; } } catch { _invokerForm = null; }
        }

        private void DisposeInvokerClassicForm()
        {
            try { if (_invokerClassicForm != null) { _invokerClassicForm.Close(); _invokerClassicForm.Dispose(); _invokerClassicForm = null; } } catch { _invokerClassicForm = null; }
        }

        private void UpdateInvokerCooldownTrayText()
        {
            try
            {
                if (_trayInvokerCooldownItem == null || _settings == null) return;
                _trayInvokerCooldownItem.Text = _settings.InvokerCooldownPanelEnabled ? "Панель скиллов Invoker: вкл" : "Панель скиллов Invoker: выкл";
                if (_trayInvokerStyleItem != null)
                    _trayInvokerStyleItem.Text = IsComboInvokerStyle
                        ? "Вид панели Invoker: новая (комбо) → старая (КД)"
                        : "Вид панели Invoker: старая (КД) → новая (комбо)";
            }
            catch { }
        }

        /// <summary>Переключить вид панели Invoker: старая простая панель КД ↔ новая комбо-панель.</summary>
        private void ToggleInvokerPanelStyle()
        {
            try
            {
                if (_settings == null) return;
                _settings.InvokerPanelStyle = IsComboInvokerStyle ? "classic" : "combo";
                _settings.Save();
                HideInvokerForms();
                if (IsComboInvokerStyle) DisposeInvokerClassicForm(); else DisposeInvokerComboForm();
                UpdateInvokerCooldownTrayText();
                UpdateInvokerCooldownPanel(LiveState());
                SetFoot(IsComboInvokerStyle
                    ? "Панель Invoker: новая комбо-панель включена"
                    : "Панель Invoker: старая панель КД способностей включена");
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
                if (!_settings.InvokerCooldownPanelEnabled) HideInvokerForms();
                SetFoot(_settings.InvokerCooldownPanelEnabled
                    ? (IsComboInvokerStyle ? "Компактная комбо-панель Invoker включена (в матче за Invoker; ПКМ по заголовку — настройки)" : "Панель КД способностей Invoker включена (в матче за Invoker)")
                    : "Панель Invoker выключена");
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
                Control f = ActiveInvokerForm;
                if (f == null || _settings == null) return;
                _settings.InvokerCooldownUseCustomPos = true;
                _settings.InvokerComboPosition = "custom";
                _settings.InvokerCooldownLeft = f.Location.X;
                _settings.InvokerCooldownTop = f.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void ReloadInvokerComboModel()
        {
            _invokerComboModel = InvokerComboModel.FromSettings(
                _settings != null ? _settings.InvokerComboData : "",
                _settings == null || _settings.InvokerComboAutoSwitcher,
                _settings != null ? _settings.InvokerComboSelected : 0);
            if (_invokerForm != null) _invokerForm.BindModel(_invokerComboModel);
        }

        private void SyncInvokerComboModelFromSettings()
        {
            InvokerComboModel m = EnsureInvokerComboModel();
            if (_settings != null) m.AutoSwitcher = _settings.InvokerComboAutoSwitcher;
            if (_invokerForm != null) _invokerForm.RefreshFromModel();
        }

        private void OnInvokerComboSettingsClick()
        {
            try
            {
                if (_settings == null) return;
                using (InvokerComboSettingsForm sf = new InvokerComboSettingsForm(_settings))
                {
                    if (sf.ShowDialog(this) != DialogResult.OK) return;
                    _settings.Save();
                    UpdateInvokerCooldownTrayText();
                    if (sf.ResetCombosRequested) ReloadInvokerComboModel();
                    else SyncInvokerComboModelFromSettings();
                    ApplyCooldownPanelLookAndPosition();
                    UpdateInvokerCooldownPanel(LiveState());
                    SetFoot("Настройки комбо-панели Invoker сохранены");
                }
            }
            catch { }
        }

        private void ApplyInvokerCooldownPanelPosition()
        {
            try
            {
                Control f = ActiveInvokerForm;
                if (f == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                int margin = 18;
                bool custom = _settings != null && _settings.InvokerCooldownUseCustomPos &&
                              string.Equals(_settings.InvokerComboPosition, "custom", StringComparison.OrdinalIgnoreCase);
                int x, y;
                if (custom)
                {
                    x = _settings.InvokerCooldownLeft;
                    y = _settings.InvokerCooldownTop;
                    if (x < scr.Left - f.Width + 80) x = scr.Left - f.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                }
                else
                {
                    string pos = _settings != null && !string.IsNullOrEmpty(_settings.InvokerComboPosition) ? _settings.InvokerComboPosition : "top-center";
                    if (pos == "top-left")
                    {
                        x = scr.Left + margin;
                        y = scr.Top + margin;
                    }
                    else if (pos == "top-right")
                    {
                        x = scr.Right - f.Width - margin;
                        y = scr.Top + margin;
                    }
                    else if (pos == "bottom-center")
                    {
                        x = scr.Left + (scr.Width - f.Width) / 2;
                        y = scr.Bottom - f.Height - 70;
                    }
                    else
                    {
                        x = scr.Left + (scr.Width - f.Width) / 2;
                        y = scr.Top + margin;
                        if (_cooldownForm != null && _cooldownForm.Visible && _settings != null && _settings.EnemyCooldownPanelEnabled)
                        {
                            Rectangle cb = _cooldownForm.Bounds;
                            // Если окно «КД врагов» уже стоит сверху по центру — панель Invoker встаёт под ним.
                            if (x < cb.Right + 8 && x + f.Width > cb.Left - 8) y = Math.Max(y, cb.Bottom + 4);
                        }
                    }
                    if (x < scr.Left) x = scr.Left;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                }
                Point want = new Point(x, y);
                if (f.Location != want) f.Location = want;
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
                    HideInvokerForms();
                    return;
                }
                List<CooldownForm.CooldownRow> rows = _invokerSkills.BuildRows(useSt, DateTime.Now);
                if (IsComboInvokerStyle)
                {
                    DisposeInvokerClassicForm();
                    if (_invokerForm == null)
                    {
                        _invokerForm = new InvokerComboForm(EnsureInvokerComboModel());
                        _invokerForm.ShowInTaskbar = false;
                        _invokerForm.MovedByUser += delegate { SaveInvokerCooldownPanelCustomPosition(); };
                        _invokerForm.Changed += delegate { SaveInvokerComboSettings(); };
                        _invokerForm.SettingsRequested += delegate { OnInvokerComboSettingsClick(); };
                    }
                    _invokerForm.ApplyLook(_settings.InvokerComboScale / 100f, _settings.InvokerComboOpacity);
                    bool wasVisible = _invokerForm.Visible;
                    _invokerForm.UpdateLive(rows);
                    if (!wasVisible)
                    {
                        ApplyInvokerCooldownPanelPosition();
                        _invokerForm.Show();
                    }
                    _invokerForm.KeepOnTop();
                }
                else
                {
                    // Старая простая панель КД способностей Invoker (как в ранних версиях): один список скиллов с кулдаунами.
                    DisposeInvokerComboForm();
                    if (_invokerClassicForm == null)
                    {
                        _invokerClassicForm = new CooldownForm();
                        _invokerClassicForm.ShowInTaskbar = false;
                        _invokerClassicForm.SetHeader("INVOKER — КД СПОСОБНОСТЕЙ", "Кулдауны Invoker · данные GSI", false);
                        _invokerClassicForm.MovedByUser += delegate { SaveInvokerCooldownPanelCustomPosition(); };
                    }
                    _invokerClassicForm.ApplyLook(_settings.InvokerComboScale / 100f, _settings.InvokerComboOpacity);
                    bool wasVisible = _invokerClassicForm.Visible;
                    _invokerClassicForm.SetEmptyText(_invokerSkills.GetEmptyText(useSt));
                    _invokerClassicForm.SetRows(rows);
                    if (!wasVisible)
                    {
                        ApplyInvokerCooldownPanelPosition();
                        _invokerClassicForm.Show();
                    }
                    _invokerClassicForm.KeepOnTop();
                }
            }
            catch { }
        }
    }
}
