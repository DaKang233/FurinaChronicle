// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;

namespace FurinaChronicle.Windows.Composition;

// Device preferences only. A path identifies an installation, never an account.
public sealed record GameInstallation(string Executable, bool Mainland, bool Available, bool Selected)
{
    public string Label => $"{(Mainland ? "国服" : "国际服")}{(Available ? "" : "（不可用）")} · {Executable}";
}

public sealed class WindowsGamePaths(string settingsDirectory)
{
    private const string MainlandName = "YuanShen.exe";
    private const string GlobalName = "GenshinImpact.exe";
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly string file = Path.Combine(settingsDirectory, "game-paths.json");
    private readonly object gate = new();
    private sealed record Preferences(List<string> Paths, string? Selected);

    public IReadOnlyList<GameInstallation> Read(bool? mainland = null)
    {
        Preferences settings;
        lock (gate) settings = Load();
        return settings.Paths.Where(path => mainland is null || IsMainland(path) == mainland)
            .Select(path => new GameInstallation(path, IsMainland(path), File.Exists(path),
                Names.Equals(path, settings.Selected))).ToArray();
    }

    // Adding the same executable again makes it current, without changing its position.
    public bool Add(string executable)
    {
        string path = RequireExecutable(executable);
        lock (gate)
        {
            var settings = Load();
            int index = settings.Paths.FindIndex(item => Names.Equals(item, path));
            if (index < 0) settings.Paths.Add(path);
            else settings.Paths[index] = path;
            Save(settings with { Selected = path });
            return index < 0;
        }
    }

    public void Select(string executable)
    {
        string path = RequireExecutable(executable);
        lock (gate)
        {
            var settings = Load();
            if (!settings.Paths.Contains(path, Names))
                throw new InvalidDataException("此游戏路径未保存，请重新添加。");
            Save(settings with { Selected = path });
        }
    }

    public void Remove(string executable)
    {
        // A moved or uninstalled client must remain removable. Never delete its files.
        string path = Normalize(executable);
        lock (gate)
        {
            var settings = Load();
            if (settings.Paths.RemoveAll(item => Names.Equals(item, path)) == 0) return;
            Save(Names.Equals(settings.Selected, path) ? settings with { Selected = null } : settings);
        }
    }

    public static string RequireExecutable(string executable, bool? mainland = null)
    {
        string path = Normalize(executable);
        if (mainland is { } expected && IsMainland(path) != expected)
            throw new InvalidDataException(expected ? "请选择国服 YuanShen.exe。" : "请选择国际服 GenshinImpact.exe。");
        if (!File.Exists(path)) throw new InvalidDataException("无法找到游戏程序，请检查安装位置或重新选择。");
        return path;
    }

    private static bool IsMainland(string path) => Names.Equals(Path.GetFileName(path), MainlandName);

    private static string Normalize(string executable)
    {
        const string hint = "请选择本机的 YuanShen.exe 或 GenshinImpact.exe 文件。";
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable) ||
            executable.Any(char.IsControl)) throw new InvalidDataException(hint);
        string path = Path.GetFullPath(executable);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
            (!IsMainland(path) && !Names.Equals(Path.GetFileName(path), GlobalName)))
            throw new InvalidDataException(hint);
        return path;
    }

    private Preferences Load()
    {
        Preferences? settings;
        try { settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)); }
        catch (FileNotFoundException) { return new([], null); }
        catch (DirectoryNotFoundException) { return new([], null); }
        if (settings?.Paths is null) throw new InvalidDataException("游戏路径设置无效。");
        var paths = settings.Paths.Select(Normalize).Distinct(Names).ToList();
        return new(paths, paths.FirstOrDefault(path => Names.Equals(path, settings.Selected)));
    }

    private void Save(Preferences settings)
    {
        Directory.CreateDirectory(settingsDirectory);
        string temporary = file + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, file, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
