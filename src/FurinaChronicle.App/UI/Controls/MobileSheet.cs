// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
#if ANDROID
using Google.Android.Material.BottomSheet;
using Microsoft.Maui.Platform;
#endif

namespace FurinaChronicle.App.UI.Controls;

internal static class MobileSheet
{
    public static async Task<string?> ShowAsync(
        VisualElement owner, string title, View content, string[]? actions = null, string? destructiveAction = null,
        Func<bool>? validate = null, string? closeAutomationId = null)
    {
#if ANDROID
        if (owner.Handler?.MauiContext is not { } context || Platform.CurrentActivity is not { } activity)
            return null;

        using var dialog = new BottomSheetDialog(activity);
        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? choice = null;
        var layout = new VerticalStackLayout { Padding = new Thickness(20, 10, 20, 32), Spacing = 8 };
        layout.Add(new BoxView
        {
            WidthRequest = 36, HeightRequest = 4, CornerRadius = 2,
            Color = Color.FromArgb("#888A8598"), HorizontalOptions = LayoutOptions.Center
        });
        layout.Add(new Label { Text = title, FontSize = 20, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 8) });
        layout.Add(content);
        actions ??= [];
        foreach (string action in actions)
        {
            var button = new Button { Text = action, Style = (Style)Application.Current!.Resources["MobileButton"] };
            if (action == destructiveAction)
            {
                button.SetAppThemeColor(VisualElement.BackgroundColorProperty,
                    Color.FromArgb("#FCE9E9"), Color.FromArgb("#4A2528"));
                button.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb("#A31D26"), Color.FromArgb("#FFB4AB"));
            }
            else if (action != actions[0])
            {
                button.SetAppThemeColor(VisualElement.BackgroundColorProperty,
                    Color.FromArgb("#EFECFC"), Color.FromArgb("#37314C"));
                button.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb("#422996"), Color.FromArgb("#E3DAFF"));
            }
            button.Clicked += (_, _) =>
            {
                if (action == actions[0] && validate?.Invoke() == false) return;
                choice = action;
                dialog.Dismiss();
            };
            layout.Add(button);
        }
        var close = new Button
        {
            Text = actions.Length == 0 ? AppLanguage.Text("Close") : AppLanguage.Text("Cancel"),
            BackgroundColor = Colors.Transparent, MinimumHeightRequest = 48
        };
        if (closeAutomationId is not null) close.AutomationId = closeAutomationId;
        close.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#4B485B"), Color.FromArgb("#D7D4E3"));
        close.Clicked += (_, _) => dialog.Dismiss();
        layout.Add(close);

        var scroll = new ScrollView { Content = layout };
        dialog.SetContentView(scroll.ToPlatform(context));
        void OnDismiss(object? sender, EventArgs e) => dismissed.TrySetResult();
        void OnUnloaded(object? sender, EventArgs e) => dialog.Dismiss();
        dialog.DismissEvent += OnDismiss;
        owner.Unloaded += OnUnloaded;
        try
        {
            dialog.Show();
            dialog.Window?.SetSoftInputMode(Android.Views.SoftInput.AdjustResize);
            dialog.Behavior.SkipCollapsed = true;
            dialog.Behavior.State = BottomSheetBehavior.StateExpanded;
            await dismissed.Task;
            return choice;
        }
        finally
        {
            owner.Unloaded -= OnUnloaded;
            dialog.DismissEvent -= OnDismiss;
            if (dialog.IsShowing) dialog.Dismiss();
            scroll.DisconnectHandlers();
        }
#else
        return await Task.FromResult<string?>(null);
#endif
    }
}
