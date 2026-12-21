// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Services.Achievements;

public sealed record AchievementCapture(byte[] Uiaf, string CollectorVersion, string GameVersion);

public static class UiafCodec
{
    public const int MaxBytes = 4 * 1024 * 1024;
    private const long UnknownTime = 253402271999L;

    public static IReadOnlyList<AchievementRecord> Read(
        ReadOnlyMemory<byte> input, string targetUid, DateTimeOffset now,
        AchievementCapture? capture = null)
    {
        if (input.Length is 0 or > MaxBytes) throw new InvalidDataException("UIAF 为空或超过 4 MiB。");
        if (input.Span.StartsWith(Encoding.UTF8.Preamble)) input = input[3..];
        try
        {
            using var document = JsonDocument.Parse(input,
                new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array ||
                !info.TryGetProperty("export_app", out var app) || app.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(app.GetString()) ||
                !info.TryGetProperty("uiaf_version", out var version) || version.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("缺少 UIAF 的 info、导出应用、版本或 list。");

            string? format = version.GetString();
            if (format is not ("v1.1" or "v1.0"))
                throw new InvalidDataException("仅支持 UIAF v1.0 和 v1.1。");
            if (info.TryGetProperty("export_timestamp", out var exported) &&
                    (exported.ValueKind != JsonValueKind.Number || !exported.TryGetInt64(out long time) ||
                        time < 0 || time > UnknownTime) ||
                info.TryGetProperty("export_app_version", out var appVersion) && appVersion.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("UIAF 导出时间或应用版本无效。");
            if (capture is not null && (format != "v1.1" || app.GetString() != "YaeAchievement" ||
                !info.TryGetProperty("export_app_version", out var tool) ||
                tool.GetString() != capture.CollectorVersion))
                throw new InvalidDataException("采集器输出与本次启动的版本不符。");
            CheckUid(root, targetUid);
            CheckUid(info, targetUid);
            var results = new Dictionary<int, AchievementRecord>();
            foreach (JsonElement entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("成就条目不是有效的对象。");
                CheckUid(entry, targetUid);
                long id = Number(entry, "id");
                long current = Number(entry, "current");
                long timestamp = Number(entry, "timestamp");
                // v1.0 only carried completed achievements. It did not prove reward collection.
                long status = format == "v1.0" && !entry.TryGetProperty("status", out _)
                    ? (int)AchievementStatus.Finished : Number(entry, "status");
                if (id is <= 0 or > int.MaxValue || status is < 0 or > 3 ||
                    timestamp is < 0 or > UnknownTime)
                    throw new InvalidDataException("成就编号、状态或完成时间超出范围。");

                var record = new AchievementRecord((int)id, current, (AchievementStatus)status,
                    timestamp is 0 or UnknownTime ? null : DateTimeOffset.FromUnixTimeSeconds(timestamp),
                    now, capture is null ? DataOrigin.StandardImport : DataOrigin.LocalCollector,
                    capture?.CollectorVersion, capture?.GameVersion);
                if (!record.IsValid()) throw new InvalidDataException($"成就 #{id} 的进度、状态或时间不一致。");
                if (!results.TryAdd(record.Id, record) && !results[record.Id].SameProgress(record))
                    throw new InvalidDataException($"成就 #{id} 在同一份数据中出现不同记录，请核对后重试。");
            }
            return results.Values.OrderBy(r => r.Id).ToArray();
        }
        catch (JsonException)
        {
            throw new InvalidDataException("UIAF JSON 格式无效，或含有重复字段。");
        }
    }

    private static void CheckUid(JsonElement obj, string expected)
    {
        foreach (var field in obj.EnumerateObject())
        {
            if (!field.Name.Equals("uid", StringComparison.OrdinalIgnoreCase)) continue;
            var uid = field.Value;
            string? value = uid.ValueKind == JsonValueKind.String ? uid.GetString() :
                uid.ValueKind == JsonValueKind.Number && uid.TryGetInt64(out long number)
                    ? number.ToString(CultureInfo.InvariantCulture) : null;
            if (value != expected) throw new InvalidDataException("文件内 UID 与所选游戏账号不一致。");
        }
    }

    private static long Number(JsonElement row, string name) =>
        row.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number &&
        item.TryGetInt64(out long value) ? value : throw new InvalidDataException($"UIAF 条目的 {name} 必须是整数。");

    public static byte[] Write(IEnumerable<AchievementRecord> records, string appVersion, DateTimeOffset now)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteStartObject("info");
        writer.WriteString("export_app", "FurinaChronicle");
        writer.WriteString("export_app_version", appVersion);
        writer.WriteString("uiaf_version", "v1.1");
        writer.WriteNumber("export_timestamp", now.ToUnixTimeSeconds());
        writer.WriteEndObject();
        writer.WriteStartArray("list");
        int last = 0;
        foreach (var record in records.OrderBy(r => r.Id))
        {
            if (!record.IsValid() || record.Id == last) throw new InvalidDataException("存在无效或重复的成就记录。");
            last = record.Id;
            writer.WriteStartObject();
            writer.WriteNumber("id", record.Id);
            writer.WriteNumber("current", record.Current);
            writer.WriteNumber("status", (int)record.Status);
            writer.WriteNumber("timestamp", record.CompletedAt?.ToUnixTimeSeconds() ??
                (record.IsCompleted ? UnknownTime : 0));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }
}
