using System;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace MusicDock.Views
{
    /// <summary>
    /// Слайдер: клик в любое место шкалы мгновенно ставит ползунок под курсор,
    /// и его сразу можно вести дальше, не отпуская кнопку.
    /// </summary>
    public sealed class ClickSlider : Slider
    {
        bool _drag;

        public bool IsDragging => _drag;
        /// <summary>Колесо мыши меняет значение (по 2% диапазона).</summary>
        public bool WheelEnabled { get; set; }
        /// <summary>Пользователь закончил менять значение (отпустил кнопку / колесо).</summary>
        public event Action<double> Committed;

        Track GetTrack() => Template?.FindName("PART_Track", this) as Track;

        double ValueAt(MouseEventArgs e)
        {
            var t = GetTrack();
            if (t == null || t.ActualWidth <= 0) return Value;
            double v = t.ValueFromPoint(e.GetPosition(t));
            return Math.Max(Minimum, Math.Min(Maximum, v));
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (!IsEnabled || GetTrack() == null) { base.OnPreviewMouseLeftButtonDown(e); return; }
            _drag = true;
            CaptureMouse();
            Value = ValueAt(e);
            e.Handled = true;
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            if (_drag) { Value = ValueAt(e); e.Handled = true; return; }
            base.OnPreviewMouseMove(e);
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_drag)
            {
                _drag = false;
                Value = ValueAt(e);
                ReleaseMouseCapture();
                Committed?.Invoke(Value);
                e.Handled = true;
                return;
            }
            base.OnPreviewMouseLeftButtonUp(e);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (_drag) { _drag = false; Committed?.Invoke(Value); }
            base.OnLostMouseCapture(e);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (!WheelEnabled || !IsEnabled) { base.OnMouseWheel(e); return; }
            double step = (Maximum - Minimum) * 0.02;
            Value = Math.Max(Minimum, Math.Min(Maximum, Value + Math.Sign(e.Delta) * step));
            Committed?.Invoke(Value);
            e.Handled = true;
        }
    }
}
