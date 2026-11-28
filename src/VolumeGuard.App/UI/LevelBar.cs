using System;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using VolumeGuard.Guard;

namespace VolumeGuard.App.UI;

/// <summary>
/// 一条应用的电平条：底色轨道 + 短时平均填充 + 底部目标区间 + 瞬时电平刻线。
/// 刻度是 dBFS：-60dB（左）到 0dB（右）。
/// </summary>
public sealed class LevelBar : FrameworkElement
{
    public static readonly DependencyProperty LevelDbProperty = DependencyProperty.Register(
        nameof(LevelDb), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(-96.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AvgDbProperty = DependencyProperty.Register(
        nameof(AvgDb), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(-96.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandMinDbProperty = DependencyProperty.Register(
        nameof(BandMinDb), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(-28.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandMaxDbProperty = DependencyProperty.Register(
        nameof(BandMaxDb), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(-18.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(LevelBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ControlModeProperty = DependencyProperty.Register(
        nameof(ControlMode), typeof(AppControlMode), typeof(LevelBar),
        new FrameworkPropertyMetadata(AppControlMode.Auto, FrameworkPropertyMetadataOptions.AffectsRender));

    public AppControlMode ControlMode
    {
        get => (AppControlMode)GetValue(ControlModeProperty);
        set => SetValue(ControlModeProperty, value);
    }

    public double LevelDb
    {
        get => (double)GetValue(LevelDbProperty);
        set => SetValue(LevelDbProperty, value);
    }

    public double AvgDb
    {
        get => (double)GetValue(AvgDbProperty);
        set => SetValue(AvgDbProperty, value);
    }

    public double BandMinDb
    {
        get => (double)GetValue(BandMinDbProperty);
        set => SetValue(BandMinDbProperty, value);
    }

    public double BandMaxDb
    {
        get => (double)GetValue(BandMaxDbProperty);
        set => SetValue(BandMaxDbProperty, value);
    }

    public Brush? Accent
    {
        get => (Brush?)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    private const double FloorDb = -60;
    private const double CeilDb = 0;

    private static readonly Brush TrackBg = Frozen(Color.FromRgb(0x0A, 0x0D, 0x12));
    private static readonly Brush BandBrush = Frozen(Color.FromArgb(0xB0, 0x2D, 0xD4, 0xBF));
    private static readonly Brush LimitZoneBrush = Frozen(Color.FromArgb(0x55, 0xFB, 0xB4, 0x24));
    private static readonly Brush TickBrush = Frozen(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
    private static readonly Pen BorderPen = FrozenPen(Color.FromRgb(0x2A, 0x31, 0x40));
    private static readonly Brush FallbackAccent = Frozen(Color.FromRgb(0x4A, 0xDE, 0x80));

    public LevelBar()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 1 || h <= 1) return;

        double Map(double db)
        {
            double t = (Math.Clamp(db, FloorDb, CeilDb) - FloorDb) / (CeilDb - FloorDb);
            return t * w;
        }

        dc.DrawRoundedRectangle(TrackBg, null, new Rect(0, 0, w, h), h / 2, h / 2);

        double xa = Map(AvgDb);
        if (xa > 0.5)
        {
            var brush = Accent ?? FallbackAccent;
            double r = Math.Min(h / 2, xa / 2);
            dc.PushOpacity(0.82);
            dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, xa, h), r, r);
            dc.Pop();
        }

        // 目标区间：底部一条半透明光带。
        // 自动模式画完整区间；只压低只画上限和“超过上限”的警戒段；
        // 固定/关闭不画区间，避免让人误以为还会自动调节。
        if (ControlMode == AppControlMode.Auto)
        {
            double x1 = Map(BandMinDb), x2 = Map(BandMaxDb);
            if (x2 - x1 > 0.5)
            {
                dc.DrawRectangle(BandBrush, null, new Rect(x1, h - 3.5, x2 - x1, 3.5));
            }
        }
        else if (ControlMode == AppControlMode.LimitOnly)
        {
            double x2 = Map(BandMaxDb);
            if (x2 < w)
            {
                dc.DrawRectangle(LimitZoneBrush, null,
                    new Rect(x2, h - 3.5, w - x2, 3.5));
            }
            dc.DrawRectangle(BandBrush, null, new Rect(Math.Max(0, x2 - 1), h - 3.5, 2, 3.5));
        }

        // 瞬时电平刻线
        double xl = Map(LevelDb);
        dc.DrawRectangle(TickBrush, null, new Rect(Math.Max(0, xl - 1), 0, 2, h));

        dc.DrawRoundedRectangle(null, BorderPen,
            new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)), h / 2, h / 2);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c)
    {
        var p = new Pen(Frozen(c), 1);
        p.Freeze();
        return p;
    }
}
