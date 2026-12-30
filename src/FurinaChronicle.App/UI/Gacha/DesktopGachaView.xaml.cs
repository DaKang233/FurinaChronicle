// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Localization;
using System.ComponentModel;

namespace FurinaChronicle.App.UI.Gacha;

public partial class DesktopGachaView : ContentView
{
    private const double MinimumAnalysisViewportHeight = 360;
    private const double MaximumAnalysisViewportHeight = 900;
    private const double AnalysisViewportHeightRatio = 0.65;
    // The detail table needs the record list to stay usable, so the analysis
    // host grows (and the outer page scrolls) while 明细表格 is the active tab.
    private const double DetailViewportHeightRatio = 0.88;
    private const double MinimumDetailViewportHeight = 480;

    private bool? loadedArchiveScope;
    private double lastPageHeight;
    private GachaPageViewModel ViewModel { get; }

    public DesktopGachaView(GachaPageViewModel viewModel, EventHandler onDataActions)
    {
        ViewModel = viewModel;
        InitializeComponent();
        DataActions.Clicked += onDataActions;
        SystemPicker.ItemsSource = new[]
        {
            AppLanguage.Text("Genshin Impact · Wish"),
            AppLanguage.Text("Genshin Impact · Ode"),
        };
        BindingContext = viewModel;
        viewModel.Analysis.PropertyChanged += OnAnalysisPropertyChanged;
        LoadScopePage(viewModel.Analysis.IsArchiveMode);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height <= 0)
        {
            return;
        }

        lastPageHeight = height;
        ApplyAnalysisViewportHeight();
    }

    private void ApplyAnalysisViewportHeight()
    {
        if (lastPageHeight <= 0)
        {
            return;
        }

        bool detailMode = ViewModel.Analysis.IsDetailsVisible;
        double ratio = detailMode
            ? DetailViewportHeightRatio
            : AnalysisViewportHeightRatio;
        double minimum = detailMode
            ? MinimumDetailViewportHeight
            : MinimumAnalysisViewportHeight;
        // Never request more than the page itself plus its scrolling margin;
        // the outer ScrollView owns whatever surrounds the analysis host.
        double maximum = Math.Max(
            minimum,
            Math.Min(
                MaximumAnalysisViewportHeight,
                lastPageHeight));
        double viewportHeight = Math.Clamp(
            lastPageHeight * ratio,
            Math.Min(minimum, maximum),
            maximum);
        if (Math.Abs(GachaScopePageHost.HeightRequest - viewportHeight) >= 1)
        {
            // The fixed viewport keeps nested CollectionView controls bounded
            // while the outer ScrollView handles the whole page.
            GachaScopePageHost.HeightRequest = viewportHeight;
        }
    }

    private void OnAnalysisPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GachaAnalysisViewModel.IsArchiveMode))
        {
            LoadScopePage(ViewModel.Analysis.IsArchiveMode);
        }

        if (e.PropertyName == nameof(GachaAnalysisViewModel.IsDetailsVisible))
        {
            ApplyAnalysisViewportHeight();
            if (ViewModel.Analysis.IsDetailsVisible)
            {
                _ = BringAnalysisHostIntoViewAsync();
            }
        }
    }

    private async Task BringAnalysisHostIntoViewAsync()
    {
        try
        {
            // The record table is the primary content of its section. Bringing
            // the analysis host to the top of the page keeps the record list
            // and the record actions reachable on narrow screens (D3).
            await Task.Yield();
            await MainThread.InvokeOnMainThreadAsync(() =>
                PageScroll.ScrollToAsync(
                    GachaScopePageHost,
                    ScrollToPosition.Start,
                    animated: true));
        }
        catch (Exception)
        {
            // Scrolling is best effort and must never break navigation.
        }
    }

    private void LoadScopePage(bool archiveMode)
    {
        if (loadedArchiveScope == archiveMode &&
            GachaScopePageHost.Content is not null)
        {
            return;
        }

        ReleaseScopePage();
        ContentView page = archiveMode
            ? new ArchiveGachaView()
            : new AccountGachaView();
        page.BindingContext = ViewModel.Analysis;
        GachaScopePageHost.Content = page;
        loadedArchiveScope = archiveMode;
    }

    private void ReleaseScopePage()
    {
        if (GachaScopePageHost.Content is not ContentView oldPage)
        {
            return;
        }

        oldPage.BindingContext = null;
        GachaScopePageHost.Content = null;
        loadedArchiveScope = null;
    }

    private async void OnArchiveSelectionChanged(
        object? sender,
        EventArgs e)
    {
        if (sender is not Picker picker)
        {
            return;
        }

        await ViewModel.SelectArchiveAsync(
            picker.SelectedItem as PlayerArchive);
    }

    private async void OnSystemSelectionChanged(object? sender, EventArgs e)
    {
        if (BindingContext is not GachaPageViewModel model ||
            sender is not Picker picker || picker.SelectedIndex is not (0 or 1) ||
            picker.SelectedIndex == model.Analysis.SystemIndex) return;

        await model.SelectSystemAsync(picker.SelectedIndex == 1 ? GachaSystem.Ode : GachaSystem.Prayer);
        if (picker.SelectedIndex != model.Analysis.SystemIndex)
            picker.SelectedIndex = model.Analysis.SystemIndex;
    }

    private async void OnAccountSelectionChanged(
        object? sender,
        EventArgs e)
    {
        if (sender is not Picker picker)
        {
            return;
        }

        await ViewModel.SelectAccountAsync(
            picker.SelectedItem as GameAccount);
    }
}
