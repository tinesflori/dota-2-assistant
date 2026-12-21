using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DotaAssistant
{
    /// <summary>Одна полоска здоровья крипа, найденная на скриншоте (координаты экрана).</summary>
    public class CreepBarInfo
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public double Fill;      // 0..1 — доля заполненной полоски
        public bool IsAlly;      // зелёная полоска (союзный крип) или красная (вражеский)
        public int CreepType;    // LastHitVision.CreepMelee / CreepRanged / CreepSiege
        public int FilledPixels;
        public int InnerWidth;
    }

    public class LastHitStarInfo
    {
        public int X;            // центр звезды по X (координата экрана)
        public int Y;            // центр звезды по Y
        public bool Green;       // true = бить/денаить, false = ждать
        public bool IsAlly;
        public double EstimatedHp;
        public double Fill;
        public int CreepType;    // LastHitVision.CreepMelee / CreepRanged / CreepSiege
    }

    /// <summary>
    /// Распознавание полосок здоровья лайновых крипов и расчёт подсказки «бить / ждать».
    /// Работает только по пикселям экрана (без чтения памяти игры).
    /// </summary>
    public static class LastHitVision
    {
        public const int CreepMelee = 0;
        public const int CreepRanged = 1;
        public const int CreepSiege = 2;
        /// <summary>Самый жирный лайновый крип — осадный (935 HP; melee к 225-й минуте 550+30×12=910).</summary>
        public const double MaxLaneCreepHealth = 935.0;
        /// <summary>Коэффициент формулы брони Dota 2 (с 7.27): 1 - (0.06×A)/(1+0.06×|A|).</summary>
        public const double ArmorFactor = 0.06;
        /// <summary>Reinforced (осадный крип): входящий урон от атак героя снижен на 50%.</summary>
        public const double ReinforcedHeroAttackFactor = 0.5;

        private static bool IsDark(int r, int g, int b)
        {
            return r < 62 && g < 62 && b < 62;
        }

        private static bool IsRedFill(int r, int g, int b)
        {
            return r > 65 && r > g + 18 && r > b + 20;
        }

        private static bool IsGreenFill(int r, int g, int b)
        {
            return g > 70 && g > r + 15 && g > b + 10;
        }

        private static bool IsBorderDark(int r, int g, int b)
        {
            return r < 62 && g < 62 && b < 62;
        }

        /// <summary>Яркая розово-красная рамка выбранной цели (подсветка атаки/наведения в Dota 2).</summary>
        private static bool IsHighlightBorder(int r, int g, int b)
        {
            return r >= 125 && r - g >= 45 && b > g + 5 && r - b >= 10;
        }

        private static bool IsBarBorder(int r, int g, int b)
        {
            return IsBorderDark(r, g, b) || IsHighlightBorder(r, g, b);
        }

        /// <summary>
        /// Найти полоски здоровья лайновых крипов на изображении. region — снимок части экрана,
        /// offsetX/offsetY — его положение на экране, fullScreenHeight — высота всего экрана (для масштаба HUD).
        /// </summary>
        public static List<CreepBarInfo> Detect(Bitmap region, int offsetX, int offsetY, int fullScreenHeight)
        {
            byte[] buffer = null;
            return Detect(region, offsetX, offsetY, fullScreenHeight, ref buffer);
        }

        /// <summary>
        /// То же, но с переиспользуемым буфером пикселей (reusableBuffer), чтобы не создавать
        /// 4–5 МБ мусора на каждый кадр (~6 раз в секунду).
        /// </summary>
        public static List<CreepBarInfo> Detect(Bitmap region, int offsetX, int offsetY, int fullScreenHeight, ref byte[] reusableBuffer)
        {
            List<CreepBarInfo> result = new List<CreepBarInfo>();
            if (region == null || region.Width < 30 || region.Height < 20) return result;
            int W = region.Width, H = region.Height;
            if (fullScreenHeight < 200) fullScreenHeight = 1080;
            double scale = fullScreenHeight / 1080.0;
            if (scale < 0.4) scale = 0.4;
            if (scale > 4.0) scale = 4.0;

            int expectedW = (int)Math.Round(80.0 * scale);
            int minW = Math.Max(30, (int)Math.Round(expectedW * 0.82));
            int maxW = Math.Max(minW + 2, (int)Math.Round(expectedW * 1.18));
            int minH = Math.Max(4, (int)Math.Round(5.0 * scale));
            int maxH = Math.Max(minH + 1, (int)Math.Round(12.0 * scale));

            BitmapData bd = null;
            byte[] data = null;
            int absStride = 0;
            bool invertRows = false;
            try
            {
                bd = region.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                absStride = Math.Abs(bd.Stride);
                invertRows = bd.Stride < 0;
                int needed = absStride * H;
                data = reusableBuffer;
                if (data == null || data.Length < needed)
                {
                    data = new byte[needed];
                    reusableBuffer = data;
                }
                Marshal.Copy(bd.Scan0, data, 0, needed);
            }
            catch { return result; }
            finally { if (bd != null) { try { region.UnlockBits(bd); } catch { } } }
            if (data == null) return result;

            for (int y = 1; y + minH < H; y++)
            {
                int row = (invertRows ? (H - 1 - y) : y) * absStride;
                int x = 1;
                while (x < W - 1)
                {
                    int p = row + x * 3;
                    if (!IsBarBorder(data[p + 2], data[p + 1], data[p])) { x++; continue; }
                    int x0 = x;
                    int hiTop = 0;
                    while (x < W - 1)
                    {
                        int pp = row + x * 3;
                        int bp = data[pp], gp = data[pp + 1], rp = data[pp + 2];
                        if (!IsBarBorder(rp, gp, bp)) break;
                        if (IsHighlightBorder(rp, gp, bp)) hiTop++;
                        x++;
                    }
                    int runW = x - x0;
                    if (runW < minW || runW > maxW) continue;
                    bool highlightTop = hiTop >= runW / 2;

                    // Ищем нижнюю рамку полоски: тёмную для обычной полоски или подсвеченную
                    // (розово-красную) для выбранной цели. Внутри подсвеченной полоски пустое
                    // место тёмное, поэтому для highlightTop нижнюю рамку ищем только по цвету подсветки.
                    int bottomDy = -1;
                    int maxDy = Math.Min(maxH, H - 1 - y);
                    for (int dy = minH; dy <= maxDy; dy++)
                    {
                        int brow = (invertRows ? (H - 1 - (y + dy)) : (y + dy)) * absStride;
                        int bottomMatch = 0;
                        for (int xx = x0; xx < x0 + runW; xx++)
                        {
                            int q = brow + xx * 3;
                            int qb = data[q], qg = data[q + 1], qr = data[q + 2];
                            if (highlightTop ? IsHighlightBorder(qr, qg, qb) : IsBorderDark(qr, qg, qb)) bottomMatch++;
                        }
                        if (bottomMatch >= runW * 0.70) { bottomDy = dy; break; }
                    }
                    if (bottomDy < 0) continue;

                    int innerW = runW - 2;
                    if (innerW < 10) continue;
                    // Заполнение читаем по всем внутренним строкам и берём лучшую: на 1–2 px
                    // полоска может быть подсвечена/сжата по высоте, и одна средняя строка врёт.
                    int bestRed = 0, bestGreen = 0, fillCount = 0;
                    for (int yy = y + 1; yy < y + bottomDy; yy++)
                    {
                        int mrow = (invertRows ? (H - 1 - yy) : yy) * absStride;
                        int red = 0, green = 0, other = 0, hiEdge = 0;
                        for (int xx = x0 + 1; xx < x0 + runW - 1; xx++)
                        {
                            int q = mrow + xx * 3;
                            int b = data[q], g = data[q + 1], r = data[q + 2];
                            if (IsHighlightBorder(r, g, b)) { hiEdge++; continue; } // рамка подсветки — не HP
                            if (IsDark(r, g, b)) { }
                            else if (IsRedFill(r, g, b)) red++;
                            else if (IsGreenFill(r, g, b)) green++;
                            else other++;
                        }
                        if (hiEdge > innerW * 0.35) continue; // верхняя/нижняя строка рамки
                        if (other > innerW * 0.15) continue;
                        int fc = Math.Max(red, green);
                        if (fc > fillCount) { fillCount = fc; bestRed = red; bestGreen = green; }
                    }
                    if (fillCount < 1) continue;
                    bool isAlly = bestGreen > bestRed;
                    double fill = Math.Min(1.0, fillCount / (double)innerW);

                    // Отбрасываем случайные тёмные полосы: в строке над полоской не должно быть
                    // сплошной такой же тёмной линии (рамка HUD/окна), а фон вокруг — не часть полоски.
                    if (y > 0)
                    {
                        int arow = (invertRows ? (H - 1 - (y - 1)) : (y - 1)) * absStride;
                        int darkAbove = 0;
                        for (int xx = x0 + 1; xx < x0 + runW - 1; xx++)
                        {
                            int q = arow + xx * 3;
                            if (IsBorderDark(data[q + 2], data[q + 1], data[q])) darkAbove++;
                        }
                        if (darkAbove > innerW * 0.7) continue;
                    }

                    // Уже нашли такую же/вложенную полоску (например, подсвеченную рамку и её тёмное нутро)?
                    int bx = offsetX + x0, by = offsetY + y;
                    int bh = bottomDy + 2;
                    bool dup = false;
                    for (int i = 0; i < result.Count; i++)
                    {
                        CreepBarInfo e = result[i];
                        int ix1 = Math.Max(bx, e.X), iy1 = Math.Max(by, e.Y);
                        int ix2 = Math.Min(bx + runW, e.X + e.Width), iy2 = Math.Min(by + bh, e.Y + e.Height);
                        if (ix2 <= ix1 || iy2 <= iy1) continue;
                        long inter = (long)(ix2 - ix1) * (iy2 - iy1);
                        long minArea = Math.Min((long)runW * bh, (long)e.Width * e.Height);
                        if (inter * 2 >= minArea) { dup = true; break; }
                    }
                    if (dup) continue;

                    CreepBarInfo bar = new CreepBarInfo();
                    bar.X = offsetX + x0;
                    bar.Y = offsetY + y;
                    bar.Width = runW;
                    bar.Height = bottomDy + 2;
                    bar.Fill = fill;
                    bar.IsAlly = isAlly;
                    bar.FilledPixels = fillCount;
                    bar.InnerWidth = innerW;
                    bar.CreepType = ClassifyCreepType(data, absStride, invertRows, W, H, x0, y + bottomDy + 4, runW, scale);
                    result.Add(bar);
                }
            }
            result.Sort(delegate(CreepBarInfo a, CreepBarInfo b)
            {
                int c = a.Y.CompareTo(b.Y);
                return c != 0 ? c : a.X.CompareTo(b.X);
            });
            return result;
        }

        /// <summary>
        /// Тип крипа по модели под полоской: ranged отличается фиолетовым посохом/мантией,
        /// siege — крупной повозкой (много оранжево-коричневых и зелёных пикселей).
        /// Если не уверены — считаем обычным melee/flagbearer (550 HP).
        /// </summary>
        private static int ClassifyCreepType(byte[] data, int stride, bool invertRows, int W, int H,
            int barX, int belowBarY, int barW, double scale)
        {
            int cx = barX + barW / 2;
            int pw = Math.Max(50, (int)Math.Round(barW * 1.125));
            int ph = Math.Max(55, (int)Math.Round(88.0 * scale));
            int rx = cx - pw / 2;
            int ry = belowBarY;
            int purple = 0, orange = 0, green = 0, total = 0;
            for (int y = ry; y < ry + ph; y++)
            {
                if (y < 0 || y >= H) continue;
                int row = (invertRows ? (H - 1 - y) : y) * stride;
                for (int x = rx; x < rx + pw; x++)
                {
                    if (x < 0 || x >= W) continue;
                    int p = row + x * 3;
                    int b = data[p], g = data[p + 1], r = data[p + 2];
                    total++;
                    if (b > 100 && r > 70 && b > g + 35 && r > g - 15) purple++;
                    if (r > g + 50 && g > b + 15 && r > 120) orange++;
                    if (g > r + 20 && g > b + 20 && g > 95) green++;
                }
            }
            if (total < 100) return CreepMelee;
            double a = total;
            if (purple >= a * 0.035) return CreepRanged;
            if (orange >= a * 0.20 && green >= a * 0.0026) return CreepSiege;
            return CreepMelee;
        }

        /// <summary>База лайнового крипа (Liquipedia, 7.42): melee/flagbearer — 2 брони, ranged/siege — 0.</summary>
        public static double BaseArmor(int creepType)
        {
            return creepType == CreepRanged || creepType == CreepSiege ? 0.0 : 2.0;
        }

        /// <summary>
        /// Ауры брони от своих активных предметов (слоты инвентаря, не рюкзак/тайник).
        /// 7.42: Assault Cuirass даёт союзникам +5 и врагам -5; Ristul's Devotion/Crimson Guard +2,
        /// Vladmir's Offering/Buckler +1; Assault не стакается с Buckler-семейством — берём максимум.
        /// Вражеские ауры и способности героев по GSI не видны и здесь не учитываются.
        /// </summary>
        public static void OwnItemArmorAuras(IEnumerable<string> activeItemKeys, out double allyArmorBonus, out double enemyArmorBonus)
        {
            allyArmorBonus = 0.0;
            enemyArmorBonus = 0.0;
            if (activeItemKeys == null) return;
            double assault = 0.0, defense = 0.0;
            foreach (string raw in activeItemKeys)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string k = raw.ToLowerInvariant();
                if (k.StartsWith("item_")) k = k.Substring(5);
                if (k == "assault") assault = 5.0;
                else if (k == "ristuls_devotion" || k == "crimson_guard") defense = Math.Max(defense, 2.0);
                else if (k == "vladmir" || k == "buckler") defense = Math.Max(defense, 1.0);
            }
            allyArmorBonus = Math.Max(assault, defense);
            enemyArmorBonus = -assault;
        }

        /// <summary>Множитель физического урона по броне: 1 - (0.06×armor)/(1+0.06×|armor|).</summary>
        public static double ArmorDamageMultiplier(double armor)
        {
            return 1.0 - (ArmorFactor * armor) / (1.0 + ArmorFactor * Math.Abs(armor));
        }

        /// <summary>
        /// Множитель урона атаки героя по крипу: броня типа (+ аура) + Reinforced у осадного
        /// (герой бьёт осадного вдвое слабее, затем действует броня).
        /// </summary>
        public static double HeroAttackMultiplier(int creepType, double armorBonus = 0.0)
        {
            double mult = ArmorDamageMultiplier(BaseArmor(creepType) + armorBonus);
            if (creepType == CreepSiege) mult *= ReinforcedHeroAttackFactor;
            return mult;
        }

        /// <summary>Фактический урон атаки героя по крипу после брони (с учётом ауры) и Reinforced.</summary>
        public static double EffectiveHeroDamage(double heroDamage, int creepType, double armorBonus = 0.0)
        {
            if (heroDamage <= 0) return 0.0;
            return heroDamage * HeroAttackMultiplier(creepType, armorBonus);
        }

        public static double EffectiveHeroDamage(int heroDamage, int creepType, double armorBonus = 0.0)
        {
            return EffectiveHeroDamage((double)heroDamage, creepType, armorBonus);
        }

        /// <summary>Оценка максимального HP лайнового крипа с учётом времени игры (обычные крипы, без super/mega).</summary>
        public static double MaxHealth(CreepBarInfo bar, int clockSeconds)
        {
            return MaxHealth(bar == null ? CreepMelee : bar.CreepType, clockSeconds);
        }

        public static double MaxHealth(int creepType, int clockSeconds)
        {
            int tier = clockSeconds > 0 ? Math.Min(30, clockSeconds / 450) : 0; // апгрейд каждые 7:30
            if (creepType == CreepRanged) return 300 + 12 * tier;
            if (creepType == CreepSiege) return 935;
            return 550 + 12 * tier; // melee / flagbearer (у flagbearer апгрейда нет, но разница мала)
        }

        /// <summary>Стоит ли бить крипа прямо сейчас (зелёная звезда) или ждать (красная).</summary>
        public static bool ShouldHit(CreepBarInfo bar, int heroDamage, int clockSeconds)
        {
            return ShouldHit(bar, heroDamage, clockSeconds, 0.0);
        }

        /// <summary>
        /// То же, но с запасом HP сверх урона (bonusHp): обучение ластхита под реакцию игрока
        /// открывает окно «бить» чуть раньше, пока HP крипа ещё на чуть-чуть выше урона героя.
        /// </summary>
        public static bool ShouldHit(CreepBarInfo bar, int heroDamage, int clockSeconds, double bonusHp, double armorBonus = 0.0)
        {
            if (bar == null) return false;
            return ShouldHit(bar.IsAlly, bar.Fill, bar.CreepType, heroDamage, clockSeconds, bonusHp, armorBonus);
        }

        public static bool ShouldHit(bool isAlly, double fill, int creepType, int heroDamage, int clockSeconds, double bonusHp, double armorBonus = 0.0)
        {
            if (heroDamage <= 0) return false;
            double maxHp = MaxHealth(creepType, clockSeconds);
            double estimatedHp = fill * maxHp;
            // Урон героя после брони крипа (с аурой) и Reinforced у осадного; запас обучения масштабируется так же.
            double effective = EffectiveHeroDamage(heroDamage + Math.Max(0.0, bonusHp), creepType, armorBonus);
            if (estimatedHp > effective + 0.5) return false;
            if (isAlly)
            {
                // Союзного крипа можно заденить только когда у него меньше половины здоровья.
                if (fill > 0.503) return false;
            }
            return true;
        }

        /// <summary>
        /// Крип гарантированно добивается, даже если классификатор ошибся и это melee (2 брони),
        /// либо если это заявленный candidateType (ranged/siege). Учитывает броню (с бонусом ауры) и Reinforced.
        /// </summary>
        public static bool GuaranteedLethal(double fill, bool isAlly, int heroDamage, int clockSeconds, double bonusHp, int candidateType, double armorBonus = 0.0)
        {
            if (heroDamage <= 0) return false;
            if (isAlly && fill > 0.503) return false;
            double raw = heroDamage + Math.Max(0.0, bonusHp);
            if (!IsFillLethalForType(fill, raw, clockSeconds, CreepMelee, armorBonus)) return false;
            if (candidateType != CreepMelee && !IsFillLethalForType(fill, raw, clockSeconds, candidateType, armorBonus)) return false;
            return true;
        }

        private static bool IsFillLethalForType(double fill, double rawDamage, int clockSeconds, int creepType, double armorBonus)
        {
            double estimatedHp = fill * MaxHealth(creepType, clockSeconds);
            double effective = EffectiveHeroDamage(rawDamage, creepType, armorBonus);
            return estimatedHp <= effective + 0.5;
        }

        /// <summary>Порог HP для гистерезиса: 112% фактического урона + 8 HP + запас обучения (после брони/ауры).</summary>
        public static double HysteresisLimit(int heroDamage, double bonusHp, int creepType, double armorBonus = 0.0)
        {
            double effDamage = EffectiveHeroDamage(heroDamage, creepType, armorBonus);
            double effBonus = bonusHp > 0 ? EffectiveHeroDamage(bonusHp, creepType, armorBonus) : 0.0;
            return effDamage * 1.12 + 8.0 + effBonus;
        }

        public static double EstimateHp(CreepBarInfo bar, int clockSeconds)
        {
            if (bar == null) return 0;
            return bar.Fill * MaxHealth(bar, clockSeconds);
        }
    }
}
