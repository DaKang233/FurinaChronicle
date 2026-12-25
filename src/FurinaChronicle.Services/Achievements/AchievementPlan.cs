// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Services.Achievements;

public interface IAchievementStore
{
    Task<IReadOnlyList<AchievementRecord>> ReadAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AchievementCorrection>> ReadCorrectionsAsync(Guid accountId, int achievementId,
        CancellationToken cancellationToken = default);
    Task ApplyAsync(AchievementPlan plan, CancellationToken cancellationToken = default);
}

public sealed record AchievementChange(AchievementRecord? Before, AchievementRecord After);

public sealed class AchievementPlan
{
    private readonly GameAccount target;
    private readonly string targetLabel;
    private readonly IReadOnlyList<AchievementRecord> observations;

    private AchievementPlan(GameAccount account, string label, IReadOnlyList<AchievementRecord> existing,
        IReadOnlyList<AchievementRecord> incoming, bool replaceManual = false)
    {
        target = account;
        targetLabel = label;
        observations = incoming;
        ArchiveId = account.PlayerArchiveId;
        AccountId = account.Id;
        Role = account.RoleIdentity?.NaturalIdentity ?? throw new InvalidOperationException("请先补全账号身份。");
        if (ArchiveId == Guid.Empty || AccountId == Guid.Empty ||
            Role.GameBiz is not (GenshinGameRoleIdentity.MainlandGameBiz or GenshinGameRoleIdentity.GlobalGameBiz))
            throw new InvalidOperationException("请选择原神游戏账号。");
        Baseline = existing.OrderBy(r => r.Id).ToList().AsReadOnly();
        var index = existing.ToDictionary(r => r.Id);
        List<AchievementChange> changes = [];
        List<int> conflicts = [];
        List<int> manual = [];
        Origin = incoming.FirstOrDefault()?.Origin ?? DataOrigin.StandardImport;
        foreach (var record in incoming)
        {
            if (!index.TryGetValue(record.Id, out var previous))
                changes.Add(new(null, record));
            else if (record.SameProgress(previous)) Unchanged++;
            else if (Origin == DataOrigin.UserEntered) changes.Add(new(previous, record));
            else if (previous.Origin == DataOrigin.UserEntered)
            {
                manual.Add(record.Id);
                if (replaceManual) changes.Add(new(previous, record));
                else conflicts.Add(record.Id);
            }
            else if (record.Advances(previous)) changes.Add(new(previous, record));
            else conflicts.Add(record.Id);
        }
        Changes = changes.AsReadOnly();
        Conflicts = conflicts.AsReadOnly();
        Added = changes.Count(change => change.Before is null);
        ManualConflicts = replaceManual ? [] : manual.AsReadOnly();
        string manualNotice = manual.Count == 0 ? "" :
            $"\n{(replaceManual ? "将用导入值替换" : "默认保留")} {manual.Count} 项手动记录（ID {string.Join("、", manual.Take(12))}{(manual.Count > 12 ? " 等" : "")}）。";
        string ids = conflicts.Count == 0 ? "" : $"\n保留本地成就 ID：{string.Join("、", conflicts.Take(12))}" +
            (conflicts.Count > 12 ? " 等" : "");
        Confirmation = $"目标档案与账号\n{label}\n\n请确认数据属于该账号。UIAF 标准不要求提供 UID。" +
            $"\n新增 {Added} 项，更新 {Updated} 项，相同 {Unchanged} 项，冲突保留 {conflicts.Count} 项。{manualNotice}{ids}" +
            "\n未包含的成就保持原样。本次导入不支持撤销。";
        if (Origin == DataOrigin.UserEntered)
            Confirmation = $"{label}\n手动记录成就 #{incoming[0].Id}。";
    }

    public Guid ArchiveId { get; }
    public Guid AccountId { get; }
    public GameRoleNaturalIdentity Role { get; }
    public DataOrigin Origin { get; }
    public IReadOnlyList<AchievementRecord> Baseline { get; }
    public IReadOnlyList<AchievementChange> Changes { get; }
    public IReadOnlyList<int> Conflicts { get; }
    public IReadOnlyList<int> ManualConflicts { get; }
    public int Added { get; }
    public int Updated => Changes.Count - Added;
    public int Unchanged { get; }
    public bool CanApply => Changes.Count != 0;
    public string Confirmation { get; }
    public string? ImportProvider { get; private set; }

    public static async Task<AchievementPlan> PrepareExternalAsync(IAchievementStore store, GameAccount account,
        string provider, IReadOnlyList<AchievementRecord> records, CancellationToken token)
    {
        if (provider is not ("胡桃" or "FufuLauncher" or "Starward") ||
            records.Any(row => row.Origin != DataOrigin.StandardImport || !row.IsValid()) ||
            records.DistinctBy(row => row.Id).Count() != records.Count)
            throw new InvalidDataException("外部成就记录无效。");
        var existing = await store.ReadAsync(account.Id, token);
        return new(account, provider, existing, records.ToArray()) { ImportProvider = provider };
    }

    public AchievementPlan ReplaceManualConflicts() =>
        ManualConflicts.Count == 0 ? this : new(target, targetLabel, Baseline, observations, replaceManual: true);

    public static AchievementPlan PrepareEdit(GameAccount account, string label,
        IReadOnlyList<AchievementRecord> baseline, AchievementRecord edit)
    {
        if (edit.Origin != DataOrigin.UserEntered || !edit.IsValid())
            throw new InvalidDataException("手动记录的状态、进度或完成时间无效。");
        return new(account, label, baseline, [edit]);
    }

    public static async Task<AchievementPlan> PrepareAsync(IAchievementStore store, GameAccount account,
        string targetLabel, byte[] input, DateTimeOffset now, CancellationToken cancellationToken = default,
        AchievementCapture? capture = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var records = UiafCodec.Read(capture?.Uiaf ?? input, account.Uid, now, capture);
        var existing = await store.ReadAsync(account.Id, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(account, targetLabel, existing, records);
    }
}
