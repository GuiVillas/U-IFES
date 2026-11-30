using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Urna.Admin.Infrastructure;

public static class ImageHelper
{
    /// <summary>Converte bytes PNG/JPEG em imagem para a tela. Devolve <c>null</c> se a imagem estiver corrompida.</summary>
    public static ImageSource? FromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
            return null;

        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 480;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
