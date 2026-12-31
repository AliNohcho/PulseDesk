using System;
using System.Windows;
using System.Windows.Media;

namespace PulseDesk.Controls
{
    // Lightweight zero-allocation ring-buffer sparkline rendered directly in OnRender
    public class SparklineControl : FrameworkElement
    {
        private const int MaxSamples = 45;
        private readonly double[] _ring = new double[MaxSamples];
        private int _head;
        private int _count;

        private Pen _strokePen;
        private Brush _fillBrush;

        public static readonly DependencyProperty AccentColorProperty =
            DependencyProperty.Register("AccentColor", typeof(Color), typeof(SparklineControl),
                new PropertyMetadata(Color.FromRgb(56, 189, 248), OnAppearanceChanged));

        public static readonly DependencyProperty MaxScaleProperty =
            DependencyProperty.Register("MaxScale", typeof(double), typeof(SparklineControl),
                new PropertyMetadata(100.0));

        public static readonly DependencyProperty AutoScaleProperty =
            DependencyProperty.Register("AutoScale", typeof(bool), typeof(SparklineControl),
                new PropertyMetadata(false));

        public Color AccentColor
        {
            get { return (Color)GetValue(AccentColorProperty); }
            set { SetValue(AccentColorProperty, value); }
        }

        public double MaxScale
        {
            get { return (double)GetValue(MaxScaleProperty); }
            set { SetValue(MaxScaleProperty, value); }
        }

        public bool AutoScale
        {
            get { return (bool)GetValue(AutoScaleProperty); }
            set { SetValue(AutoScaleProperty, value); }
        }

        public SparklineControl()
        {
            ClipToBounds = true;
            IsHitTestVisible = false;
            UpdateBrushes();
        }

        private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var ctrl = d as SparklineControl;
            if (ctrl != null)
            {
                ctrl.UpdateBrushes();
                ctrl.InvalidateVisual();
            }
        }

        private void UpdateBrushes()
        {
            Color c = AccentColor;
            var strokeBrush = new SolidColorBrush(c);
            strokeBrush.Freeze();
            _strokePen = new Pen(strokeBrush, 1.5);
            _strokePen.LineJoin = PenLineJoin.Round;
            _strokePen.StartLineCap = PenLineCap.Round;
            _strokePen.EndLineCap = PenLineCap.Round;
            _strokePen.Freeze();

            var grad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(80, c.R, c.G, c.B), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(6, c.R, c.G, c.B), 1.0));
            grad.Freeze();
            _fillBrush = grad;
        }

        public void AddSample(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
                value = 0;

            _ring[_head] = value;
            _head = (_head + 1) % MaxSamples;
            if (_count < MaxSamples)
                _count++;

            if (IsVisible)
                InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 2 || h <= 2 || _count < 2)
                return;

            double maxVal = MaxScale;
            int start = (_head - _count + MaxSamples) % MaxSamples;

            if (AutoScale)
            {
                maxVal = 1.0;
                for (int i = 0; i < _count; i++)
                {
                    double v = _ring[(start + i) % MaxSamples];
                    if (v > maxVal) maxVal = v;
                }
                maxVal *= 1.15;
            }
            if (maxVal <= 0) maxVal = 100.0;

            double stepX = w / (MaxSamples - 1);
            int offset = MaxSamples - _count;

            var lineGeo = new StreamGeometry();
            var areaGeo = new StreamGeometry();

            double firstX = offset * stepX;
            double lastX = firstX;

            using (var lc = lineGeo.Open())
            using (var ac = areaGeo.Open())
            {
                for (int i = 0; i < _count; i++)
                {
                    double v = _ring[(start + i) % MaxSamples];
                    double x = (offset + i) * stepX;
                    double ratio = v / maxVal;
                    if (ratio > 1.0) ratio = 1.0;
                    if (ratio < 0.0) ratio = 0.0;
                    double y = h - 2.0 - (ratio * (h - 4.0));

                    var pt = new Point(x, y);
                    if (i == 0)
                    {
                        lc.BeginFigure(pt, false, false);
                        ac.BeginFigure(new Point(x, h), true, true);
                        ac.LineTo(pt, false, false);
                    }
                    else
                    {
                        lc.LineTo(pt, true, true);
                        ac.LineTo(pt, false, true);
                    }
                    lastX = x;
                }
                ac.LineTo(new Point(lastX, h), false, false);
            }

            lineGeo.Freeze();
            areaGeo.Freeze();
            dc.DrawGeometry(_fillBrush, null, areaGeo);
            dc.DrawGeometry(null, _strokePen, lineGeo);
        }
    }
}
