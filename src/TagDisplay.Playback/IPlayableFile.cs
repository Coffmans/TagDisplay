namespace TagDisplay.Playback;

/// <summary>What the player needs to know about a file in an app's list.</summary>
public interface IPlayableFile
{
    string Path { get; }
    string FileName { get; }

    /// <summary>The title, or the file name when there is none.</summary>
    string Heading { get; }

    string Artist { get; }
    TimeSpan Duration { get; }

    /// <summary>False when the file could not be read.</summary>
    bool IsPlayable { get; }
}
