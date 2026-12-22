using System.Buffers.Binary;
using System.Globalization;
using TagLib;
using File = System.IO.File;

namespace TagDisplay.Core;

/// <summary>Changes tags without risking the original file.</summary>
/// <remarks>
/// <para>
/// The edit is made to a temporary copy, which only replaces the original after it has been read back and
/// checked: the audio must be identical, the edited tags must have the new values, and nothing else may differ.
/// </para>
/// <para>
/// Writing uses TagLib#, not ATL.NET. ATL.NET 8.1.0 damages Cart and BWF chunks and some ID3 frames
/// (UFID, PRIV, POPM, WXXX) even when only the title is edited. Cart and BWF data is written by
/// <see cref="WaveMetadata"/>, because TagLib# does not support it.
/// </para>
/// </remarks>
public static class TagWriter
{
    internal const string TemporaryPrefix = "~tagdisplay-";

    // Everything else needs an ID3 chunk when the file is a WAV.
    private static readonly HashSet<EditableTag> WaveInfoTags =
    [
        EditableTag.Title, EditableTag.Artist, EditableTag.Album, EditableTag.Year,
        EditableTag.Genre, EditableTag.Copyright, EditableTag.Comment,
    ];

    static TagWriter()
    {
        // Write "Folk", not "(80)".
        TagLib.Id3v2.Tag.UseNumericGenres = false;
    }

    /// <summary>Applies the edits and returns the file as it is now.</summary>
    /// <param name="original">The details the user was editing.</param>
    /// <param name="edits">The changes to make.</param>
    /// <exception cref="TagSaveException">Nothing was changed.</exception>
    public static AudioFileDetails Save(AudioFileDetails original, TagEdits edits)
    {
        if (edits.IsEmpty) return original;

        var path = original.Summary.Path;
        foreach (var (tag, value) in edits.Values)
        {
            if (TagEdits.Validate(tag, value) is { } problem) throw new TagSaveException($"{TagEdits.NameOf(tag)}: {problem}");
        }

        foreach (var (field, value) in edits.WaveValues)
        {
            var info = WaveFieldInfo.Of(field);
            if (info.Validate(value) is { } problem) throw new TagSaveException($"{info.Label}: {problem}");
        }

        Replace(path, temporary =>
        {
            var before = ReadUnchanged(original);
            var chunks = ApplyWaveEdits(path, before, edits);
            if (chunks.Count > 0) WaveChunks.Copy(path, temporary, chunks);
            else File.Copy(path, temporary);
            if (edits.Values.Count > 0 || edits.Cover is not null) Write(temporary, before.Editable, edits);

            var after = AudioFileReader.ReadDetails(temporary);
            Verify(path, before, temporary, after, edits, chunks);
        });
        return AudioFileReader.ReadDetails(path);
    }

    /// <summary>
    /// Removes every tag and picture, including those that cannot be edited. Cart and BWF data stays, because it
    /// describes the recording rather than the music.
    /// </summary>
    /// <param name="original">The details the user was looking at.</param>
    /// <param name="beforeReplace">Gets the path of the finished copy just before it replaces the file, for example to prepare for undo.</param>
    /// <exception cref="TagSaveException">Nothing was changed.</exception>
    public static AudioFileDetails RemoveAll(AudioFileDetails original, Action<string>? beforeReplace = null)
    {
        var path = original.Summary.Path;
        Replace(path, temporary =>
        {
            var before = ReadUnchanged(original);
            File.Copy(path, temporary);
            using (var file = Open(temporary))
            {
                file.RemoveTags(TagTypes.AllTags);
                file.Save();
            }

            FixContainerSize(temporary);
            VerifyRemoved(path, before, temporary);
            beforeReplace?.Invoke(temporary);
        });
        return AudioFileReader.ReadDetails(path);
    }

