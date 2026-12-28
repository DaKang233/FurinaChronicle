// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Inventory;
using Microsoft.UI.Xaml;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class BagHistoryPage
{
    private async Task<IBagCaptureSource?> ConfirmCaptureAsync(BagCollectionTarget target)
    {
        bool mainland = target.Account.RoleIdentity!.NaturalIdentity.GameBiz == GenshinGameRoleIdentity.MainlandGameBiz;
        string destination = Format($"Save to archive “{target.Archive.Name}”") + Environment.NewLine +
            BagHistoryState.AccountLabel(target.Account);
        string? game = await EmbeddedYaeDialog.ChooseAsync(this, gamePaths, files, mainland, destination, true, active!.Token);
        if (game is null) return null;
        StatusLabel.Text = Text("Waiting for Embedded Yae. Click to enter with the selected character.");
        PrepareButton.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Visible;
        CancelButton.IsEnabled = true;
        return yae.ForBag(game);
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        active?.Cancel();
    }
}
