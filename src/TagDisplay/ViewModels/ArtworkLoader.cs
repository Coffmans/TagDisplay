using Avalonia.Media.Imaging;
using TagDisplay.Core;

namespace TagDisplay.ViewModels;

internal static class ArtworkLoader
{
    // Keeps fast scrolling from starting hundreds of file reads at once.
    private static readonly SemaphoreSlim Slots = new(3);

    public static async Task<Bitmap?> LoadCoverAsync(string path, int width)
    {
        await Slots.WaitAsync();
        try
        {
            return await Task.Run(() => Decode(AudioFileReader.ReadCover(path), width));
        }
        finally
        {
            Slots.Release();
        }
    }

    /// <summary>Returns null when there is no picture or it is damaged.</summary>
    public static Bitmap? Decode(byte[]? data, int width)
    {
        if (data is not { Length: > 0 }) return null;
        try
        {
            using var stream = new MemoryStream(data);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
