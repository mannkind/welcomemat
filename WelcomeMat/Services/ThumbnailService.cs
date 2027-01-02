using System;
using System.IO;

namespace WelcomeMat.Services;

/// <summary>
/// An class representing a way to pick and re-encode a property's thumbnail.
/// </summary>
public static class ThumbnailService
{
    /// <summary>
    /// The thumbnail's fixed name, so nothing has to record which photo it came from.
    /// </summary>
    public const string ThumbFileName = "thumb.jpg";

    /// <summary>
    /// The longest edge of a thumbnail.
    /// </summary>
    private const int THUMBNAIL_DIMENSION = 480;

    /// <summary>
    /// The JPEG quality of a thumbnail.
    /// </summary>
    private const int THUMBNAIL_QUALITY = 80;

    /// <summary>
    /// Re-encode a photo as the thumbnail; false when the filename is not one
    /// of this property's photos.
    /// </summary>
    /// <param name="imageDir"></param>
    /// <param name="filename"></param>
    /// <returns></returns>
    public static bool SetThumbnail(string imageDir, string filename)
    {
        if (filename.Contains('/') || filename.Contains('\\'))
        {
            return false;
        }

        if (!filename.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filename.Equals(ThumbFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var src = Path.Combine(imageDir, filename);
        if (!File.Exists(src))
        {
            return false;
        }

        return JpegPhoto.TryReencode(
            src, Path.Combine(imageDir, ThumbFileName), THUMBNAIL_DIMENSION, THUMBNAIL_QUALITY);
    }

    /// <summary>
    /// Delete the thumbnail; false when there was none.
    /// </summary>
    /// <param name="imageDir"></param>
    /// <returns></returns>
    public static bool RemoveThumbnail(string imageDir)
    {
        var thumb = Path.Combine(imageDir, ThumbFileName);
        if (!File.Exists(thumb))
        {
            return false;
        }

        File.Delete(thumb);
        return true;
    }

    /// <summary>
    /// Determine if a thumbnail has been set.
    /// </summary>
    /// <param name="imageDir"></param>
    /// <returns></returns>
    public static bool HasThumbnail(string imageDir) =>
        File.Exists(Path.Combine(imageDir, ThumbFileName));
}
