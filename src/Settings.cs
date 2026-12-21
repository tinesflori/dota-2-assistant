using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    public class AppSettings
    {
        public int IntervalSeconds { get; set; }
        public bool OnlyWhenDota { get; set; }
        public bool SoundEnabled { get; set; }
        public bool TrayNotifications { get; set; }
        public int CooldownSeconds { get; set; }
        public string SteamAccount { get; set; }
        public bool OverlayEnabled { get; set; }
        public string OverlayPosition { get; set; }
        public bool VoiceEnabled { get; set; }
        public string VoiceName { get; set; }
        public int PreferredPosition { get; set; }
        public string OverlayMode { get; set; }
        public int OverlayOpacity { get; set; }
        public int OverlayScale { get; set; }
        public bool OverlayShowTips { get; set; }
        public bool OverlayUseCustomPos { get; set; }
        public int OverlayLeft { get; set; }
        public int OverlayTop { get; set; }
        public bool OverlayShowBar { get; set; }
        public bool EnemyCooldownPanelEnabled { get; set; }
        public bool MinimapOverlayEnabled { get; set; }
        public string EnemyManualHeroes { get; set; }
        public int EnemyCooldownScale { get; set; }
        public int EnemyCooldownOpacity { get; set; }
        public bool EnemyCooldownUseCustomPos { get; set; }
        public int EnemyCooldownLeft { get; set; }
        public int EnemyCooldownTop { get; set; }
        public bool InvokerCooldownPanelEnabled { get; set; }
        public bool InvokerCooldownUseCustomPos { get; set; }
        public int InvokerCooldownLeft { get; set; }
        public int InvokerCooldownTop { get; set; }
        /// <summary>Вид панели Invoker: "classic" — старая простая панель КД способностей, "combo" — комбо-конструктор.</summary>
        public string InvokerPanelStyle { get; set; }
        public string InvokerComboData { get; set; }
        public bool InvokerComboAutoSwitcher { get; set; }
        public int InvokerComboSelected { get; set; }
        public int InvokerComboScale { get; set; }
        public int InvokerComboOpacity { get; set; }
        public string InvokerComboPosition { get; set; }
        public bool LotusControllerEnabled { get; set; }
        public bool LotusTurboMode { get; set; }
        public bool LotusControllerUseCustomPos { get; set; }
        public int LotusControllerLeft { get; set; }
        public int LotusControllerTop { get; set; }
        public bool RunesRoshanTrackerEnabled { get; set; }
        public bool RunesRoshanUseCustomPos { get; set; }
        public int RunesRoshanLeft { get; set; }
        public int RunesRoshanTop { get; set; }
        public bool LastHitHelperEnabled { get; set; }
        public bool LastHitTrainingEnabled { get; set; }
        public bool LastHitTrainingUseCustomPos { get; set; }
        public int LastHitTrainingLeft { get; set; }
        public int LastHitTrainingTop { get; set; }
        public bool LastHitParticlesEnabled { get; set; }
        public string LastHitParticleStyle { get; set; }
        public string LastHitParticleColorHit { get; set; }
        public string LastHitParticleColorDeny { get; set; }
        public int LastHitParticleSize { get; set; }
        public int LastHitParticleCount { get; set; }
        public string LastUpdateNotified { get; set; }
        public string BuildSource { get; set; }
        public bool OverlayShowCounters { get; set; }
        /// <summary>Умный закуп: приоритеты по врагам/темпу/золоту + локальная история покупок.</summary>
        public bool SmartBuyEnabled { get; set; }
        /// <summary>Обучение ластхита: профиль реакции и история тренировок.</summary>
        public bool LastHitLearningEnabled { get; set; }
        /// <summary>Профиль игрока: локальная статистика по матчам, персональные ориентиры и цели.</summary>
        public bool PlayerProfileEnabled { get; set; }
        /// <summary>Автообновление: скачивать и устанавливать новый релиз без клика (по умолчанию выкл).</summary>
        public bool AutoUpdateEnabled { get; set; }
        /// <summary>Interface/adviser language: "ru" (default) or "en".</summary>
        public string Language { get; set; }

        public AppSettings()
        {
            SetDefaults();
        }

        public void SetDefaults()
        {
            IntervalSeconds = 8;
            OnlyWhenDota = true;
            SoundEnabled = true;
            TrayNotifications = true;
            CooldownSeconds = 120;
            SteamAccount = "";
            OverlayEnabled = false;
            OverlayPosition = "top-right";
            VoiceEnabled = true;
            VoiceName = "auto";
            PreferredPosition = 0;
            OverlayMode = "full";
            OverlayOpacity = 86;
            OverlayScale = 100;
            OverlayShowTips = true;
            OverlayUseCustomPos = false;
            OverlayLeft = 0;
            OverlayTop = 0;
            OverlayShowBar = true;
            EnemyCooldownPanelEnabled = true;
            MinimapOverlayEnabled = true;
            EnemyManualHeroes = "";
            EnemyCooldownScale = 100;
            EnemyCooldownOpacity = 86;
            EnemyCooldownUseCustomPos = false;
            EnemyCooldownLeft = 0;
            EnemyCooldownTop = 0;
            InvokerCooldownPanelEnabled = true;
            InvokerCooldownUseCustomPos = false;
            InvokerCooldownLeft = 0;
            InvokerCooldownTop = 0;
            InvokerPanelStyle = "classic";
            InvokerComboData = "";
            InvokerComboAutoSwitcher = true;
            InvokerComboSelected = 0;
            InvokerComboScale = 100;
            InvokerComboOpacity = 90;
            InvokerComboPosition = "top-center";
            LotusControllerEnabled = true;
            LotusTurboMode = false;
            LotusControllerUseCustomPos = false;
            LotusControllerLeft = 0;
            LotusControllerTop = 0;
            RunesRoshanTrackerEnabled = true;
            RunesRoshanUseCustomPos = false;
            RunesRoshanLeft = 0;
            RunesRoshanTop = 0;
            LastHitHelperEnabled = true;
            LastHitTrainingEnabled = false;
            LastHitTrainingUseCustomPos = false;
            LastHitTrainingLeft = 0;
            LastHitTrainingTop = 0;
            LastHitParticlesEnabled = true;
            LastHitParticleStyle = "sparks";
            LastHitParticleColorHit = "green";
            LastHitParticleColorDeny = "red";
            LastHitParticleSize = 100;
            LastHitParticleCount = 12;
            LastUpdateNotified = "";
            BuildSource = "opendota";
            OverlayShowCounters = true;
            SmartBuyEnabled = true;
            LastHitLearningEnabled = true;
            PlayerProfileEnabled = true;
            AutoUpdateEnabled = false;
            Language = "ru";
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (File.Exists(AppPaths.SettingsFile))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppSettings loaded = ser.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8));
                    if (loaded != null) s = loaded;
                }
            }
            catch { }
            if (s.SteamAccount == null) s.SteamAccount = "";
            if (s.InvokerComboData == null) s.InvokerComboData = "";
            if (s.InvokerComboSelected < 0 || s.InvokerComboSelected >= InvokerComboModel.ComboCount) s.InvokerComboSelected = 0;
            if (s.InvokerComboScale < 60 || s.InvokerComboScale > 160) s.InvokerComboScale = 100;
            if (s.InvokerComboOpacity < 30 || s.InvokerComboOpacity > 100) s.InvokerComboOpacity = 90;
            if (s.InvokerComboPosition != "top-center" && s.InvokerComboPosition != "top-left" && s.InvokerComboPosition != "top-right" &&
                s.InvokerComboPosition != "bottom-center" && s.InvokerComboPosition != "custom")
                s.InvokerComboPosition = "top-center";
            if (s.InvokerCooldownUseCustomPos) s.InvokerComboPosition = "custom";
            if (!string.Equals(s.InvokerPanelStyle, "combo", StringComparison.OrdinalIgnoreCase)) s.InvokerPanelStyle = "classic";
            else s.InvokerPanelStyle = "combo";
            if (s.LastUpdateNotified == null) s.LastUpdateNotified = "";
            if (s.EnemyManualHeroes == null) s.EnemyManualHeroes = "";
            if (string.IsNullOrEmpty(s.BuildSource) || (s.BuildSource != "opendota" && s.BuildSource != "dotabuff")) s.BuildSource = "opendota";
            if (string.IsNullOrEmpty(s.VoiceName)) s.VoiceName = "auto";
            if (!string.Equals(s.Language, "en", StringComparison.OrdinalIgnoreCase)) s.Language = "ru";
            else s.Language = "en";
            if (string.IsNullOrEmpty(s.OverlayPosition) || (s.OverlayPosition != "top-right" && s.OverlayPosition != "top-left" && s.OverlayPosition != "bottom-right" && s.OverlayPosition != "bottom-left"))
                s.OverlayPosition = "top-right";
            if (s.OverlayMode != "full" && s.OverlayMode != "build") s.OverlayMode = "full";
            if (s.PreferredPosition < 0 || s.PreferredPosition > 5) s.PreferredPosition = 0;
            if (s.OverlayOpacity < 30 || s.OverlayOpacity > 100) s.OverlayOpacity = 86;
            if (s.OverlayScale < 75 || s.OverlayScale > 150) s.OverlayScale = 100;
            if (s.EnemyCooldownScale < 75 || s.EnemyCooldownScale > 150) s.EnemyCooldownScale = 100;
            if (s.EnemyCooldownOpacity < 30 || s.EnemyCooldownOpacity > 100) s.EnemyCooldownOpacity = 86;
            if (s.IntervalSeconds < 6) s.IntervalSeconds = 8;
            if (s.IntervalSeconds > 600) s.IntervalSeconds = 600;
            if (s.LastHitParticleStyle != "sparks" && s.LastHitParticleStyle != "stars" && s.LastHitParticleStyle != "ring" && s.LastHitParticleStyle != "confetti") s.LastHitParticleStyle = "sparks";
            s.LastHitParticleColorHit = LastHitParticles.NormalizeColorKey(s.LastHitParticleColorHit, "green");
            s.LastHitParticleColorDeny = LastHitParticles.NormalizeColorKey(s.LastHitParticleColorDeny, "red");
            if (s.LastHitParticleSize < 50 || s.LastHitParticleSize > 160) s.LastHitParticleSize = 100;
            if (s.LastHitParticleCount < 4 || s.LastHitParticleCount > 24) s.LastHitParticleCount = 12;
            if (s.CooldownSeconds < 10) s.CooldownSeconds = 120;
            return s;
        }

        public void Save()
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(AppPaths.SettingsFile, ser.Serialize(this), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
