// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Passport;
using FurinaChronicle.Services.Passport;
#if ANDROID
using System.Text;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
#endif

namespace FurinaChronicle.App;

public partial class GeetestVerificationPage : ContentPage
{
    private const string DocumentUrl = "https://appassets.androidplatform.net/furina/security-verification";
    private const string BlankUrl = "about:blank";
    private readonly GeetestVerificationDocument document;
    private readonly TaskCompletionSource<PassportGeetestResult?> completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? loadTimeout;
    private string? lastPageUrl;

    private GeetestVerificationPage(PassportGeetestChallenge challenge)
    {
        document = new GeetestVerificationDocument(challenge);
        InitializeComponent();
        VerificationPromptLabel.Text = challenge.IsOversea
            ? AppLanguage.Text("Complete HoYoLAB verification")
            : AppLanguage.Text("Complete Miyoushe verification");
    }

    public static Task<PassportGeetestResult?> PresentAsync(
        INavigation navigation, PassportGeetestChallenge challenge,
        CancellationToken cancellationToken = default) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = new GeetestVerificationPage(challenge);
            await navigation.PushAsync(page);
            try
            {
                return await page.completion.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                page.StopLoadingTimer();
                if (ReferenceEquals(navigation.NavigationStack.LastOrDefault(), page))
                    await navigation.PopAsync();
                else if (navigation.NavigationStack.Contains(page))
                    navigation.RemovePage(page);
            }
        });

    protected override void OnAppearing()
    {
        base.OnAppearing();
#if !ANDROID
        if (VerificationWebView.Source is null)
            LoadChallenge();
#endif
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        completion.TrySetResult(null);
    }

    protected override bool OnBackButtonPressed()
    {
        if (VerificationWebView.CanGoBack)
            VerificationWebView.GoBack();
        else
            completion.TrySetResult(null);
        return true;
    }

    private void OnBrowserBackClicked(object? sender, EventArgs e) => VerificationWebView.GoBack();

    private void OnRefreshClicked(object? sender, EventArgs e)
    {
        if (GeetestVerificationDocument.IsProviderPage(CurrentPageUrl()))
        {
            ShowLoading();
            VerificationWebView.Reload();
        }
        else
        {
            LoadChallenge();
        }
    }

    private void OnCloseClicked(object? sender, EventArgs e) => completion.TrySetResult(null);

    private void OnWebViewHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        if (VerificationWebView.Handler is WebViewHandler handler)
        {
            handler.PlatformView.SetWebViewClient(new VerificationWebViewClient(handler, document.Html));
            LoadChallenge();
        }
#endif
    }

    private void LoadChallenge()
    {
        ShowLoading();
#if ANDROID
        if (CurrentPageUrl() == DocumentUrl)
            VerificationWebView.Reload();
        else
            VerificationWebView.Source = new UrlWebViewSource { Url = DocumentUrl };
#else
        VerificationWebView.Source = new HtmlWebViewSource { BaseUrl = DocumentUrl, Html = document.Html };
#endif
        lastPageUrl = DocumentUrl;
    }

    private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (document.TryReadNavigation(e.Url, out var message))
        {
            e.Cancel = true;
            if (!IsDocumentUrl(CurrentPageUrl()))
                return;

            switch (message.Kind)
            {
                case GeetestVerificationMessageKind.Ready:
                    HideLoadStatus();
                    break;
                case GeetestVerificationMessageKind.Failed:
                    ShowLoadFailure();
                    break;
                case GeetestVerificationMessageKind.Completed when message.Result is { } result:
                    completion.TrySetResult(result);
                    break;
            }
            return;
        }

        e.Cancel = !IsDocumentUrl(e.Url) && !GeetestVerificationDocument.IsProviderPage(e.Url);
        if (!e.Cancel)
            lastPageUrl = e.Url;
    }

    private void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
    {
        if (e.Result == WebNavigationResult.Cancel)
            return;

        lastPageUrl = e.Url;
        if (e.Result is WebNavigationResult.Failure or WebNavigationResult.Timeout)
            ShowLoadFailure();
        else if (GeetestVerificationDocument.IsProviderPage(e.Url))
            HideLoadStatus();
    }

    private string? CurrentPageUrl()
    {
#if ANDROID
        if (VerificationWebView.Handler?.PlatformView is Android.Webkit.WebView webView)
            return webView.Url ?? lastPageUrl;
#endif
        return lastPageUrl;
    }

    private static bool IsDocumentUrl(string? url) => url is DocumentUrl or BlankUrl;

    private void ShowLoading()
    {
        StopLoadingTimer();
        LoadStatusLabel.Text = AppLanguage.Text("Loading security verification…");
        LoadingIndicator.IsRunning = true;
        LoadingIndicator.IsVisible = true;
        LoadStatus.IsVisible = true;
        loadTimeout = new CancellationTokenSource();
        _ = WatchLoadAsync(loadTimeout.Token);
    }

    private async Task WatchLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(25), cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
                ShowLoadFailure();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ShowLoadFailure()
    {
        StopLoadingTimer();
        LoadStatusLabel.Text = AppLanguage.Text("Security verification could not load. Select Refresh to try again.");
        LoadingIndicator.IsRunning = false;
        LoadingIndicator.IsVisible = false;
        LoadStatus.IsVisible = true;
    }

    private void HideLoadStatus()
    {
        StopLoadingTimer();
        LoadingIndicator.IsRunning = false;
        LoadStatus.IsVisible = false;
    }

    private void StopLoadingTimer()
    {
        loadTimeout?.Cancel();
        loadTimeout?.Dispose();
        loadTimeout = null;
    }

#if ANDROID
    private sealed class VerificationWebViewClient(WebViewHandler handler, string html) : MauiWebViewClient(handler)
    {
        private readonly byte[] documentBytes = Encoding.UTF8.GetBytes(html);

        public override Android.Webkit.WebResourceResponse? ShouldInterceptRequest(
            Android.Webkit.WebView? view, Android.Webkit.IWebResourceRequest? request)
        {
            if (request?.IsForMainFrame == true && request.Url?.ToString() == DocumentUrl)
                return new Android.Webkit.WebResourceResponse("text/html", "UTF-8", 200, "OK",
                    new Dictionary<string, string> { ["Cache-Control"] = "no-store" },
                    new MemoryStream(documentBytes, writable: false));

            return base.ShouldInterceptRequest(view, request);
        }
    }
#endif
}
