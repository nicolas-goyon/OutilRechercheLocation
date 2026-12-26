using SkiaSharp;

namespace RechercheLogement.Server.Photos;

/// <summary>Décodage des photos téléchargées (contenu non sûr : il vient des sites d'annonces).</summary>
public static class PhotoDecoder
{
    /// <summary>
    /// Pixels au plus. Un petit fichier peut annoncer une image immense, qui saturerait la mémoire une fois décodée
    /// (4 octets par pixel : 200 Mo à cette limite). Une photo d'annonce fait au plus une vingtaine de mégapixels.
    /// </summary>
    public const long MaxPixels = 50_000_000;

    /// <summary>Image décodée. null : format inconnu, fichier illisible, ou dimensions au-delà de <see cref="MaxPixels"/>.</summary>
    public static SKBitmap? Decode(byte[] image)
    {
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data); // format inconnu : null (SKBitmap.Decode lèverait une exception)
        // Dimensions lues dans l'en-tête, avant de réserver la mémoire.
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
        return SKBitmap.Decode(codec);
    }
}
