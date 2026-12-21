// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Security.Cryptography;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.Windows.Composition;

// Optional upstream desktop exporter. Use only its published CLI and a per-launch local file.
// This release maps export destination 7 to UIAF. Other releases must be reviewed independently.
public sealed class WindowsYaeCollector(string directory)
{
    public const string Version = "5.9.3";
    public const string Release = "https://github.com/HolographicHat/Yae/releases/tag/5.9.3";
    private const string Download = "https://github.com/HolographicHat/Yae/releases/download/5.9.3/YaeAchievement.exe";
    private const string ExpectedSha256 = "3D76AD87D88E6F6FD4DD55C1CAB550EFB684DC19E145114549D317F9C1654316";
    private const int ExpectedSize = 15_650_304;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(2) };

    public static string CheckGame(string game, bool mainland)
    {
        if (!Path.IsPathFullyQualified(game) || !File.Exists(game) ||
            !string.Equals(Path.GetFileName(game), mainland ? "YuanShen.exe" : "GenshinImpact.exe",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(mainland ? "请选择国服 YuanShen.exe。" : "请选择国际服 GenshinImpact.exe。");

        string config = Path.Combine(Path.GetDirectoryName(game)!, "config.ini");
        string? version = File.Exists(config)
            ? File.ReadLines(config).FirstOrDefault(line => line.StartsWith("game_version=", StringComparison.Ordinal))?
                .Split('=', 2)[1].Trim()
            : null;
        if (version != "7.3.0")
            throw new InvalidDataException("此版本的 Yae 适配器只核对过原神 7.3.0，其他版本请先使用 UIAF 导入。");
        return version;
    }

    private async Task<string> GetToolAsync(CancellationToken token)
    {
        string cache = Path.Combine(directory, "tools", Version);
        Directory.CreateDirectory(cache);
        string tool = Path.Combine(cache, "YaeAchievement.exe");
        if (!File.Exists(tool))
        {
            string staging = Path.Combine(cache, $"{Guid.NewGuid():N}.download");
            try
            {
                using var response = await Client.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long size && size != ExpectedSize)
                    throw new InvalidDataException("Yae 下载大小与目标版本不符。");
                await response.Content.LoadIntoBufferAsync(ExpectedSize, token);
                byte[] bytes = await response.Content.ReadAsByteArrayAsync(token);
                if (bytes.Length != ExpectedSize || Convert.ToHexString(SHA256.HashData(bytes)) != ExpectedSha256)
                    throw new InvalidDataException("Yae 下载校验失败。");
                await File.WriteAllBytesAsync(staging, bytes, token);
                File.Move(staging, tool);
            }
            finally { File.Delete(staging); }
        }
        return tool;
    }

    public async Task<AchievementCapture> CollectAchievementsAsync(
        string game, bool mainland, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string gameVersion = CheckGame(game, mainland);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        var token = limit.Token;
        try
        {
            string tool = await GetToolAsync(token);
            await using var executable = File.Open(tool, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (executable.Length != ExpectedSize ||
                Convert.ToHexString(await SHA256.HashDataAsync(executable, token)) != ExpectedSha256)
                throw new InvalidDataException("本地 Yae 与已核对的版本不符，已停止采集。");

            // The upstream opt-out is shared by stand-alone Yae installations.
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Yae");
            Directory.CreateDirectory(data);
            string optOut = Path.Combine(data, "DISABLE_TELEMETRY");
            if (!File.Exists(optOut)) File.Create(optOut).Dispose();

            string run = Directory.CreateDirectory(Path.Combine(directory, "sessions", Guid.NewGuid().ToString("N"))).FullName;
            var start = new ProcessStartInfo(tool) { UseShellExecute = true, WorkingDirectory = run };
            start.ArgumentList.Add("--game");
            start.ArgumentList.Add(game);
            start.ArgumentList.Add("--target");
            start.ArgumentList.Add("7");
            token.ThrowIfCancellationRequested();
            using var process = Process.Start(start) ?? throw new InvalidOperationException("未能启动 Yae。");
            return new(await WaitForOutputAsync(run, process, token), Version, gameVersion);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("等待 Yae 超时，未导入数据。");
        }
    }

    private static async Task<byte[]> WaitForOutputAsync(string run, Process process, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            string[] results = Directory.GetFiles(run, "uiaf-*.json");
            if (results.Length > 1) throw new InvalidDataException("本次采集出现多份 UIAF，无法确定目标。");
            if (results.Length == 1)
            {
                var info = new FileInfo(results[0]);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > UiafCodec.MaxBytes)
                    throw new InvalidDataException("Yae 输出的文件无效。");
                byte[]? bytes = null;
                try
                {
                    if (info.Length > 0)
                    {
                        await using (var stream = info.Open(FileMode.Open, FileAccess.Read, FileShare.None))
                        {
                            if (stream.Length > UiafCodec.MaxBytes) throw new InvalidDataException("Yae 输出超过限制。");
                            bytes = new byte[stream.Length];
                            await stream.ReadExactlyAsync(bytes, token);
                        }
                    }
                }
                catch (IOException) when (!process.HasExited) { bytes = null; }
                if (bytes is not null)
                {
                    info.Delete();
                    return bytes;
                }
            }
            if (process.HasExited)
                throw new InvalidDataException("Yae 已退出，未取得新的成就文件。请查看采集器提示。");
            await Task.Delay(350, token);
        }
    }
}
