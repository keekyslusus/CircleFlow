using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GdiBitmap = System.Drawing.Bitmap;
using GdiGraphics = System.Drawing.Graphics;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GdiRectangle = System.Drawing.Rectangle;

namespace CircleToSearch.Capture;

internal static class VisibleImage
{
    internal static BitmapSource Crop(BitmapSource source, GdiRectangle bounds)
    {
        var crop = new CroppedBitmap(source, new Int32Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        crop.Freeze();
        return crop;
    }

    internal static BitmapSource ResizeBicubic(BitmapSource source, int width, int height)
    {
        if (source.PixelWidth == width && source.PixelHeight == height) return source;
        var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var sourceStride = checked(bgra.PixelWidth * 4);
        var sourceBuffer = new byte[checked(sourceStride * bgra.PixelHeight)];
        bgra.CopyPixels(sourceBuffer, sourceStride, 0);

        using var input = new GdiBitmap(bgra.PixelWidth, bgra.PixelHeight, GdiPixelFormat.Format32bppArgb);
        CopyToBitmap(sourceBuffer, sourceStride, input);

        using var resized = new GdiBitmap(width, height, GdiPixelFormat.Format32bppArgb);
        using (var graphics = GdiGraphics.FromImage(resized))
        using (var attributes = new ImageAttributes())
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            // Clamping edge sampling prevents a dark 1px border when a region is pasted back onto the screen.
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(
                input,
                new GdiRectangle(0, 0, width, height),
                0,
                0,
                input.Width,
                input.Height,
                System.Drawing.GraphicsUnit.Pixel,
                attributes);
        }

        var outputStride = checked(width * 4);
        var outputBuffer = new byte[checked(outputStride * height)];
        CopyFromBitmap(resized, outputBuffer, outputStride);
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, outputBuffer, outputStride);
        result.Freeze();
        return result;
    }

    internal static BitmapSource ReplaceRegion(BitmapSource source, BitmapSource replacement, GdiRectangle bounds)
    {
        var scaled = ResizeBicubic(replacement, bounds.Width, bounds.Height);
        var pixels = scaled.Format == PixelFormats.Bgra32 ? scaled : new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        var stride = checked(bounds.Width * 4);
        var buffer = new byte[checked(stride * bounds.Height)];
        pixels.CopyPixels(buffer, stride, 0);
        var output = new WriteableBitmap(new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0));
        output.WritePixels(new Int32Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height), buffer, stride, 0);
        output.Freeze();
        return output;
    }

    private static void CopyToBitmap(byte[] buffer, int stride, GdiBitmap target)
    {
        var locked = target.LockBits(new GdiRectangle(0, 0, target.Width, target.Height), ImageLockMode.WriteOnly, GdiPixelFormat.Format32bppArgb);
        try
        {
            if (locked.Stride == stride)
            {
                Marshal.Copy(buffer, 0, locked.Scan0, buffer.Length);
                return;
            }
            for (var y = 0; y < target.Height; y++)
                Marshal.Copy(buffer, y * stride, IntPtr.Add(locked.Scan0, y * locked.Stride), stride);
        }
        finally { target.UnlockBits(locked); }
    }

    private static void CopyFromBitmap(GdiBitmap source, byte[] buffer, int stride)
    {
        var locked = source.LockBits(new GdiRectangle(0, 0, source.Width, source.Height), ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
        try
        {
            if (locked.Stride == stride)
            {
                Marshal.Copy(locked.Scan0, buffer, 0, buffer.Length);
                return;
            }
            for (var y = 0; y < source.Height; y++)
                Marshal.Copy(IntPtr.Add(locked.Scan0, y * locked.Stride), buffer, y * stride, stride);
        }
        finally { source.UnlockBits(locked); }
    }

    internal static SelectionOutcome CreateSelection(BitmapSource source, GdiRectangle bounds) =>
        CreateSelection(Crop(source, bounds));

    internal static SelectionOutcome CreateSelection(BitmapSource image)
    {
        var encoder = new BmpBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var decoded = new System.Drawing.Bitmap(stream);
        return new SelectionOutcome(new GdiRectangle(0, 0, image.PixelWidth, image.PixelHeight),
            new System.Drawing.Bitmap(decoded));
    }
}
