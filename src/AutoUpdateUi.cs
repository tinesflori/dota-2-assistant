using System;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ АВТООБНОВЛЕНИЕ (v1.32.0) ============================

        private ToolStripMenuItem _trayAutoUpdateItem = null;
        private string _lastAutoUpdateTag = "";

        private void UpdateAutoUpdateTrayText()
        {
            try
            {
                if (_trayAutoUpdateItem == null || _settings == null) return;
                _trayAutoUpdateItem.Text = _settings.AutoUpdateEnabled ? "Автообновление: вкл" : "Автообновление: выкл";
            }
            catch { }
        }

        private void ToggleAutoUpdate()
        {
            try
            {
                if (_settings == null) return;
                _settings.AutoUpdateEnabled = !_settings.AutoUpdateEnabled;
                _settings.Save();
                UpdateAutoUpdateTrayText();
                SetFoot(_settings.AutoUpdateEnabled
                    ? "Автообновление включено: новый релиз скачается и установится сам, когда Dota 2 не запущена"
                    : "Автообновление выключено: обновления ставятся кнопкой «Обновить»");
            }
            catch { }
        }
    }
}
