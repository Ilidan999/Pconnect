using System;
using System.Windows;
using System.Windows.Media;

namespace Pconnect;

static class Appearance
{
    internal static void Apply(Window window, string name, bool connected = false, bool recovery = false)
    {
        var colors = name switch
        {
            "blue" => ("#3263D9", "#63BBFF", "#3054D9"),
            "rose" => ("#B53F82", "#FF99CC", "#B93D88"),
            _ => ("#7049DA", "#B298FF", "#6F43E4")
        };
        var resources = window.Resources;
        resources["AccentBrush"] = Ui.MakeBrush(colors.Item1);
        resources["AccentText"] = Ui.MakeBrush(colors.Item2);
        resources["AccentTint"] = Ui.MakeBrush("#32" + colors.Item2[1..]);
        var top = connected ? "#73F8D2" : recovery ? "#FFDA92" : colors.Item2;
        var bottom = connected ? "#25B895" : recovery ? "#F09F48" : colors.Item3;
        resources["PowerColor"] = Ui.MakeBrush(top);
        resources["PowerInk"] = Ui.MakeBrush(connected ? "#07372E" : recovery ? "#4C2B0D" : "#FFFFFF");
        resources["PowerFill"] = new LinearGradientBrush(Ui.MakeBrush(top).Color, Ui.MakeBrush(bottom).Color, 72);
        resources["PowerEdge"] = Ui.MakeBrush("#77" + top[1..]);
    }

    internal static void FitToScreen(Window window)
    {
        window.MaxWidth = SystemParameters.WorkArea.Width;
        window.MaxHeight = SystemParameters.WorkArea.Height;
        window.Loaded += (_, _) => KeepVisible(window);
        window.SizeChanged += (_, _) => KeepVisible(window);
        window.DpiChanged += (_, _) => window.Dispatcher.InvokeAsync(() => KeepVisible(window));
    }

    static void KeepVisible(Window window)
    {
        if (!window.IsVisible || PresentationSource.FromVisual(window)?.CompositionTarget == null) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        window.MaxWidth = area.Width / dpi.DpiScaleX;
        window.MaxHeight = area.Height / dpi.DpiScaleY;
        var origin = window.PointToScreen(new Point());
        var x = Math.Clamp(origin.X, area.Left, Math.Max(area.Left, area.Right - window.ActualWidth * dpi.DpiScaleX));
        var y = Math.Clamp(origin.Y, area.Top, Math.Max(area.Top, area.Bottom - window.ActualHeight * dpi.DpiScaleY));
        if (Math.Abs(x - origin.X) > .5) window.Left += (x - origin.X) / dpi.DpiScaleX;
        if (Math.Abs(y - origin.Y) > .5) window.Top += (y - origin.Y) / dpi.DpiScaleY;
    }
}

// The curves are drawn once per size or palette change. Only the power control animates.
public sealed class ConnectionArt : FrameworkElement
{
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(SolidColorBrush), typeof(ConnectionArt),
        new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));

    public SolidColorBrush Tint
    {
        get => (SolidColorBrush)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w == 0 || h == 0) return;
        var color = (Tint ?? Brushes.MediumPurple).Color;
        Color Tone(byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
        var center = new Point(w / 2, h / 2);
        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new GradientStop(Tone(158), 0.1));
        glow.GradientStops.Add(new GradientStop(Tone(52), 0.48));
        glow.GradientStops.Add(new GradientStop(Tone(0), 1));
        dc.DrawEllipse(glow, null, center, 192, h / 2);

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        for (int i = 0; i < 32; i++)
        {
            double t = i / 31.0;
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                path.BeginFigure(new Point(-4, h * (.34 + .4 * t)), false, false);
                path.BezierTo(new Point(.15 * w, h * (.86 - .2 * t)),
                    new Point(.23 * w, h * (.04 + .52 * t)), new Point(.5 * w, h * .53), true, false);
                path.BezierTo(new Point(.73 * w, h * (.91 - .31 * t)),
                    new Point(.77 * w, h * (.15 + .45 * t)), new Point(w + 4, h * (.56 - .23 * t)), true, false);
            }
            var line = new LinearGradientBrush(Tone((byte)(30 + 70 * (1 - t))), Tone((byte)(32 + 60 * t)), 0);
            dc.DrawGeometry(null, new Pen(line, .8), curve);
        }
        foreach (double radius in new[] { 83d, 94d })
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Tone(radius == 83 ? (byte)82 : (byte)36)), 1), center, radius, radius);
        for (int i = 0; i < 72; i++)
        {
            double a = i * Math.PI / 36;
            var tick = new Vector(Math.Cos(a), Math.Sin(a));
            dc.DrawLine(new Pen(new SolidColorBrush(Tone(i % 6 == 0 ? (byte)145 : (byte)55)), 1),
                center + tick * 87, center + tick * (i % 6 == 0 ? 91 : 89));
        }
        dc.Pop();
    }
}
