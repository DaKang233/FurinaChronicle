// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using AndroidX.Core.View;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Ai;

namespace FurinaChronicle.App.Ai;

public sealed partial class AiAnalysisPage
{
    private bool openingChat;
    private bool keyboardUpdatePending;
    private readonly ScrollView introduction = new();
    private readonly ScrollView notices = new() { MaximumHeightRequest = 152 };
    private readonly Button attach = new() { Text = "+", AutomationId = "AiAttachments" };
    private readonly Button primarySuggestion = new();
    private readonly Button jump = new() { Text = "↓" };
    private readonly Label welcome = new() { HorizontalTextAlignment = TextAlignment.Center };

    private void BuildMobileChat()
    {
        Style = MobileStyle("MobilePage");
        var bar = new Grid
        {
            Padding = new Thickness(14, 0, 8, 0),
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) }
        };
        title.Style = MobileStyle("MobileHeading");
        title.FontSize = 18;
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        bar.Add(title);
        bar.Add(ChatButton(AppLanguage.Text("Chats"), ChatsAsync), 1);
        bar.Add(ChatButton(AppLanguage.Text("New"), () => state.Session.NewConversationAsync()), 2);
        var menu = ChatButton("•••", MenuAsync);
        menu.WidthRequest = 48;
        menu.FontAutoScalingEnabled = false;
        SemanticProperties.SetDescription(menu, AppLanguage.Text("Chat actions"));
        bar.Add(menu, 3);
        Shell.SetTitleView(this, bar);

        var root = new Grid
        {
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
            MaximumWidthRequest = 900
        };
        var model = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
            Padding = new Thickness(16, 0, 10, 0)
        };
        contextLabel.Style = MobileStyle("MobileNote");
        contextLabel.VerticalOptions = LayoutOptions.Center;
        contextLabel.MaxLines = 2;
        contextLabel.LineBreakMode = LineBreakMode.TailTruncation;
        model.Add(contextLabel);
        model.Add(ChatButton(AppLanguage.Text("Model"), OpenModelAsync), 1);
        root.Add(model);

        var main = new Grid();
        main.Add(transcriptHost);
        var intro = new VerticalStackLayout
        {
            Padding = 24, Spacing = 14, VerticalOptions = LayoutOptions.Center, MaximumWidthRequest = 460
        };
        intro.Add(new Border
        {
            Style = MobileStyle("MobileHero"), WidthRequest = 76, HeightRequest = 76,
            HorizontalOptions = LayoutOptions.Center,
            Content = new Image { Source = "mobile_chat_white.png", Margin = 18, Aspect = Aspect.AspectFit }
        });
        welcome.Style = MobileStyle("MobileHeading");
        intro.Add(welcome);
        intro.Add(new Label
        {
            Text = AppLanguage.Text("Attach a file or select archive records with +. You can review everything before sending."),
            Style = MobileStyle("MobileNote"), HorizontalTextAlignment = TextAlignment.Center
        });
        primarySuggestion.Style = MobileStyle("MobileTonal");
        primarySuggestion.HorizontalOptions = LayoutOptions.Center;
        primarySuggestion.Clicked += async (_, _) => await UiAsync(WelcomeActionAsync);
        intro.Add(primarySuggestion);
        introduction.Content = intro;
        main.Add(introduction);
        jump.Style = MobileStyle("MobileTonal");
        jump.VerticalOptions = LayoutOptions.End;
        jump.HorizontalOptions = LayoutOptions.End;
        jump.Margin = 10;
        jump.WidthRequest = 48;
        jump.Clicked += async (_, _) => await UiAsync(ScrollTranscriptToBottomAsync);
        SemanticProperties.SetDescription(jump, AppLanguage.Text("Jump to latest message"));
        main.Add(jump);
        root.Add(main, 0, 1);

        status.Style = MobileStyle("MobileCaption");
        var info = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(16, 4) };
        info.Add(attachments);
        info.Add(imageConsentRow);
        info.Add(status);
        notices.Content = info;
        root.Add(notices, 0, 2);

        var controls = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 5
        };
        attach.Style = MobileStyle("MobileTonal");
        attach.FontSize = 23;
        attach.WidthRequest = 48;
        attach.VerticalOptions = LayoutOptions.End;
        SemanticProperties.SetDescription(attach, AppLanguage.Text("Add attachment"));
        attach.Clicked += async (_, _) => await UiAsync(AttachAsync);
        controls.Add(attach);
        composer.Placeholder = AppLanguage.Text("Write a message");
        composer.FontSize = 15;
        composer.HeightRequest = -1;
        composer.MinimumHeightRequest = 48;
        composer.MaximumHeightRequest = 124;
        composer.AutoSize = EditorAutoSizeOption.TextChanges;
        composer.VerticalTextAlignment = TextAlignment.Center;
        composer.HandlerChanged += (_, _) =>
        {
            if (composer.Handler?.PlatformView is not Android.Views.View editor) return;
            var listener = new ComposerInsetsListener(QueueKeyboardUpdate);
            ViewCompat.SetOnApplyWindowInsetsListener(editor, listener);
            ViewCompat.SetWindowInsetsAnimationCallback(editor, listener);
        };
        composer.HandlerChanging += (_, e) =>
        {
            if (e.OldHandler?.PlatformView is not Android.Views.View editor) return;
            ViewCompat.SetWindowInsetsAnimationCallback(editor, null);
            ViewCompat.SetOnApplyWindowInsetsListener(editor, null);
        };
        controls.Add(composer, 1);
        send.Style = MobileStyle("MobileButton");
        stop.Style = MobileStyle("MobileDanger");
        send.VerticalOptions = stop.VerticalOptions = LayoutOptions.End;
        controls.Add(send, 2);
        controls.Add(stop, 2);
        root.Add(new Border
        {
            Style = MobileStyle("MobileCard"), Content = controls,
            Padding = 7, Margin = new Thickness(10, 4, 10, 8)
        }, 0, 3);
        root.HandlerChanged += (_, _) =>
        {
            if (root.Handler?.PlatformView is Android.Views.View view)
                view.LayoutChange += OnNativeLayout;
        };
        root.HandlerChanging += (_, e) =>
        {
            if (e.OldHandler?.PlatformView is Android.Views.View view)
                view.LayoutChange -= OnNativeLayout;
        };
        root.Loaded += (_, _) => QueueKeyboardUpdate();
        Content = root;

        void OnNativeLayout(object? sender, Android.Views.View.LayoutChangeEventArgs args) =>
            QueueKeyboardUpdate();

        void QueueKeyboardUpdate()
        {
            if (keyboardUpdatePending) return;
            keyboardUpdatePending = true;
            Dispatcher.Dispatch(() =>
            {
                keyboardUpdatePending = false;
                if (!entered || composer.Handler?.PlatformView is not Android.Views.View editor) return;
                var insets = ViewCompat.GetRootWindowInsets(editor);
                int keyboard = insets is null ? 0 : KeyboardHeight(insets);
                double overlap = KeyboardOverlap(root, keyboard);
                if (Math.Abs(root.Padding.Bottom - overlap) > 0.25)
                    root.Padding = new Thickness(0, 0, 0, overlap);
                double available = root.Height - overlap;
                notices.MaximumHeightRequest = Math.Clamp(available * 0.24, 54, 152);
                composer.MaximumHeightRequest = Math.Clamp(available * 0.20, 48, 124);
                bool typing = insets is null ? composer.IsSoftInputShowing() : keyboard > 0;
                model.IsVisible = !typing;
                jump.IsVisible = !typing && transcriptHost.IsVisible;
                if (Shell.GetTabBarIsVisible(this) != typing) return;

                // Let the IME resize finish before Shell changes its bottom inset.
                Shell.SetTabBarIsVisible(this, !typing);
                if (Platform.CurrentActivity?.Window?.DecorView is { } window)
                {
                    window.RequestApplyInsets();
                    window.RequestLayout();
                }
            });
        }
    }

    // A full-screen IME can take over editing without resizing the chat page.
    private static int KeyboardHeight(WindowInsetsCompat insets)
    {
        int ime = WindowInsetsCompat.Type.Ime();
        return insets.IsVisible(ime) ? insets.GetInsets(ime)?.Bottom ?? 0 : 0;
    }

    // After rotation Android may resize the window, the content, or neither.
    // Only compensate for the part of this grid still covered by the keyboard.
    private static double KeyboardOverlap(Grid root, int keyboard)
    {
        if (keyboard <= 0 || root.Handler?.PlatformView is not Android.Views.View view ||
            view.RootView is not { Height: > 0 } window || view.Height <= 0)
            return 0;

        int[] origin = new int[2];
        view.GetLocationInWindow(origin);
        int covered = Math.Clamp(origin[1] + view.Height - (window.Height - keyboard), 0, keyboard);
        float density = view.Resources?.DisplayMetrics?.Density ?? 1f;
        // During rotation the previous orientation's IME may be taller than this page.
        const double minimumInputHeight = 48 + 2 * 7 + 4 + 8;
        return Math.Min(covered / density, Math.Max(0, root.Height - minimumInputHeight));
    }

    private sealed class ComposerInsetsListener(Action update)
        : WindowInsetsAnimationCompat.Callback(DispatchModeContinueOnSubtree), IOnApplyWindowInsetsListener
    {
        private int height = -1;

        public override WindowInsetsCompat? OnProgress(WindowInsetsCompat? insets,
            IList<WindowInsetsAnimationCompat>? runningAnimations) => insets;

        public override void OnEnd(WindowInsetsAnimationCompat? animation) => update();

        public WindowInsetsCompat? OnApplyWindowInsets(Android.Views.View? view, WindowInsetsCompat? insets)
        {
            if (insets is null) return null;
            int current = KeyboardHeight(insets);
            if (height != current)
            {
                height = current;
                update();
            }
            return insets;
        }
    }

    private static Style MobileStyle(string key) => (Style)Application.Current!.Resources[key];

    private Button ChatButton(string text, Func<Task> action)
    {
        var button = Button(text, action);
        button.Style = MobileStyle("MobileQuiet");
        return button;
    }

    private void RenderMobileChat(AiAnalysisSession session)
    {
        var hasMessages = session.Turns.Count > 0;
        if (session.Context is { } context)
        {
            contextLabel.Text += " · " + (context.IncludesUids
                ? AppLanguage.Text("Confirm each send that includes archive UIDs")
                : AppLanguage.Text("UIDs excluded"));
        }
        introduction.IsVisible = !hasMessages;
        transcriptHost.IsVisible = hasMessages;
        jump.IsVisible = hasMessages && Shell.GetTabBarIsVisible(this);
        if (hasMessages && entered && !openingChat && !richTranscriptRequested)
            _ = PrepareRichTranscriptAsync();
        attach.IsEnabled = !state.IsBusy;
        stop.IsVisible = state.IsBusy && !openingChat;
        send.IsVisible = !stop.IsVisible;
        primarySuggestion.IsEnabled = !state.IsBusy;
        welcome.Text = session.Context is null ? AppLanguage.Text("What would you like to explore?") : AppLanguage.Text("Archive data attached");
        primarySuggestion.Text = string.IsNullOrWhiteSpace(session.Settings.Model) || session.SelectionMissing
            ? AppLanguage.Text("AI settings")
            : session.Context is null ? AppLanguage.Text("Attach archive data") : AppLanguage.Text("View data and evidence");
        status.IsVisible = !string.IsNullOrWhiteSpace(status.Text) &&
            status.Text.Trim() != AppLanguage.Text("Start a chat or attach archive data for game analysis.");
        notices.IsVisible = status.IsVisible || session.PendingAttachments.Count > 0;
    }

    private Task OpenModelAsync() => string.IsNullOrWhiteSpace(state.Session.Settings.Model)
        ? OpenAiSettingsAsync() : ModelsAsync();

    private Task WelcomeActionAsync()
    {
        if (state.Session.SelectionMissing || string.IsNullOrWhiteSpace(state.Session.Settings.Model)) return OpenAiSettingsAsync();
        return state.Session.Context is null ? DataAsync() : EvidenceAsync();
    }

    private Task OpenAiSettingsAsync()
    {
        if (state.IsBusy) throw new AiAnalysisException(AppLanguage.Text("Stop generation or wait for it to finish."));
        return Handler?.MauiContext?.Services is { } services
            ? Navigation.PushAsync(new AiSettingsPage(services.GetRequiredService<AiSettingsState>()))
            : Task.CompletedTask;
    }

    private static View MobileMessageReview(AiSendDraft draft)
    {
        var formats = new MobileSegments();
        var preview = TextView(string.Empty);
        preview.HeightRequest = 216;
        preview.FontSize = 13;
        preview.VerticalTextAlignment = TextAlignment.Start;

        void ResetScroll()
        {
            if (preview.Handler?.PlatformView is Android.Widget.EditText text)
            {
                text.SetSelection(0);
                text.ScrollTo(0, 0);
            }
        }

        preview.Loaded += (_, _) =>
        {
            if (preview.Handler?.PlatformView is not Android.Widget.EditText text) return;
            text.VerticalScrollBarEnabled = true;
            text.Touch += (_, args) =>
            {
                var action = args.Event?.ActionMasked;
                bool scrolling = action is Android.Views.MotionEventActions.Down or Android.Views.MotionEventActions.Move;
                text.Parent?.RequestDisallowInterceptTouchEvent(scrolling &&
                    (text.CanScrollVertically(-1) || text.CanScrollVertically(1)));
                args.Handled = false;
            };
            ResetScroll();
        };
        formats.Configure(index =>
        {
            preview.Text = index == 0 ? AiConversationText.ReviewMessages(draft) : draft.Preview;
            ResetScroll();
        }, AppLanguage.Text("Message text"), AppLanguage.Text("Raw JSON"));
        return new VerticalStackLayout { Spacing = 6, Children = { formats, preview } };
    }

    private async Task AttachAsync()
    {
        composer.Unfocus();
        string file = AppLanguage.Text("File or image");
        string data = AppLanguage.Text("Archive data");
        string? choice = await MobileSheet.ShowAsync(this, AppLanguage.Text("Add attachment"),
            new Label { Text = AppLanguage.Text("Attaching or replacing archive data starts a new chat. The current chat is kept.") },
            [file, data]);
        if (choice == file) await FileAsync();
        else if (choice == data) await DataAsync();
    }

    private async Task<string?> MobileMenuAsync()
    {
        composer.Unfocus();
        string settings = AppLanguage.Text("AI settings");
        string delete = AppLanguage.Text("Delete chat");
        string? choice = await MobileSheet.ShowAsync(this, AppLanguage.Text("Chat actions"),
            new Label { Text = state.Session.Title, FontSize = 14 },
            [settings, AppLanguage.Text("View data and evidence"), AppLanguage.Text("Rename"),
             AppLanguage.Text("Pin or unpin"), AppLanguage.Text("Copy all"), AppLanguage.Text("Export Markdown"), delete], delete);
        if (choice == settings) await OpenAiSettingsAsync();
        return choice;
    }
}
