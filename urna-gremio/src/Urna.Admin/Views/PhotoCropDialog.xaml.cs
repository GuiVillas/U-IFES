using Urna.Admin.Infrastructure;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Urna.Admin.Views;

/// <summary>
/// Enquadramento quadrado da foto da chapa: arrastar para posicionar e zoom. O resultado é um JPEG
/// quadrado de até 800×800, que serve igual para os cartões do sistema e para a urna.
/// </summary>
public partial class PhotoCropDialog : DialogWindow
{
    private const double ViewSize = 360;
    private const int OutputSize = 800;
    private const int MaxSourceSide = 2400;
    private const double MaxZoom = 5;

    private readonly BitmapSource _source;
    private readonly double _cover;
    private double _zoom = 1;
    private double _x;
    private double _y;
    private bool _dragging;
    private Point _dragStart;
    private double _startX;
    private double _startY;
    private bool _updatingSlider;

    /// <summary>Lança exceção se a imagem não puder ser lida.</summary>
    public PhotoCropDialog(byte[] imageBytes)
    {
        InitializeComponent();
        _source = LoadOriented(imageBytes);
        _cover = ViewSize / Math.Min(_source.PixelWidth, _source.PixelHeight);
        Photo.Source = _source;
        _x = (ViewSize - _source.PixelWidth * _cover) / 2;
        _y = (ViewSize - _source.PixelHeight * _cover) / 2;
        Apply();
    }

    /// <summary>Foto enquadrada (JPEG), preenchida quando o usuário confirma.</summary>
    public byte[]? Result { get; private set; }

    private double Scale => _cover * _zoom;

    private static BitmapSource LoadOriented(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];

        int orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata metadata && metadata.ContainsQuery("System.Photo.Orientation"))
                orientation = Convert.ToInt32(metadata.GetQuery("System.Photo.Orientation"));
        }
        catch (Exception)
        {
            // sem orientação EXIF: segue como está
        }

        BitmapSource result = frame;
        int angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        if (angle != 0)
            result = new TransformedBitmap(result, new RotateTransform(angle));

        int longest = Math.Max(result.PixelWidth, result.PixelHeight);
        if (longest > MaxSourceSide)
        {
            double factor = (double)MaxSourceSide / longest;
            result = new TransformedBitmap(result, new ScaleTransform(factor, factor));
        }

        if (result.CanFreeze)
            result.Freeze();
        return result;
    }

    private void Clamp()
    {
        double w = _source.PixelWidth * Scale;
        double h = _source.PixelHeight * Scale;
        _x = Math.Min(0, Math.Max(ViewSize - w, _x));
        _y = Math.Min(0, Math.Max(ViewSize - h, _y));
    }

    private void Apply()
    {
        Clamp();
        Photo.Width = _source.PixelWidth * Scale;
        Photo.Height = _source.PixelHeight * Scale;
        Canvas.SetLeft(Photo, _x);
        Canvas.SetTop(Photo, _y);
    }

    private void SetZoom(double zoom)
    {
        zoom = Math.Min(MaxZoom, Math.Max(1, zoom));
        double oldScale = Scale;
        double centerX = (ViewSize / 2 - _x) / oldScale;
        double centerY = (ViewSize / 2 - _y) / oldScale;

        _zoom = zoom;
        _x = ViewSize / 2 - centerX * Scale;
        _y = ViewSize / 2 - centerY * Scale;
        Apply();

        _updatingSlider = true;
        ZoomSlider.Value = _zoom;
        _updatingSlider = false;
    }

    private void OnZoomChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updatingSlider && IsLoaded)
            SetZoom(e.NewValue);
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e) =>
        SetZoom(_zoom * Math.Pow(1.1, e.Delta / 120.0));

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _dragStart = e.GetPosition(Viewport);
        _startX = _x;
        _startY = _y;
        Viewport.CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;

        Point now = e.GetPosition(Viewport);
        _x = _startX + (now.X - _dragStart.X);
        _y = _startY + (now.Y - _dragStart.Y);
        Apply();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        Viewport.ReleaseMouseCapture();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        try
        {
            Result = RenderCrop();
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ToastService.Show(ToastKind.Warning, "Não foi possível recortar a foto: " + ex.Message);
        }
    }

    private byte[] RenderCrop()
    {
        int width = _source.PixelWidth;
        int height = _source.PixelHeight;
        int side = (int)Math.Round(ViewSize / Scale);
        side = Math.Max(1, Math.Min(side, Math.Min(width, height)));
        int left = (int)Math.Round(-_x / Scale);
        int top = (int)Math.Round(-_y / Scale);
        left = Math.Max(0, Math.Min(left, width - side));
        top = Math.Max(0, Math.Min(top, height - side));

        var cropped = new CroppedBitmap(_source, new Int32Rect(left, top, side, side));
        int output = Math.Min(OutputSize, side);

        // Fundo branco: PNG com transparência não vira preto ao salvar em JPEG.
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, output, output));
            context.DrawImage(cropped, new Rect(0, 0, output, output));
        }

        var target = new RenderTargetBitmap(output, output, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);

        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
