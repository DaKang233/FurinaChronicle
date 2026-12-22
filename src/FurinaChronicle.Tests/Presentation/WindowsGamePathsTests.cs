// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Windows.Composition;

namespace FurinaChronicle.Tests.Presentation;

public sealed class WindowsGamePathsTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory("FurinaGamePaths-");
    private string Settings => Path.Combine(sandbox.FullName, "settings");
    private WindowsGamePaths Open() => new(Settings);

    private string Fixture(string folder, string name = "YuanShen.exe")
    {
        string parent = Directory.CreateDirectory(Path.Combine(sandbox.FullName, folder)).FullName;
        string path = Path.Combine(parent, name);
        File.WriteAllText(path, "fixture only");
        return path;
    }

    [Fact]
    public void ReopensMultipleClientsAndSelectsWithoutChangingOtherDataRoots()
    {
        string first = Fixture("国服 A");
        string second = Fixture("国服 B");
        string overseas = Fixture("海外", "GenshinImpact.exe");
        var paths = Open();
        Assert.Empty(paths.Read());
        Assert.True(paths.Add(first));
        Assert.True(paths.Add(second));
        Assert.True(paths.Add(overseas));
        Assert.Equal(overseas, Assert.Single(Open().Read(false)).Executable);
        Assert.All(Open().Read(true), entry => Assert.False(entry.Selected));
        Assert.Equal(new[] { first, second }, Open().Read(true).Select(entry => entry.Executable));
        paths.Select(first);
        Assert.Equal(first, Assert.Single(Open().Read(), entry => entry.Selected).Executable);
        Assert.Empty(new WindowsGamePaths(Path.Combine(sandbox.FullName, "other")).Read());
        Assert.Single(Directory.GetFiles(Settings));
    }

    [Fact]
    public void AddingExistingPathKeepsOneEntryAndMakesItCurrent()
    {
        string first = Fixture("one");
        string second = Fixture("two");
        var paths = Open();
        paths.Add(first);
        paths.Add(second);
        Assert.False(paths.Add(Path.Combine(Path.GetDirectoryName(first)!, "..", "one", "YuanShen.exe")));
        string same = Fixture("one", "YUANSHEN.EXE");
        Assert.False(paths.Add(same));
        var saved = Open().Read();
        Assert.Equal(2, saved.Count);
        Assert.Equal(same, Assert.Single(saved, entry => entry.Selected).Executable);
    }

    [Fact]
    public void MissingProgramStaysVisibleUntilRemovedAndNoOtherProgramIsSilentlyChosen()
    {
        string first = Fixture("one");
        string second = Fixture("two");
        var paths = Open();
        paths.Add(first);
        paths.Add(second);
        File.Delete(second);
        Assert.False(Assert.Single(Open().Read(), entry => entry.Selected).Available);
        Assert.Throws<InvalidDataException>(() => paths.Select(second));
        Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.CheckGame(second, mainland: true));
        paths.Remove(second);
        Assert.False(Assert.Single(Open().Read()).Selected);
        paths.Remove(first);
        Assert.Empty(Open().Read());
        Assert.Equal("fixture only", File.ReadAllText(first));
    }

    [Fact]
    public void RejectsUnsupportedMissingAndUnregisteredTargetsWithoutWriting()
    {
        var paths = Open();
        string valid = Fixture("valid");
        string folder = Directory.CreateDirectory(Path.Combine(sandbox.FullName, "YuanShen.exe")).FullName;
        foreach (string input in new[] { "YuanShen.exe", folder, Fixture("bad", "launcher.exe"),
            Fixture("bad", "YuanShen.exe.bak"), Path.Combine(sandbox.FullName, "missing", "GenshinImpact.exe") })
            Assert.Throws<InvalidDataException>(() => paths.Add(input));
        Assert.Throws<InvalidDataException>(() => paths.Select(valid));
        Assert.False(Directory.Exists(Settings));
    }

    [Theory]
    [InlineData(true, "YuanShen.exe")]
    [InlineData(false, "GenshinImpact.exe")]
    public void CollectorRechecksRegionAndVersionWhenUsingSavedPath(bool mainland, string name)
    {
        string path = Fixture("client", name);
        Open().Add(path);
        string saved = Assert.Single(Open().Read(mainland)).Executable;
        Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.CheckGame(saved, mainland));
        string config = Path.Combine(Path.GetDirectoryName(path)!, "config.ini");
        File.WriteAllText(config, "game_version=7.3.0");
        Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.CheckGame(saved, !mainland));
        Assert.Equal("7.3.0", WindowsYaeCollector.CheckGame(saved, mainland));
        File.WriteAllText(config, "game_version=0.0.0");
        Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.CheckGame(saved, mainland));
    }

    [Fact]
    public void DamagedSettingsCannotBeSilentlyOverwritten()
    {
        Directory.CreateDirectory(Settings);
        string path = Path.Combine(Settings, "game-paths.json");
        File.WriteAllText(path, "{}");
        Assert.Throws<InvalidDataException>(() => Open().Add(Fixture("one")));
        Assert.Equal("{}", File.ReadAllText(path));
    }

    public void Dispose() => sandbox.Delete(recursive: true);
}
