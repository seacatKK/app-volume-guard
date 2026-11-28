using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Color = System.Windows.Media.Color;

namespace VolumeGuard.App.UI;

/// <summary>把 exe 的系统图标缓存成 WPF 图像；取不到时画一个带首字母的色块。</summary>
public static class IconCache
{
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Palette =
    {
        "#3B82F6", "#8B5CF6", "#EC4899", "#F97316",
        "#22C55E", "#06B6D4", "#EAB308", "#EF4444",
    };

    public static ImageSource Get(string? path, string name)
    {
        string key = string.IsNullOrEmpty(path) ? "name:" + name : path!;
        return Cache.GetOrAdd(key, _ => Load(path, name));
    }

    private static ImageSource Load(string? path, string name)
    {
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            try
            {
                using var icon = Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon != null)
                {
                    using var bmp = icon.ToBitmap();
                    IntPtr h = bmp.GetHbitmap();
                    try
                    {
                        var src = Imaging.CreateBitmapSourceFromHBitmap(
                            h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally { DeleteObject(h); }
                }
            }
            catch
            {
                // 句柄/权限问题 → 退回首字母色块
            }
        }
        return LetterTile(name);
    }

    private static ImageSource LetterTile(string name)
    {
        const int size = 40;
        string letter = string.IsNullOrWhiteSpace(name)
            ? "?"
            : name.Trim()[..1].ToUpperInvariant();

        int hash = 0;
        foreach (char c in name) hash = (hash * 31 + c) & 0x7FFFFFFF;
        var color = (Color)ColorConverter.ConvertFromString(Palette[hash % Palette.Length]);

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null,
                new Rect(0, 0, size, size), 11, 11);
            var text = new FormattedText(letter, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                20, Brushes.White, 1.0);
            dc.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
