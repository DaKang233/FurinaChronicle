// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Infrastructure.Achievements;

public static class ArchonQuestAchievements
{
    // Bump when membership changes so existing Chronicle projections can be rebuilt.
    public const string Version = "archon-quests-7.3-v1";

    // Reviewed against Chapter (QuestType 0), MainQuest and Achievement at the catalog's pinned revision.
    // https://github.com/SnapHutaoRemasteringProject/Snap.Metadata/tree/2aec6530c1ea4975df06b0034af1f674aaa6d5c7/Genshin/CHS
    // Use achievement IDs only. Act endings can have different names, and individual steps also say 完成「…」.
    public static bool Contains(int id) => id is
        // 蒙德总章和序章
        84000 or 84001 or 84002 or 84003 or
        // 第一章
        84009 or 84010 or 84024 or 84033 or
        // 第二章（含序幕）
        84036 or 84045 or 84046 or 84052 or 84063 or
        // 间章
        84059 or 84066 or 84091 or 84344 or
        // 第三章
        84070 or 84074 or 84078 or 84081 or 84086 or 84095 or
        // 第四章
        84099 or 84303 or 84307 or 84311 or 84316 or 84320 or
        // 第五章（含幕间）
        84327 or 84326 or 84331 or 84334 or 84336 or 84341 or 84347 or
        // 空月之歌（含序奏）。第七幕的同名成就 84374 属于第二节，尚不能证明全幕完成。
        // 第十幕在剧情中更名为「虚空劫灰往世书」。
        // https://wiki.biligame.com/ys/你我交错的时空
        // https://wiki.biligame.com/ys/道成千壑，因果异灭
        84350 or 84354 or 84358 or 84361 or 84365 or 84373 or 84369 or 84381 or 84386 or 84390 or
        // 第七章
        84394 or 84398 or 84402 or 84406 or 84409 or 84415 or 84425 or 84421;
}
