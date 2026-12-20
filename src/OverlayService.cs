using System;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Сервис оверлея поверх игры: владеет окнами OverlayForm (основной оверлей) и OverlayBarForm
    /// (панель кнопок под ним), применяет настройки/позицию, синхронизирует панель с окном
    /// и транслирует события окон наружу. MainForm отвечает только за текст и настройки.
    /// </summary>
    public sealed class OverlayService : IDisposable
    {
        private OverlayForm _window;
        private OverlayBarForm _bar;

        public event Action BuyClicked;
        public event Action DoneClicked;
        public event Action MovedByUser;
        public event Action<int> ScaleStep;
        public event Action<int, int> DragBy;
        public event Action DragEnd;

        public OverlayForm Window { get { return _window; } }
        public OverlayBarForm Bar { get { return _bar; } }
        public bool HasWindow { get { return _window != null; } }
        public bool IsVisible { get { return _window != null && _window.Visible; } }
        public bool IsInteractive { get { return _window != null && _window.IsInteractive; } }
        public bool IsBarVisible { get { return _bar != null && _bar.Visible; } }
        public Point WindowLocation { get { return _window != null ? _window.Location : Point.Empty; } }

        /// <summary>Создаёт окна оверлея и панели (один раз) и подписывается на их события.</summary>
        public void EnsureCreated()
        {
            if (_window == null)
            {
                _window = new OverlayForm();
                _window.ShowInTaskbar = false;
                _window.BuyClicked += delegate { if (BuyClicked != null) { try { BuyClicked(); } catch { } } };
                _window.DoneClicked += delegate { if (DoneClicked != null) { try { DoneClicked(); } catch { } } };
                _window.MovedByUser += delegate { if (MovedByUser != null) { try { MovedByUser(); } catch { } } };
            }
            if (_bar == null)
            {
                _bar = new OverlayBarForm();
                _bar.BuyClicked += delegate { if (BuyClicked != null) { try { BuyClicked(); } catch { } } };
                _bar.ScaleStep += delegate(int delta) { if (ScaleStep != null) { try { ScaleStep(delta); } catch { } } };
                _bar.DragBy += delegate(int dx, int dy) { if (DragBy != null) { try { DragBy(dx, dy); } catch { } } };
                _bar.DragEnd += delegate { if (DragEnd != null) { try { DragEnd(); } catch { } } };
            }
        }

        /// <summary>Показать основной оверлей (если ещё скрыт) и поднять окна поверх игры.</summary>
        public void ShowWindow()
        {
            if (_window == null) return;
            if (!_window.Visible) _window.Show();
            _window.KeepOnTop();
            if (_bar != null && _bar.Visible) _bar.KeepOnTop();
        }

        public void HideWindow()
        {
            try { if (_window != null) _window.Hide(); } catch { }
            try { if (_bar != null && _bar.Visible) _bar.Hide(); } catch { }
        }

        public void KeepOnTop()
        {
            try { if (_window != null) _window.KeepOnTop(); } catch { }
            try { if (_bar != null && _bar.Visible) _bar.KeepOnTop(); } catch { }
        }

        /// <summary>Применить масштаб, прозрачность, видимые блоки, режим и позицию оверлея из настроек.</summary>
        public void ApplySettings(AppSettings s)
        {
            if (_window == null || s == null) return;
            _window.ApplySettings(s.OverlayScale / 100f, s.OverlayOpacity,
                s.OverlayShowTips, s.OverlayShowAi, s.OverlayShowScreenAi,
                s.OverlayMode == "build", s.OverlayShowCounters);
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            if (s.OverlayUseCustomPos)
            {
                int x = s.OverlayLeft;
                int y = s.OverlayTop;
                if (x < scr.Left - _window.Width + 80) x = scr.Left - _window.Width + 80;
                if (x > scr.Right - 80) x = scr.Right - 80;
                if (y < scr.Top) y = scr.Top;
                if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                _window.Location = new Point(x, y);
            }
            else
            {
                _window.SetCorner(s.OverlayPosition, scr);
            }
        }

        /// <summary>Панель кнопок под оверлеем: показывается во время матча, следует за окном и его масштабом.</summary>
        public void UpdateBarLayout(AppSettings s)
        {
            try
            {
                if (_bar == null || _window == null || s == null) return;
                bool show = _window.Visible && s.OverlayShowBar && !_window.IsInteractive;
                if (!show)
                {
                    if (_bar.Visible) _bar.Hide();
                    return;
                }
                _bar.Width = _window.Width;
                _bar.ApplyLook(s.OverlayScale / 100f, s.OverlayOpacity);
                _bar.Location = new Point(_window.Left, _window.Top + _window.Height);
                if (!_bar.Visible) _bar.Show();
                _bar.KeepOnTop();
            }
            catch { }
        }

        /// <summary>Переместить оверлей (и панель под ним) при перетаскивании за панель кнопок.</summary>
        public void MoveBy(int dx, int dy)
        {
            if (_window == null) return;
            Point np = new Point(_window.Left + dx, _window.Top + dy);
            _window.Location = np;
            if (_bar != null && _bar.Visible)
                _bar.Location = new Point(np.X, np.Y + _window.Height);
        }

        /// <summary>Сохранить текущую позицию окна как пользовательскую (без записи файла настроек).</summary>
        public void StorePosition(AppSettings s)
        {
            if (_window == null || s == null) return;
            s.OverlayUseCustomPos = true;
            s.OverlayLeft = _window.Location.X;
            s.OverlayTop = _window.Location.Y;
        }

        public void SetInteractive(bool on)
        {
            if (_window != null) _window.SetInteractive(on);
        }

        /// <summary>Держать панель кнопок привязанной к окну оверлея (вызывается на каждом обновлении).</summary>
        public void KeepAttachedOnTop()
        {
            if (_window != null) _window.KeepOnTop();
            if (_bar != null && _bar.Visible && _window != null)
            {
                Point want = new Point(_window.Left, _window.Top + _window.Height);
                if (_bar.Location != want) _bar.Location = want;
                if (_bar.Width != _window.Width) _bar.Width = _window.Width;
                _bar.KeepOnTop();
            }
        }

        public void SetContent(string title, string eventText, string stats, string next, string components,
            string tips, Color accent, string aiText, string screenAiText)
        {
            if (_window != null) _window.SetContent(title, eventText, stats, next, components, tips, accent, aiText, screenAiText);
        }

        public void SetCounters(string title, string text)
        {
            if (_window != null) _window.SetCounters(title, text);
        }

        public void SetNextIcon(string key)
        {
            if (_window != null) _window.SetNextIcon(key);
        }

        public void SetBuyText(string nextName)
        {
            if (_window != null) _window.SetBuyText(nextName);
            if (_bar != null) _bar.SetBuyText(nextName);
        }

        public void Dispose()
        {
            try { if (_bar != null) { _bar.Close(); _bar.Dispose(); } } catch { }
            _bar = null;
            try { if (_window != null) { _window.Close(); _window.Dispose(); } } catch { }
            _window = null;
        }
    }
}
