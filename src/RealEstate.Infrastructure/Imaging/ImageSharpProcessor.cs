using RealEstate.Application.Common.Interfaces;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace RealEstate.Infrastructure.Imaging;

/// <summary>
/// Image pipeline for user uploads:
/// detect real format (not the file extension) → reject decompression bombs → auto-orient → strip metadata (EXIF GPS!)
/// → resize → WebP + thumbnail → 64-bit difference hash (dHash) for duplicate detection.
/// </summary>
public sealed class ImageSharpProcessor : IImageProcessor
{
    private const int MaxDimension = 1920;
    private const int MediumDimension = 960;
    private const int ThumbWidth = 480, ThumbHeight = 360;
    private const long MaxPixels = 50_000_000; // ~50 MP
    private const int Quality = 80;

    private static readonly WebpEncoder Encoder = new() { Quality = Quality, FileFormat = WebpFileFormatType.Lossy };

    public async Task<ProcessedImage> ProcessListingImageAsync(Stream input, CancellationToken ct)
    {
        using var image = await LoadSafeAsync(input, ct);

        image.Mutate(x => x.AutoOrient());
        StripMetadata(image);
        var hash = DifferenceHash(image);

        if (image.Width > MaxDimension || image.Height > MaxDimension)
            image.Mutate(x => x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(MaxDimension, MaxDimension) }));
        var main = await EncodeAsync(image, ct);

        // 960px: what phones actually display on the details page (srcset picks it on slow / small screens).
        using var mediumImage = image.Clone(x => x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(MediumDimension, MediumDimension) }));
        var medium = await EncodeAsync(mediumImage, ct);

        using var thumb = image.Clone(x => x.Resize(new ResizeOptions { Mode = ResizeMode.Crop, Size = new Size(ThumbWidth, ThumbHeight) }));
        var thumbnail = await EncodeAsync(thumb, ct);

        return new ProcessedImage(main, medium, thumbnail, image.Width, image.Height, hash);
    }

    public async Task<byte[]> ProcessSquareImageAsync(Stream input, int size, CancellationToken ct)
    {
        using var image = await LoadSafeAsync(input, ct);
        image.Mutate(x => x.AutoOrient().Resize(new ResizeOptions { Mode = ResizeMode.Crop, Size = new Size(size, size) }));
        StripMetadata(image);
        return await EncodeAsync(image, ct);
    }

    private static async Task<Image> LoadSafeAsync(Stream input, CancellationToken ct)
    {
        // Buffer once: identify (cheap, header only) then decode.
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);

        try
        {
            buffer.Position = 0;
            var info = await Image.IdentifyAsync(buffer, ct);
            if ((long)info.Width * info.Height > MaxPixels)
                throw new InvalidImageException($"Image too large ({info.Width}x{info.Height}).");

            buffer.Position = 0;
            return await Image.LoadAsync(buffer, ct);
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
        {
            throw new InvalidImageException(ex.Message);
        }
    }

    private static void StripMetadata(Image image)
    {
        image.Metadata.ExifProfile = null;
        image.Metadata.XmpProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.IccProfile = null;
    }

    private static async Task<byte[]> EncodeAsync(Image image, CancellationToken ct)
    {
        using var output = new MemoryStream();
        await image.SaveAsync(output, Encoder, ct);
        return output.ToArray();
    }

    /// <summary>
    /// dHash: 9x8 grayscale, each bit = "pixel brighter than its right neighbour". Robust to resizing/re-encoding;
    /// similar images differ by only a few bits (Hamming distance).
    /// </summary>
    internal static long DifferenceHash(Image image)
    {
        using var small = image.CloneAs<L8>();
        small.Mutate(x => x.Resize(9, 8));

        ulong hash = 0;
        var bit = 0;
        small.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < 8; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < 8; x++, bit++)
                    if (row[x].PackedValue > row[x + 1].PackedValue)
                        hash |= 1UL << bit;
            }
        });
        return unchecked((long)hash);
    }
}
