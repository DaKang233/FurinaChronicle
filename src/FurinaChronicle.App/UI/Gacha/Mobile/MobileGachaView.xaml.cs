// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.App.UI.Gacha;

public partial class MobileGachaView : ContentView
{
    private readonly GachaPageViewModel model;
    private readonly EventHandler showActions;
    private GachaAnalysisViewModel Analysis => model.Analysis;
    private bool scopeOpen;

    public MobileGachaView(GachaPageViewModel viewModel, EventHandler onDataActions)
    {
        model = viewModel;
        showActions = onDataActions;
        InitializeComponent();
        BindingContext = model;
        model.PropertyChanged += OnChanged;
        Analysis.PropertyChanged += OnChanged;
        UpdateScope();
        UpdateSystem();
        ShowSection();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        bool wide = width >= 560;
        if (wide == (Grid.GetColumn(Tabs) == 1)) return;
        Grid.SetColumnSpan(ScopeBar, wide ? 1 : 2);
        Grid.SetColumnSpan(Tabs, wide ? 1 : 2);
        Grid.SetColumn(Tabs, wide ? 1 : 0);
        Grid.SetRow(Tabs, wide ? 0 : 1);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GachaAnalysisViewModel.IsBusy):
                BusyPanel.IsVisible = model.IsBusy || Analysis.IsBusy;
                if (Analysis.IsBusy) TryGoBack();
                else UpdateScope();
                break;
            case nameof(GachaAnalysisViewModel.IsOde):
                UpdateSystem();
                break;
            case nameof(GachaAnalysisViewModel.CurrentSection):
                ShowSection();
                break;
            case nameof(GachaAnalysisViewModel.IsArchiveMode):
            case nameof(GachaPageViewModel.SelectedArchive):
            case nameof(GachaPageViewModel.SelectedAccount):
            case nameof(GachaAnalysisViewModel.ScopeDescription):
                UpdateScope();
                break;
        }
    }

    private void UpdateScope()
    {
        ArchiveName.Text = model.SelectedArchive?.Name ?? AppLanguage.Text("No archive selected");
        if (Analysis.IsArchiveMode)
            AccountName.Text = AppLanguage.Format($"{Analysis.AccountFilters.Count(filter => filter.IsSelected)} accounts combined");
        else if (model.SelectedAccount is { } account)
        {
            ArchiveName.Text += $" · {ManagementTexts.RegionLabel(account.ServerRegion)}";
            AccountName.Text = $"UID {account.Uid}";
        }
        else
            AccountName.Text = AppLanguage.Text("Select an account");
        SemanticProperties.SetDescription(Scope, $"{AppLanguage.Text("Viewing scope")} · {ArchiveName.Text} · {AccountName.Text}");
    }

    private void UpdateSystem()
    {
        SetActive(Prayer, !Analysis.IsOde);
        SetActive(Ode, Analysis.IsOde);

        static void SetActive(Button button, bool active)
        {
            button.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
            button.SetAppThemeColor(BackgroundColorProperty,
                active ? Color.FromArgb("#5C43BD") : Colors.Transparent,
                active ? Color.FromArgb("#C9B7FF") : Colors.Transparent);
            button.SetAppThemeColor(Button.TextColorProperty,
                active ? Colors.White : Color.FromArgb("#58546B"),
                Color.FromArgb(active ? "#2A1758" : "#C8C4D8"));
        }
    }

    private void ShowSection()
    {
        if (Section.Content is View previous) previous.BindingContext = null;
        Analysis.PrepareForSection(Analysis.CurrentSection);
        View section = Analysis.CurrentSection switch
        {
            GachaAnalysisSection.Overview => new MobileGachaOverview(showActions),
            GachaAnalysisSection.Details => new DetailView(),
            GachaAnalysisSection.History => new HistoryView(),
            GachaAnalysisSection.Calendar => new ScrollView { Content = new CalendarView() },
            GachaAnalysisSection.Items => new MobileGachaItems(),
            _ => throw new ArgumentOutOfRangeException()
        };
        section.BindingContext = Analysis;
        Section.Content = section;
    }

    private async void OnScopeClicked(object? sender, EventArgs e)
    {
        if (scopeOpen || model.IsBusy || Analysis.IsBusy) return;
        scopeOpen = true;
        try
        {
            var picker = new MobileGachaScope(model);
            string apply = AppLanguage.Text("Apply");
            string[] choices = model.Archives.Count > 0 ? [apply] : [];
            if (await MobileSheet.ShowAsync(this, AppLanguage.Text("Viewing scope"), picker, choices, validate: picker.Validate) == apply)
                await picker.ApplyAsync();
        }
        finally
        {
            scopeOpen = false;
        }
    }

    private async void OnPrayer(object? sender, EventArgs e) => await model.SelectSystemAsync(GachaSystem.Prayer);
    private async void OnOde(object? sender, EventArgs e) => await model.SelectSystemAsync(GachaSystem.Ode);

    internal bool TryGoBack() => Section.Content is HistoryView history && history.TryGoBack();
}
