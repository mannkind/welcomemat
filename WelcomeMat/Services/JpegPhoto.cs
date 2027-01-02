using System;
using System.IO;
using SkiaSharp;

namespace WelcomeMat.Services;

/// <summary>
/// An class representing a way to decode an untrusted photo and write a clean JPEG.
/// </summary>
public static class JpegPhoto
{
    /// <summary>
    /// The most pixels to decode, because a small file can claim to be enormous.
    /// </summary>
    private const long MAX_PIXELS = 100_000_000;

    /// <summary>
    /// Re-encode a photo upright and no larger than the limit, without its metadata;
    /// false when the source does not decode as a JPEG.
    /// </summary>
    /// <param name="source"></param>
    /// <param name="destination"></param>
    /// <param name="maxDimension"></param>
    /// <param name="quality"></param>
    /// <returns></returns>
    public static bool TryReencode(string source, string destination, int maxDimension, int quality)
    {
        using var codec = SKCodec.Create(source);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg)
        {
            return false;
        }

        if ((long)codec.Info.Width * codec.Info.Height > MAX_PIXELS)
        {
            return false;
        }

        var photo = new SKBitmap(new SKImageInfo(
            codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb()));
        try
        {
            if (codec.GetPixels(photo.Info, photo.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                return false;
            }

            photo = Shrink(photo, maxDimension);
            photo = Orient(photo, codec.EncodedOrigin);
            Save(photo, destination, quality);
            return true;
        }
        finally
        {
            photo.Dispose();
        }
    }

    /// <summary>
    /// Write a bitmap as a JPEG.
    /// </summary>
    /// <param name="bitmap"></param>
    /// <param name="destination"></param>
    /// <param name="quality"></param>
    public static void Save(SKBitmap bitmap, string destination, int quality)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, quality);
        using var output = File.Create(destination);
        data.SaveTo(output);
    }

    /// <summary>
    /// Fit the longest edge to the limit, disposing the original. Halving first keeps detail from aliasing,
    /// since the final resampler only reads a few neighbouring pixels.
    /// </summary>
    /// <param name="bitmap"></param>
    /// <param name="maxDimension"></param>
    /// <returns></returns>
    private static SKBitmap Shrink(SKBitmap bitmap, int maxDimension)
    {
        var scale = Math.Min(1, maxDimension / (double)Math.Max(bitmap.Width, bitmap.Height));
        var target = new SKSizeI(
            Math.Max(1, (int)Math.Round(bitmap.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.Height * scale)));

        while (bitmap.Width >= target.Width * 2 && bitmap.Height >= target.Height * 2)
        {
            bitmap = Resize(
                bitmap, new SKSizeI(bitmap.Width / 2, bitmap.Height / 2), new SKSamplingOptions(SKFilterMode.Linear));
        }

        return bitmap.Info.Size == target
            ? bitmap
            : Resize(bitmap, target, new SKSamplingOptions(SKCubicResampler.CatmullRom));
    }

    private static SKBitmap Resize(SKBitmap bitmap, SKSizeI size, SKSamplingOptions sampling)
    {
        using (bitmap)
        {
            return bitmap.Resize(size, sampling);
        }
    }

    /// <summary>
    /// Turn a photo the way its EXIF orientation says it was taken, disposing the original.
    /// </summary>
    /// <param name="bitmap"></param>
    /// <param name="origin"></param>
    /// <returns></returns>
    private static SKBitmap Orient(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return bitmap;
        }

        var sideways = origin >= SKEncodedOrigin.LeftTop;
        int width = sideways ? bitmap.Height : bitmap.Width, height = sideways ? bitmap.Width : bitmap.Height;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, width, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, width, -1, 0, height, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, height, 0, 0, 1),
            _ => SKMatrix.Identity,
        };

        var upright = new SKBitmap(bitmap.Info.WithSize(width, height));
        using var canvas = new SKCanvas(upright);
        canvas.SetMatrix(matrix);
        using (bitmap)
        {
            canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default);
        }

        return upright;
    }
}
