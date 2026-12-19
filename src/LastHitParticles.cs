using System;
using System.Drawing;

namespace DotaAssistant
{
    public class ParticleColorChoice
    {
        public string Key = "";
        public string Name = "";
        public Color Color;
        public override string ToString() { return Name; }
    }

    public class ParticleStyleChoice
    {
        public string Key = "";
        public string Name = "";
        public override string ToString() { return Name; }
    }

    /// <summary>Справочник стилей и цветов настраиваемых партиклов на ластхит/денай.</summary>
    public static class LastHitParticles
    {
        private static readonly ParticleStyleChoice[] Styles = new ParticleStyleChoice[]
        {
            MakeStyle("sparks", "Искры"),
            MakeStyle("stars", "Звёздочки"),
            MakeStyle("ring", "Кольцо"),
            MakeStyle("confetti", "Конфетти")
        };

        private static readonly ParticleColorChoice[] Colors = new ParticleColorChoice[]
        {
            MakeColor("green", "Зелёный", Color.FromArgb(255, 96, 232, 138)),
            MakeColor("gold", "Золотой", Color.FromArgb(255, 255, 208, 82)),
            MakeColor("cyan", "Голубой", Color.FromArgb(255, 96, 216, 255)),
            MakeColor("pink", "Розовый", Color.FromArgb(255, 255, 128, 198)),
            MakeColor("purple", "Фиолетовый", Color.FromArgb(255, 190, 130, 255)),
            MakeColor("orange", "Оранжевый", Color.FromArgb(255, 255, 160, 70)),
            MakeColor("red", "Красный", Color.FromArgb(255, 245, 96, 92)),
            MakeColor("blue", "Синий", Color.FromArgb(255, 112, 162, 255)),
            MakeColor("white", "Белый", Color.FromArgb(255, 248, 248, 255))
        };

        private static ParticleStyleChoice MakeStyle(string key, string name)
        {
            ParticleStyleChoice s = new ParticleStyleChoice();
            s.Key = key; s.Name = name; return s;
        }

        private static ParticleColorChoice MakeColor(string key, string name, Color c)
        {
            ParticleColorChoice s = new ParticleColorChoice();
            s.Key = key; s.Name = name; s.Color = c; return s;
        }

        public static ParticleStyleChoice[] StyleChoices { get { return Styles; } }
        public static ParticleColorChoice[] ColorChoices { get { return Colors; } }

        public static string NormalizeStyle(string key)
        {
            if (string.IsNullOrEmpty(key)) return "sparks";
            for (int i = 0; i < Styles.Length; i++) if (string.Equals(Styles[i].Key, key, StringComparison.OrdinalIgnoreCase)) return Styles[i].Key;
            return "sparks";
        }

        public static string NormalizeColorKey(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key)) return fallback;
            for (int i = 0; i < Colors.Length; i++) if (string.Equals(Colors[i].Key, key, StringComparison.OrdinalIgnoreCase)) return Colors[i].Key;
            return fallback;
        }

        public static Color GetColor(string key)
        {
            if (!string.IsNullOrEmpty(key))
            {
                for (int i = 0; i < Colors.Length; i++) if (string.Equals(Colors[i].Key, key, StringComparison.OrdinalIgnoreCase)) return Colors[i].Color;
            }
            return Colors[0].Color;
        }

        public static int StyleIndex(string key)
        {
            string k = NormalizeStyle(key);
            for (int i = 0; i < Styles.Length; i++) if (Styles[i].Key == k) return i;
            return 0;
        }

        public static int ColorIndex(string key)
        {
            string k = NormalizeColorKey(key, "green");
            for (int i = 0; i < Colors.Length; i++) if (Colors[i].Key == k) return i;
            return 0;
        }

        public static string ColorName(string key)
        {
            int idx = ColorIndex(key);
            return Colors[idx].Name;
        }
    }
}
