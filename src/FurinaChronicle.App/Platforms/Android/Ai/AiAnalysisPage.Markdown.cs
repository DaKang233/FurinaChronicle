// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Markdown;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Services.Ai;

namespace FurinaChronicle.App.Ai;

public sealed partial class AiAnalysisPage
{
    private readonly AiMarkdownTranscript markdownTranscript = new(30);
    private MarkdownTranscriptView? richTranscript;
    private Guid? publishedConversation;
    private bool? publishedDarkTheme;
    private long revealAtRevision;
    private MarkdownUpdateQueue? watchedUpdates;

    private bool richTranscriptRequested;

    private async Task PrepareRichTranscriptAsync()
    {
        richTranscriptRequested = true;
        try
        {
            // Initialize the bundled fonts, styles and Markdown pipeline off the UI thread.
            await Task.Run(static () =>
            {
                _ = MarkdownWebDocument.PollingHtml;
                _ = MarkdownHtml.Render(string.Empty);
            });
            if (entered && richTranscriptRequested && state.Session.Turns.Count > 0)
                OpenRichTranscript();
        }
        catch (Exception)
        {
            // The native transcript stays available if the rich renderer cannot start.
            CloseRichTranscript();
        }
    }

    private void OpenRichTranscript()
    {
        if (richTranscript is not null)
        {
            return;
        }

        var view = new MarkdownTranscriptView
        {
            AutomationId = "AiMarkdownMessages",
            Opacity = 0,
            InputTransparent = true,
        };
        richTranscript = view;
        view.DocumentStarting += OnRichDocumentStarting;
        view.Displayed += OnRichTranscriptDisplayed;
        view.ActionRequested += OnRichTranscriptAction;
        view.LoadFailed += OnRichTranscriptFailed;
        if (Application.Current is { } application)
        {
            application.RequestedThemeChanged += OnTranscriptThemeChanged;
        }
        transcriptHost.Add(view);
    }

    private void CloseRichTranscript()
    {
        if (richTranscript is not { } view)
        {
            return;
        }

        richTranscript = null;
        revealAtRevision = 0;
        watchedUpdates = null;
        scroll.IsVisible = true;
        if (Application.Current is { } application)
        {
            application.RequestedThemeChanged -= OnTranscriptThemeChanged;
        }
        view.DocumentStarting -= OnRichDocumentStarting;
        view.Displayed -= OnRichTranscriptDisplayed;
        view.ActionRequested -= OnRichTranscriptAction;
        view.LoadFailed -= OnRichTranscriptFailed;
        transcriptHost.Remove(view);
        view.Release();
    }

    private void OnRichDocumentStarting(object? sender, EventArgs args)
    {
        if (sender != richTranscript) return;

        publishedConversation = null;
        publishedDarkTheme = null;
        revealAtRevision = 0;
        watchedUpdates = null;
        Render();
    }

    private void PublishRichTranscript(AiAnalysisSession session, bool bottom = false)
    {
        if (richTranscript is not { HasDocument: true } view)
        {
            return;
        }

        bool changedConversation = publishedConversation != session.ConversationId;
        bool snapshot = changedConversation || view.Updates.NeedsSnapshot;
        if (snapshot)
        {
            markdownTranscript.Invalidate();
        }
        if (changedConversation)
        {
            view.Opacity = 0;
            view.InputTransparent = true;
            scroll.IsVisible = true;
        }

        string? update = markdownTranscript.Update(session);
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        bool? theme = snapshot || dark != publishedDarkTheme ? dark : null;
        if (update is null && theme is null && !bottom)
        {
            return;
        }

        long revision = view.Updates.Publish(update, snapshot, theme, bottom);
        publishedConversation = session.ConversationId;
        publishedDarkTheme = dark;
        if (changedConversation)
        {
            revealAtRevision = revision;
        }
        WatchRichTranscript(view);
    }

    private void WatchRichTranscript(MarkdownTranscriptView view)
    {
        MarkdownUpdateQueue updates = view.Updates;
        long acknowledged = updates.AcknowledgedRevision;
        if (watchedUpdates == updates || acknowledged == updates.PublishedRevision)
        {
            return;
        }

        watchedUpdates = updates;
        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(8), () =>
        {
            if (richTranscript != view || watchedUpdates != updates || view.Updates != updates)
            {
                return;
            }

            watchedUpdates = null;
            if (updates.AcknowledgedRevision == updates.PublishedRevision) return;

            if (view.IsForeground && updates.AcknowledgedRevision == acknowledged)
            {
                OnRichTranscriptFailed(view, EventArgs.Empty);
                return;
            }
            WatchRichTranscript(view);
        });
    }

    private void OnRichTranscriptDisplayed(object? sender, long revision)
    {
        if (richTranscript is not { } view || sender != view || revealAtRevision == 0 ||
            revision < revealAtRevision)
        {
            return;
        }

        revealAtRevision = 0;
        scroll.IsVisible = false;
        renderKey = "";
        bubbles.Clear();
        messages.Clear();
        view.Opacity = 1;
        view.InputTransparent = false;
    }

    private void OnTranscriptThemeChanged(object? sender, AppThemeChangedEventArgs args) =>
        PublishRichTranscript(state.Session);

    private void OnRichTranscriptFailed(object? sender, EventArgs args)
    {
        if (richTranscript is not null && sender == richTranscript)
        {
            CloseRichTranscript();
            Render();
        }
    }

    private async void OnRichTranscriptAction(object? sender, Uri uri)
    {
        if (sender != richTranscript || revealAtRevision != 0 ||
            markdownTranscript.Resolve(uri, state.Session) is not { } action)
        {
            return;
        }

        await UiAsync(async () =>
        {
            switch (action.Kind)
            {
                case AiTranscriptActionKind.LoadEarlier:
                    markdownTranscript.ShowEarlier();
                    Render();
                    break;
                case AiTranscriptActionKind.CopyQuestion or AiTranscriptActionKind.CopyAnswer
                    or AiTranscriptActionKind.CopyCode when action.Text is { } text:
                    await Clipboard.Default.SetTextAsync(text);
                    break;
                case AiTranscriptActionKind.Edit:
                    composer.Text = await state.Session.ForkFromAsync(action.TurnId);
                    Render();
                    break;
                case AiTranscriptActionKind.OpenAttachment when action.Attachment is { } attachment:
                    await ViewAttachment(attachment);
                    break;
            }
        });
    }
}
