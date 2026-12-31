using OpenCvSharp;

namespace ChessTrainer.Core.Capture;

public static class ImageIo
{
    public static Mat? Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            return null;

        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0)
            return null;

        var image = Cv2.ImDecode(bytes, ImreadModes.Unchanged);
        return image.Empty() ? null : image;
    }

    public static void Write(string path, Mat image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(image);
        if (image.Empty())
            throw new ArgumentException("Cannot write an empty image.", nameof(image));

        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string extension = Path.GetExtension(path);
        if (string.IsNullOrWhiteSpace(extension))
            extension = ".png";

        Cv2.ImEncode(extension, image, out byte[] bytes);
        File.WriteAllBytes(path, bytes);
    }
}
