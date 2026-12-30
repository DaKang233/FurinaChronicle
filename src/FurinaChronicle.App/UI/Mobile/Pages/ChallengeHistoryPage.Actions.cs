// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class ChallengeHistoryPage
{
    private bool validatePreviousSeason;

    private async void OnMoreClicked(object? sender, EventArgs e)
    {
        if (operation is not null) return;
        bool abyss = SelectedMode() == ChallengeMode.SpiralAbyss;
        string verify = AppLanguage.Text(abyss ? "Validate current season" : "Collect in test environment");
        string previous = AppLanguage.Text("Validate previous season");
        string? choice = await MobileSheet.ShowAsync(this, AppLanguage.Text("Validate in isolation"),
            new Label
            {
                Text = AppLanguage.Text("Fetch live results for testing without saving them to this archive."),
                Style = (Style)Application.Current!.Resources["MobileCaption"]
            },
            abyss ? [verify, previous] : [verify]);
        if (choice == verify || choice == previous)
        {
            validatePreviousSeason = choice == previous;
            OnValidateClicked(sender, e);
        }
    }

    private void SetSummary(string title, string period, string evidence)
    {
        ResultTitle.Text = title;
        Period.Text = period;
        Evidence.Text = evidence;
        ModeIcon.Source = SelectedMode() switch
        {
            ChallengeMode.ImaginariumTheater => "nav_rolecombat.png",
            ChallengeMode.StygianOnslaught => "nav_hardchallenge.png",
            _ => "nav_spiralabyss.png"
        };
        Summary.IsVisible = true;
    }
}
