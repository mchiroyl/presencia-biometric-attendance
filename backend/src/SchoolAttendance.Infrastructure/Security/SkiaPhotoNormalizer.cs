using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Domain.Exceptions;
using SkiaSharp;

namespace SchoolAttendance.Infrastructure.Security;

public sealed partial class SkiaPhotoNormalizer : IPhotoNormalizer
{
    private const int MaxFileBytes = 2 * 1024 * 1024;
    private const int MaxBase64Length = 2_796_204;
    private const long MaxPixels = 20_000_000;
    private const int MaxWidth = 800;
    private const int MaxHeight = 1000;

    public string Normalize(string? dataUrl)
    {
        if (string.IsNullOrEmpty(dataUrl))
        {
            throw new BadRequestException("La foto de medio cuerpo es obligatoria.");
        }

        var match = DataUrlRegex().Match(dataUrl);
        if (!match.Success || match.Groups[2].Value.Length > MaxBase64Length)
        {
            throw new BadRequestException("Suba una foto JPG o PNG de hasta 2 MB.");
        }

        var base64 = match.Groups[2].Value;
        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new BadRequestException("Foto inválida o demasiado grande.");
        }

        if (raw.Length > MaxFileBytes || Convert.ToBase64String(raw) != base64)
        {
            CryptographicOperations.ZeroMemory(raw);
            throw new BadRequestException("Foto inválida o demasiado grande.");
        }

        try
        {
            using var data = SKData.CreateCopy(raw);
            using var codec = SKCodec.Create(data) ?? throw new InvalidOperationException();
            if (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png))
            {
                throw new InvalidOperationException();
            }

            if (codec.FrameCount > 1)
            {
                throw new InvalidOperationException();
            }

            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxPixels)
            {
                throw new InvalidOperationException();
            }

            using var original = SKBitmap.Decode(codec) ?? throw new InvalidOperationException();
            using var oriented = ApplyOrientation(original, codec.EncodedOrigin);

            var scale = Math.Min(1.0, Math.Min((double)MaxWidth / oriented.Width, (double)MaxHeight / oriented.Height));
            var targetWidth = Math.Max(1, (int)Math.Round(oriented.Width * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(oriented.Height * scale));

            using var resized = scale < 1.0
                ? oriented.Resize(new SKImageInfo(targetWidth, targetHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                : null;
            var finalBitmap = resized ?? oriented;

            // Recodificar desde píxeles elimina por completo EXIF/GPS/IPTC/XMP y datos añadidos.
            using var image = SKImage.FromBitmap(finalBitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 82) ?? throw new InvalidOperationException();
            return $"data:image/jpeg;base64,{Convert.ToBase64String(encoded.ToArray())}";
        }
        catch (AppException)
        {
            throw;
        }
        catch
        {
            throw new BadRequestException("No se pudo leer la foto. Seleccione un JPG o PNG válido.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    private static SKBitmap ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return source.Copy();
        }

        var rotated90 = origin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftBottom or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftTop;
        var width = rotated90 ? source.Height : source.Width;
        var height = rotated90 ? source.Width : source.Height;
        var result = new SKBitmap(width, height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Scale(-1, 1, width / 2f, 0);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.RotateDegrees(180, width / 2f, height / 2f);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Scale(1, -1, 0, height / 2f);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(width, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, height);
                canvas.RotateDegrees(270);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.Translate(width, 0);
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1, 0, source.Height / 2f);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(0, height);
                canvas.RotateDegrees(270);
                canvas.Scale(1, -1, 0, source.Height / 2f);
                break;
        }

        using var sourceImage = SKImage.FromBitmap(source);
        canvas.DrawImage(sourceImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return result;
    }

    [GeneratedRegex(@"^data:image/(jpeg|png);base64,([A-Za-z0-9+/]+={0,2})$")]
    private static partial Regex DataUrlRegex();
}