    /// <summary>Replaces a file in one step, so that it is never left half written.</summary>
    /// <param name="path">The file.</param>
    /// <param name="write">Creates the new version at the path it is given. When it throws, the file stays as it was.</param>
    /// <exception cref="TagSaveException">Nothing was changed.</exception>
    public static void Replace(string path, Action<string> write)
    {
        var temporary = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(path))!,
            $"{TemporaryPrefix}{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            CheckCanSave(path);
            write(temporary);
            MoveInto(temporary, path);
        }
        catch (TagSaveException)
        {
            throw;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new TagSaveException("You don't have permission to change this file or its folder.", exception);
        }
        catch (Exception exception) when (exception is CorruptFileException or UnsupportedFormatException)
        {
            throw new TagSaveException("This file's tags can't be edited because of how the file is built.", exception);
        }
        catch (Exception exception)
        {
            throw new TagSaveException($"The file could not be saved. {exception.Message}", exception);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    // Compares with the file as it is now, not as it was when the window opened.
    private static AudioFileDetails ReadUnchanged(AudioFileDetails original)
    {
        var current = AudioFileReader.ReadDetails(original.Summary.Path);
        return current.Summary.Error is null && HaveSameTags(original, current)
            ? current
            : throw new TagSaveException("Another program has changed this file. Close this window and open it again.");
    }

    private static IReadOnlyDictionary<string, byte[]> ApplyWaveEdits(string path, AudioFileDetails before, TagEdits edits)
    {
        if (edits.WaveValues.Count == 0) return new Dictionary<string, byte[]>();
        using var stream = File.OpenRead(path);
        if (!WaveChunks.IsEditable(stream)) throw new TagSaveException("Cart and BWF data can only be saved in WAV files under 4 GB.");
        return WaveMetadata.Read(stream).Apply(edits.WaveValues, before.Summary.SampleRateHz);
    }

    private static void CheckCanSave(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new TagSaveException("This file no longer exists.");
        if (file.IsReadOnly) throw new TagSaveException("This file is read-only.");

        // Fails early when another program has the file open.
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException exception)
        {
            throw new TagSaveException("Another program is using this file. Close it there, then try again.", exception);
        }
    }

    private static void Write(string path, IReadOnlyDictionary<EditableTag, string> current, TagEdits edits)
    {
        WriteTags(path, current, edits);
        FixContainerSize(path);
    }

    // When it adds a chunk to a WAV or AIFF file, TagLib# 2.3.0 does not update the size of the whole file,
    // which leaves the new tags outside of it.
    private static void FixContainerSize(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        Span<byte> bytes = stackalloc byte[4];
        stream.ReadExactly(bytes);
        var isWave = bytes.SequenceEqual("RIFF"u8);
        if (!isWave && !bytes.SequenceEqual("FORM"u8)) return;

        var size = checked((uint)(stream.Length - 8));
        if (isWave) BinaryPrimitives.WriteUInt32LittleEndian(bytes, size);
        else BinaryPrimitives.WriteUInt32BigEndian(bytes, size);
        stream.Write(bytes);
    }

    private static void WriteTags(string path, IReadOnlyDictionary<EditableTag, string> current, TagEdits edits)
    {
        using var file = Open(path);
        var added = ChooseTagTypes(file, edits);

        foreach (var type in Enum.GetValues<TagTypes>())
        {
            // FlacMetadata is a wrapper around the Xiph tag and the pictures.
            if (type is TagTypes.None or TagTypes.AllTags or TagTypes.FlacMetadata || !file.TagTypes.HasFlag(type)) continue;
            if (file.GetTag(type) is not { } tag) continue;

            // Other programs may read only this kind of tag, so a new one starts with what the file already says.
            // TagLib# has copied that too, but it confuses some fields.
            if (type == added)
            {
                tag.Clear();
                foreach (var (field, value) in current.Where(field => field.Value.Length > 0)) Set(tag, field, value);
            }

            foreach (var (field, value) in edits.Values) Set(tag, field, value);
        }

        if (edits.Cover is { } cover) SetCover(file.Tag, cover);
        file.Save();
    }

    private static TagLib.File Open(string path)
    {
        // TagLib# goes by extension and does not know these.
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".bwf" => "taglib/wav",
            ".mp2" => "taglib/mp3",
            ".m4b" => "taglib/m4a",
            _ => null,
        };
        return type is null
            ? TagLib.File.Create(path, ReadStyle.None)
            : TagLib.File.Create(path, type, ReadStyle.None);
    }

    // TagLib# adds every kind of tag a format can have. Keeps the ones the file has, plus one that fits the edit.
    // Returns the kind that was added.
    private static TagTypes ChooseTagTypes(TagLib.File file, TagEdits edits)
    {
        var existing = file.TagTypesOnDisk;
        var added = TagTypes.None;
        switch (file)
        {
            case TagLib.Riff.File when edits.Cover is not null || edits.Values.Keys.Any(tag => !WaveInfoTags.Contains(tag)):
            case TagLib.Mpeg.AudioFile or TagLib.Aac.File or TagLib.Aiff.File:
                added = TagTypes.Id3v2 & ~existing;
                break;
            case TagLib.Riff.File:
                added = existing == TagTypes.None ? TagTypes.RiffInfo : TagTypes.None;
                break;
            default:
                if (existing == TagTypes.None) return TagTypes.None;
                break;
        }

        file.RemoveTags(file.TagTypes & ~(existing | added));

        // TagLib# would use the obsolete ID3v2.2 in AIFF files. 2.3 is what most programs read.
        if (added != TagTypes.None && file.GetTag(added, create: true) is TagLib.Id3v2.Tag id3) id3.Version = 3;
        return added;
    }

    private static void Set(Tag tag, EditableTag field, string value)
    {
        if (SetByName(tag, field, value)) return;

        var text = value.Length == 0 ? null : value;
        var list = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var number = uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

        // ID3v2.3 separates values with "/", which would turn "AC/DC; Zoë" into three artists.
        if (tag is TagLib.Id3v2.Tag { Version: < 4 }) list = text is null ? [] : [text];

        switch (field)
        {
            case EditableTag.Title: tag.Title = text; break;
            case EditableTag.Artist: tag.Performers = list; break;
            case EditableTag.Album: tag.Album = text; break;
            case EditableTag.AlbumArtist: tag.AlbumArtists = list; break;
            case EditableTag.TrackNumber: tag.Track = number; break;
            case EditableTag.TrackTotal: tag.TrackCount = number; break;
            case EditableTag.DiscNumber: tag.Disc = number; break;
            case EditableTag.DiscTotal: tag.DiscCount = number; break;
            case EditableTag.Year: tag.Year = number; break;
            case EditableTag.Genre: tag.Genres = list; break;
            case EditableTag.Bpm: tag.BeatsPerMinute = number; break;
            case EditableTag.Composer: tag.Composers = list; break;
            case EditableTag.Conductor: tag.Conductor = text; break;
            case EditableTag.Grouping: tag.Grouping = text; break;
            case EditableTag.Publisher: tag.Publisher = text; break;
            case EditableTag.Copyright: tag.Copyright = text; break;
            case EditableTag.Isrc: tag.ISRC = text; break;
            case EditableTag.Comment: tag.Comment = text; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, null);
        }
    }

    // Fields that TagLib# does not support for a kind of tag, or stores under a name other programs do not look for.
    private static bool SetByName(Tag tag, EditableTag field, string value)
    {
        switch (tag)
        {
            case TagLib.Riff.InfoTag info:
                return SetWaveInfo(info, field, value); // INFO has no standard name for the rest. They go in the ID3 chunk.

            case TagLib.Ogg.XiphComment xiph when VorbisName(field) is { } name:
                xiph.SetField(name, value.Length == 0 ? [] : [value]);
                return true;

            // TagLib# only uses "Disc", so another name for the same thing would keep its old value.
            case TagLib.Ape.Tag ape when field is EditableTag.DiscNumber or EditableTag.DiscTotal:
                return SetApeDisc(ape);

            case TagLib.Ape.Tag ape when VorbisName(field) is { } name:
                return SetApeVorbis(ape, name, value);

            case TagLib.Mpeg4.AppleTag apple when AppleName(field) is { } name:
                apple.SetText(name, value);
                return true;

            case TagLib.Asf.Tag asf when field == EditableTag.Comment:
                asf.ContentDescriptionObject.Description = value;
                return true;

            case TagLib.Asf.Tag asf when field is EditableTag.Isrc or EditableTag.Publisher:
                return SetAsfDescriptor(asf, field, value);

            // A file can have several comments. The main one has no description.
            case TagLib.Id3v2.Tag id3 when field == EditableTag.Comment:
                return SetId3Comment(id3, value);

            default:
                return false;
        }
    }

    private static bool SetWaveInfo(TagLib.Riff.InfoTag info, EditableTag field, string value)
    {
        if (WaveInfoName(field) is { } id) info.SetValue(id, value.Length == 0 ? [] : new[] { value });
        return true;
    }

    private static bool SetApeDisc(TagLib.Ape.Tag ape)
    {
        if (ape.GetItem("DiscNumber") is { } disc)
        {
            if (ape.GetItem("Disc") is null) ape.SetValue("Disc", disc.ToString());
            ape.RemoveItem("DiscNumber");
        }

        return false;
    }

    private static bool SetApeVorbis(TagLib.Ape.Tag ape, string name, string value)
    {
        if (value.Length == 0) ape.RemoveItem(name);
        else ape.SetValue(name, value);
        return true;
    }

    private static bool SetAsfDescriptor(TagLib.Asf.Tag asf, EditableTag field, string value)
    {
        var descriptor = field == EditableTag.Isrc ? "WM/ISRC" : "WM/Publisher";
        if (value.Length == 0) asf.RemoveDescriptors(descriptor);
        else asf.SetDescriptorString(value, descriptor);
        return true;
    }

    private static bool SetId3Comment(TagLib.Id3v2.Tag id3, string value)
    {
        var comments = id3.GetFrames<TagLib.Id3v2.CommentsFrame>("COMM").Where(frame => frame.Description == "").ToList();
        if (value.Length == 0)
        {
            comments.ForEach(id3.RemoveFrame);
        }
        else if (comments.Count > 0)
        {
            comments[0].Text = value;
        }
        else
        {
            id3.AddFrame(new TagLib.Id3v2.CommentsFrame("", "eng", StringType.UTF16) { Text = value });
        }

        return true;
    }

    private static string? WaveInfoName(EditableTag field) => field switch
    {
        EditableTag.Title => "INAM",
        EditableTag.Artist => "IART",
        EditableTag.Album => "IPRD",
        EditableTag.Year => "ICRD",
        EditableTag.Genre => "IGNR",
        EditableTag.Copyright => "ICOP",
        EditableTag.Comment => "ICMT",
        _ => null,
    };

    private static string? VorbisName(EditableTag field) => field switch
    {
        EditableTag.Bpm => "BPM",
        EditableTag.Grouping => "GROUPING",
        EditableTag.Publisher => "PUBLISHER",
        EditableTag.Isrc => "ISRC",
        _ => null,
    };

    private static ByteVector? AppleName(EditableTag field) => field switch
    {
        EditableTag.Conductor => AppleAtom("con"),
        EditableTag.Publisher => AppleAtom("pub"),
        EditableTag.Isrc => AppleAtom("isr"),
        _ => null,
    };

    private static ByteVector AppleAtom(string name) => new(0xA9, (byte)name[0], (byte)name[1], (byte)name[2]);

    private static void SetCover(Tag tag, CoverEdit edit)
    {
        // Same choice of cover as the rest of the app: the front cover, or else the first picture.
        var pictures = tag.Pictures.ToList();
        var current = pictures.Find(picture => picture.Type == PictureType.FrontCover) ?? pictures.FirstOrDefault();
        if (current is not null) pictures.Remove(current);
        if (edit.Image is { } image)
        {
            if (!CoverEdit.IsSupportedImage(image)) throw new TagSaveException("The cover must be a JPEG or PNG image.");
            pictures.Insert(0, new Picture([.. image]) { Type = PictureType.FrontCover, Description = "" });
        }

        tag.Pictures = [.. pictures];
    }

    private static void Verify(
        string originalPath, AudioFileDetails before, string temporaryPath, AudioFileDetails after, TagEdits edits,
        IReadOnlyDictionary<string, byte[]> chunks)
    {
        if (after.Summary.Error is not null
            || AudioFingerprint.Compute(originalPath, chunks.Keys) != AudioFingerprint.Compute(temporaryPath, chunks.Keys))
        {
            throw new TagSaveException("Saving would have damaged the audio, so the file was left as it was.");
        }

        var notStored = edits.Values
            .Where(edit => !IsSameValue(edit.Key, edit.Value, after.Editable[edit.Key]))
            .Select(edit => TagEdits.NameOf(edit.Key))
            .Concat(edits.WaveValues
                .Where(edit => !IsStored(WaveFieldInfo.Of(edit.Key), edit.Value, after.EditableWave[edit.Key]))
                .Select(edit => WaveFieldInfo.Of(edit.Key).Label))
            .ToList();
        if (edits.Cover is { } cover && !IsCoverStored(cover, before, after)) notStored.Add("Cover");
        if (notStored.Count > 0)
        {
            throw new TagSaveException(
                $"This file can't store the new value for {string.Join(", ", notStored)}, so nothing was saved.");
        }

        // The new chunks differ from the old ones in nothing but the edited fields.
        using (var stream = File.OpenRead(temporaryPath))
        {
            var written = WaveMetadata.Read(stream);
            if (chunks.Any(chunk => written.GetChunk(chunk.Key) is not { } data || !data.AsSpan().SequenceEqual(chunk.Value)))
            {
                throw new TagSaveException("The Cart or BWF data was not written correctly, so nothing was saved.");
            }
        }

        var changed = before.Editable
            .Where(tag => !edits.Values.ContainsKey(tag.Key) && !IsSameValue(tag.Key, tag.Value, after.Editable[tag.Key]))
            .Select(tag => TagEdits.NameOf(tag.Key))
            .Concat(UnexpectedChanges(before.Tags.Where(IsNotEditable), after.Tags.Where(IsNotEditable)))
            .Concat(UnexpectedChanges(before.OtherTags.Where(IsNotInfoCopy), after.OtherTags.Where(IsNotInfoCopy)))
            .ToList();
        if (edits.Cover is null && !HaveSameArtwork(before, after)) changed.Add("Artwork");
        if (changed.Count > 0)
        {
            throw new TagSaveException(
                $"Saving would also have changed {string.Join(", ", changed.Distinct())}, so nothing was saved.");
        }
    }

    private static void VerifyRemoved(string originalPath, AudioFileDetails before, string temporaryPath)
    {
        var after = AudioFileReader.ReadDetails(temporaryPath);
        if (after.Summary.Error is not null
            || AudioFingerprint.Compute(originalPath) != AudioFingerprint.Compute(temporaryPath)
            || !before.CartFields.SequenceEqual(after.CartFields)
            || !before.BroadcastWaveFields.SequenceEqual(after.BroadcastWaveFields))
        {
            throw new TagSaveException("Removing the tags would have damaged the file, so it was left as it was.");
        }

        if (after.Editable.Any(tag => tag.Value.Length > 0) || after.Artwork.Count > 0)
        {
            throw new TagSaveException("Some tags can't be removed from this file, so it was left as it was.");
        }
    }

    // Positions are rounded to a sample, so they can come back slightly different.
    private static bool IsStored(WaveFieldInfo info, string expected, string actual) =>
        info.Kind is WaveFieldKind.Position or WaveFieldKind.Timer
        || expected.ReplaceLineEndings("\n").Trim() == actual.ReplaceLineEndings("\n").Trim();

    private static bool IsNotEditable(TagField field) => !AudioFileReader.EditableNames.Contains(field.Name);

    // ATL lists some WAV INFO fields twice, as a standard tag and again under this name.
    private static bool IsNotInfoCopy(TagField field) => !field.Name.StartsWith("info.", StringComparison.Ordinal);

    private static IEnumerable<string> UnexpectedChanges(IEnumerable<TagField> before, IEnumerable<TagField> after)
    {
        var (first, second) = (before.ToHashSet(), after.ToHashSet());
        first.SymmetricExceptWith(second);
        return first.Select(field => field.Name);
    }

    private static bool IsCoverStored(CoverEdit cover, AudioFileDetails before, AudioFileDetails after) =>
        cover.Image is { } image
            ? after.Artwork.Any(picture => picture.Data.AsSpan().SequenceEqual(image))
            : after.Artwork.Count == Math.Max(0, before.Artwork.Count - 1);

    private static bool HaveSameArtwork(AudioFileDetails first, AudioFileDetails second) =>
        first.Artwork.Count == second.Artwork.Count
        && first.Artwork.Zip(second.Artwork).All(pair =>
            pair.First.Type == pair.Second.Type && pair.First.Data.AsSpan().SequenceEqual(pair.Second.Data));

    private static bool HaveSameTags(AudioFileDetails first, AudioFileDetails second) =>
        first.Tags.SequenceEqual(second.Tags)
        && first.CartFields.SequenceEqual(second.CartFields)
        && first.BroadcastWaveFields.SequenceEqual(second.BroadcastWaveFields)
        && first.OtherTags.SequenceEqual(second.OtherTags)
        && HaveSameArtwork(first, second);

    private static bool IsSameValue(EditableTag tag, string first, string second)
    {
        if (TagEdits.IsNumber(tag)
            && decimal.TryParse(first, CultureInfo.InvariantCulture, out var a)
            && decimal.TryParse(second, CultureInfo.InvariantCulture, out var b))
        {
            return a == b;
        }

        return Normalize(first) == Normalize(second);

        // Line endings and the space after a separator are not part of the value.
        static string Normalize(string value) =>
            string.Join(';', value.ReplaceLineEndings("\n").Split(';', StringSplitOptions.TrimEntries)).Trim();
    }

    private static void MoveInto(string temporary, string path)
    {
        using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite))
        {
            stream.Flush(flushToDisk: true);
        }

        try
        {
            // Keeps the original's creation date and permissions on Windows.
            File.Replace(temporary, path, destinationBackupFileName: null);
        }
        catch (Exception exception) when (exception is IOException or PlatformNotSupportedException
                                          && File.Exists(temporary) && File.Exists(path))
        {
            // Some network drives do not support that.
            File.Move(temporary, path, overwrite: true);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover copy is harmless, and the scanner ignores it.
        }
    }
}
