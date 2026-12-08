using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UltiMacro.Vision;

/// <summary>32-bit BGRX pixels. The fourth byte is ignored everywhere.</summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }
    /// <summary>Screen coordinates of the top-left pixel, for captures.</summary>
    public int OriginX { get; init; }
    public int OriginY { get; init; }

    public PixelBuffer(int width, int height, byte[] data)
    {
        if (data.Length != width * height * 4) throw new ArgumentException("Data size does not match dimensions.");
        Width = width; Height = height; Data = data;
    }

    public PixelBuffer Crop(int x, int y, int w, int h)
    {
        var data = new byte[w * h * 4];
        for (int row = 0; row < h; row++)
            Buffer.BlockCopy(Data, ((y + row) * Width + x) * 4, data, row * w * 4, w * 4);
        return new PixelBuffer(w, h, data);
    }

    public BitmapSource ToBitmapSource()
    {
        var bmp = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, Data, Width * 4);
        bmp.Freeze();
        return bmp;
    }

    public void SavePng(string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource()));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static PixelBuffer Load(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
        var data = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(new Int32Rect(0, 0, converted.PixelWidth, converted.PixelHeight), data, converted.PixelWidth * 4, 0);
        return new PixelBuffer(converted.PixelWidth, converted.PixelHeight, data);
    }
}
