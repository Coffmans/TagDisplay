using System.Runtime.CompilerServices;

namespace TagDisplay.Core;

public sealed record ScanBatch(IReadOnlyList<AudioFileSummary> Files, int Completed, int Total);

/// <summary>Finds audio files and reads them in the background, a small batch at a time.</summary>
public static class AudioScanner
{
    private const int BatchSize = 16;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".mp2", ".wav", ".bwf", ".flac", ".ape", ".ogg", ".oga", ".opus",
        ".mp4", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".wv", ".mpc",
    };

    /// <summary>Extension patterns for a file picker, e.g. "*.mp3".</summary>
    public static IReadOnlyList<string> FilePatterns { get; } = Extensions.Select(extension => "*" + extension).ToList();

    public static bool IsSupported(string path) =>
        Extensions.Contains(Path.GetExtension(path))
        && !Path.GetFileName(path).StartsWith(TagWriter.TemporaryPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Expands files and folders into the audio files they contain. Folders the user may not open are skipped.
    /// </summary>
    public static IReadOnlyList<string> FindFiles(
        IEnumerable<string> paths, bool includeSubfolders, CancellationToken cancellationToken = default)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = includeSubfolders,
            IgnoreInaccessible = true,
        };

        var found = new List<string>();
        foreach (var path in paths)
        {
            var candidates = Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", options) : [path];
            foreach (var file in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsSupported(file)) found.Add(file);
            }
        }

        return found
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Reads the files in order. The first batch has no files; it only announces the total.</summary>
    public static async IAsyncEnumerable<ScanBatch> ScanAsync(
        IReadOnlyList<string> paths, bool includeSubfolders,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var files = await Task.Run(() => FindFiles(paths, includeSubfolders, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        yield return new ScanBatch([], 0, files.Count);

        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            // More readers than this only makes a spinning disk seek more.
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4),
        };

        for (var start = 0; start < files.Count; start += BatchSize)
        {
            var offset = start;
            var batch = new AudioFileSummary[Math.Min(BatchSize, files.Count - start)];
            await Task.Run(
                    () => Parallel.For(0, batch.Length, options,
                        i => batch[i] = AudioFileReader.ReadSummary(files[offset + i])),
                    cancellationToken)
                .ConfigureAwait(false);
            yield return new ScanBatch(batch, start + batch.Length, files.Count);
        }
    }
}
