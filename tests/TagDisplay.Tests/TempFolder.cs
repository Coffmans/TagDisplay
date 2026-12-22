namespace TagDisplay.Tests;

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("tagdisplay-").FullName;

    public string File(string name)
    {
        var path = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        return path;
    }

    public string CopyFixture(string fixture, string? name = null)
    {
        var target = File(name ?? fixture);
        System.IO.File.Copy(Fixture(fixture), target);
        return target;
    }

    public static string Fixture(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
