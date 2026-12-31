using ChessTrainer.Core.Capture;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public class ImageIoTests
{
    [Fact]
    public void ImageIo_round_trips_png_through_unicode_path()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", $"Masaüstü-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "tahta-örnek.png");

        using var image = new Mat(3, 4, MatType.CV_8UC3, Scalar.All(0));
        image.Set(0, 0, new Vec3b(10, 20, 30));
        image.Set(1, 2, new Vec3b(200, 150, 100));
        image.Set(2, 3, new Vec3b(1, 2, 3));

        ImageIo.Write(path, image);
        using Mat? loaded = ImageIo.Read(path);

        Assert.NotNull(loaded);
        Assert.Equal(3, loaded.Rows);
        Assert.Equal(4, loaded.Cols);
        Assert.Equal(3, loaded.Channels());
        Assert.Equal(new Vec3b(10, 20, 30), loaded.Get<Vec3b>(0, 0));
        Assert.Equal(new Vec3b(200, 150, 100), loaded.Get<Vec3b>(1, 2));
        Assert.Equal(new Vec3b(1, 2, 3), loaded.Get<Vec3b>(2, 3));
    }

    [Fact]
    public void ImageIo_read_returns_null_for_missing_file()
    {
        string path = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", $"{Guid.NewGuid():N}", "missing.png");

        Mat? image = ImageIo.Read(path);

        Assert.Null(image);
    }

    [Fact]
    public void ImageIo_write_rejects_empty_mat()
    {
        using var image = new Mat();
        string path = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", $"{Guid.NewGuid():N}", "empty.png");

        Assert.Throws<ArgumentException>(() => ImageIo.Write(path, image));
    }
}
