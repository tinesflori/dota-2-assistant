using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ОТДЕЛЬНОЕ ОКНО «КД СПОСОБНОСТЕЙ ВРАГОВ» ПОВЕРХ ИГРЫ ============================

        private CooldownForm _cooldownForm = null;

        /// <summary>
        /// Обновляет отдельное окно «КД способностей врагов». Оно не зависит от старого оверлея:
        /// показывается всегда, пока включено в настройках (даже вне матча — с текстом ожидания).
        /// </summary>
        private void UpdateCooldownPanel(GsiState st)
        {
            try
            {
                bool show = _settings != null && _settings.EnemyCooldownPanelEnabled;
                if (!show)
                {
                    if (_cooldownForm != null && _cooldownForm.Visible) _cooldownForm.Hide();
                    return;
                }
                if (_cooldownForm == null)
                {
                    _cooldownForm = new CooldownForm();
                    _cooldownForm.MovedByUser += delegate { SaveCooldownPanelCustomPosition(); };
                    _cooldownForm.RowClicked += delegate(string key) { OnCooldownRowClicked(key); };
                }
                RefreshEnemyPanelNames(st);
                List<CooldownForm.CooldownRow> rows = GetEnemyCooldownRows();
                _cooldownForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                bool wasVisible = _cooldownForm.Visible;
                _cooldownForm.SetEmptyText(GetEnemyPanelEmptyText(st));
                _cooldownForm.SetRows(rows);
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
                if (_cooldownForm != null)
                {
                    if (_settings != null)
                        _cooldownForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                    ApplyCooldownPanelPosition();
                    _cooldownForm.Invalidate();
                    _cooldownForm.KeepOnTop();
                }
                if (_invokerForm != null && _settings != null)
                {
                    _invokerForm.ApplyLook(_settings.InvokerComboScale / 100f, _settings.InvokerComboOpacity);
                    ApplyInvokerCooldownPanelPosition();
                    _invokerForm.Invalidate();
                    _invokerForm.KeepOnTop();
                }
                if (_invokerClassicForm != null && _settings != null)
                {
                    _invokerClassicForm.ApplyLook(_settings.InvokerComboScale / 100f, _settings.InvokerComboOpacity);
                    ApplyInvokerCooldownPanelPosition();
                    _invokerClassicForm.Invalidate();
                    _invokerClassicForm.KeepOnTop();
                }
                if (_lotusForm != null && _settings != null)
                {
                    _lotusForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                    ApplyLotusControllerPosition();
                    _lotusForm.Invalidate();
                    _lotusForm.KeepOnTop();
                }
                if (_runesForm != null && _settings != null)
                {
                    _runesForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                    ApplyRuneTrackerPosition();
                    _runesForm.Invalidate();
                    _runesForm.KeepOnTop();
                }
                if (_trainingForm != null && _settings != null)
                {
                    _trainingForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                    ApplyTrainingFormPosition();
                    _trainingForm.Invalidate();
                    _trainingForm.KeepOnTop();
                }
            }
            catch { }
        }

        private void ApplyCooldownPanelPosition()
        {
            try
            {
                if (_cooldownForm == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings != null && _settings.EnemyCooldownUseCustomPos)
                {
                    int x = _settings.EnemyCooldownLeft;
                    int y = _settings.EnemyCooldownTop;
                    if (x < scr.Left - _cooldownForm.Width + 80) x = scr.Left - _cooldownForm.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_cooldownForm.Location != want) _cooldownForm.Location = want;
                }
                else
                {
                    // по умолчанию — сверху по центру экрана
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
                _settings.EnemyCooldownUseCustomPos = true;
                _settings.EnemyCooldownLeft = _cooldownForm.Location.X;
                _settings.EnemyCooldownTop = _cooldownForm.Location.Y;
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

        private void ToggleEnemyCooldownPanel()
        {
            try
            {
                _settings.EnemyCooldownPanelEnabled = !_settings.EnemyCooldownPanelEnabled;
                _settings.Save();
                UpdateCooldownPanel(LiveState());
                UpdateEnemyCooldownTrayText();
                SetFoot(_settings.EnemyCooldownPanelEnabled ? "Окно КД врагов включено" : "Окно КД врагов выключено");
            }
            catch { }
        }

        private void UpdateEnemyCooldownTrayText()
        {
            try
            {
                if (_trayEnemyCooldownItem == null || _settings == null) return;
                _trayEnemyCooldownItem.Text = _settings.EnemyCooldownPanelEnabled ? "Окно КД врагов: вкл" : "Окно КД врагов: выкл";
            }
            catch { }
        }
    }
}
