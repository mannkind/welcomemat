using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using SkiaSharp;
using WelcomeMat.Config;
using WelcomeMat.Services;

namespace WelcomeMat.Tests;

public class PhotoProcessingTests
{
    private string StateDir = "";
    private PropertyImageService Service = null!;
    private Guid PropertyId;

    [SetUp]
    public void SetUp()
    {
        this.StateDir = Directory.CreateTempSubdirectory("welcomemat-photos-").FullName;
        this.Service = new PropertyImageService(
            Options.Create(new AppOptions { StatePath = this.StateDir }), NullLogger<PropertyImageService>.Instance);
        this.PropertyId = Guid.NewGuid();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(this.StateDir, recursive: true);

    private string ImageDir => Path.Combine(this.StateDir, "images", this.PropertyId.ToString());

    // What each EXIF orientation puts in the top-left, top-right, bottom-left and
    // bottom-right corners, for a stored image of red, green / blue, white.
    [TestCase(1, "RGBW")]
    [TestCase(2, "GRWB")]
    [TestCase(3, "WBGR")]
    [TestCase(4, "BWRG")]
    [TestCase(5, "RBGW")]
    [TestCase(6, "BRWG")]
    [TestCase(7, "WGBR")]
    [TestCase(8, "GWRB")]
    public async Task Upload_AppliesExifOrientation(int orientation, string corners)
    {
        var photo = WithExif(Quadrants(64, 32), (ushort)orientation);

        Assert.That(await this.UploadAsync(photo), Is.True);

        using var saved = SKBitmap.Decode(this.SavedPath());
        var size = orientation >= 5 ? new SKSizeI(32, 64) : new SKSizeI(64, 32);
        Assert.That(saved.Info.Size, Is.EqualTo(size));
        Assert.That(Corners(saved), Is.EqualTo(corners));
    }

    [TestCase(3000, 1500, 2400, 1200)]
    [TestCase(1500, 3000, 1200, 2400)]
    [TestCase(2400, 1800, 2400, 1800)]
    public async Task Upload_ShrinksToTheGalleryLimit(int width, int height, int savedWidth, int savedHeight)
    {
        Assert.That(await this.UploadAsync(Quadrants(width, height)), Is.True);

        using var saved = SKBitmap.Decode(this.SavedPath());
        Assert.That(saved.Info.Size, Is.EqualTo(new SKSizeI(savedWidth, savedHeight)));
        Assert.That(Corners(saved), Is.EqualTo("RGBW"));
    }

    [Test]
    public async Task Upload_CutOffPhoto_KeepsWhatDecoded()
    {
        var photo = Quadrants(640, 480);

        Assert.That(await this.UploadAsync(photo[..(photo.Length / 2)]), Is.True);

        using var saved = SKBitmap.Decode(this.SavedPath());
        Assert.That(Corners(saved), Does.StartWith("RG"));
    }

    [Test]
    public async Task Upload_PhotoClaimingToBeEnormous_IsRejected_AndWritesNothing()
    {
        var photo = Quadrants(64, 32);
        var frame = photo.AsSpan().IndexOf<byte>([0xFF, 0xC0]);
        photo.AsSpan(frame + 5, 4).Fill(0xFF);

        Assert.That(await this.UploadAsync(photo), Is.False);
        Assert.That(Directory.Exists(this.ImageDir), Is.False);
    }

    [Test]
    public async Task Upload_DropsExif()
    {
        Assert.That(await this.UploadAsync(WithExif(Quadrants(64, 32), 6)), Is.True);

        Assert.That(File.ReadAllBytes(this.SavedPath()).AsSpan().IndexOf("Exif\0\0"u8), Is.EqualTo(-1));
    }

    [Test]
    public void SetThumbnail_ShrinksAndRotates()
    {
        File.WriteAllBytes(Path.Combine(this.StateDir, "001_a.jpg"), WithExif(Quadrants(1600, 800), 6));

        Assert.That(ThumbnailService.SetThumbnail(this.StateDir, "001_a.jpg"), Is.True);

        using var thumb = SKBitmap.Decode(Path.Combine(this.StateDir, ThumbnailService.ThumbFileName));
        Assert.That(thumb.Info.Size, Is.EqualTo(new SKSizeI(240, 480)));
        Assert.That(Corners(thumb), Is.EqualTo("BRWG"));
    }

    private async Task<bool> UploadAsync(byte[] photo)
    {
        var file = new FormFile(new MemoryStream(photo), 0, photo.Length, "photos", "photo.jpg");
        return (await this.Service.SaveJpegsAsync(this.PropertyId, [file])).Success;
    }

    private string SavedPath() => Directory.GetFiles(this.ImageDir, "*.jpg").Single();

    private static byte[] Quadrants(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint();
        SKColor[] colors = [SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.White];
        for (var i = 0; i < colors.Length; i++)
        {
            paint.Color = colors[i];
            canvas.DrawRect(i % 2 * width / 2, i / 2 * height / 2, width / 2, height / 2, paint);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    private static string Corners(SKBitmap image)
    {
        int left = image.Width / 4, right = image.Width * 3 / 4;
        int top = image.Height / 4, bottom = image.Height * 3 / 4;
        SKColor[] pixels =
        [
            image.GetPixel(left, top), image.GetPixel(right, top),
            image.GetPixel(left, bottom), image.GetPixel(right, bottom),
        ];
        return string.Concat(pixels.Select(p => (p.Red > 128, p.Green > 128, p.Blue > 128) switch
        {
            (true, false, false) => 'R',
            (false, true, false) => 'G',
            (false, false, true) => 'B',
            (true, true, true) => 'W',
            _ => '?',
        }));
    }

    /// <summary>
    /// Insert an EXIF segment holding only an orientation, straight after the JPEG header.
    /// </summary>
    private static byte[] WithExif(byte[] jpeg, ushort orientation)
    {
        byte[] tiff = [.. "MM\0*\0\0\0\u0008"u8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];
        byte[] body = [.. Encoding.ASCII.GetBytes("Exif\0\0"), .. tiff];
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(body.Length + 2));
        return [.. jpeg[..2], 0xFF, 0xE1, .. length, .. body, .. jpeg[2..]];
    }
}
