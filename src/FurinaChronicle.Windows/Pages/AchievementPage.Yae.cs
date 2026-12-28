// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage
{
    private async Task<AchievementPlan?> CollectWithYaeAsync(CancellationToken token)
    {
        bool mainland = state.GameBiz == GenshinGameRoleIdentity.MainlandGameBiz;
        var game = await EmbeddedYaeDialog.ChooseAsync(this, gamePaths, files, mainland, state.EditTarget, false, token);
        if (game is null) return null;
        StatusText.Text = AppLanguage.Text("Waiting for Embedded Yae. Enter the world with the selected character.");
        var capture = await yae.CollectAchievementsAsync(game, mainland, token);
        return await state.PreviewCaptureAsync(capture, token);
    }
}
