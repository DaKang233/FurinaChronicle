// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using Android.Webkit;
using FurinaChronicle.Markdown;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Handlers;
using NativeWebView = Android.Webkit.WebView;

namespace FurinaChronicle.App.Ai;

internal sealed class MarkdownTranscriptView : Microsoft.Maui.Controls.WebView
{
    private TranscriptClient? client;

    public MarkdownUpdateQueue Updates { get; private set; } = new();
    public bool HasDocument => client is not null;
    public bool IsForeground => Handler is WebViewHandler handler &&
        handler.PlatformView.IsShown && handler.PlatformView.HasWindowFocus;

    public event EventHandler? DocumentStarting;
    public event EventHandler<long>? Displayed;
    public event EventHandler<Uri>? ActionRequested;
    public event EventHandler? LoadFailed;

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler is not WebViewHandler handler)
        {
            client = null;
            return;
        }

        try
        {
            NativeWebView webView = handler.PlatformView;
            webView.Settings.JavaScriptEnabled = true;
            webView.Settings.AllowFileAccess = false;
            webView.Settings.AllowContentAccess = false;
            webView.Settings.DomStorageEnabled = false;
            webView.Settings.JavaScriptCanOpenWindowsAutomatically = false;
            webView.Settings.SetSupportMultipleWindows(false);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                webView.Settings.SafeBrowsingEnabled = false;
            }
            Updates = new MarkdownUpdateQueue();
            client = new TranscriptClient(this, Dispatcher, Updates);
            webView.SetWebViewClient(client);
            DocumentStarting?.Invoke(this, EventArgs.Empty);
            webView.LoadDataWithBaseURL(MarkdownWebDocument.BaseUrl, MarkdownWebDocument.PollingHtml,
                "text/html", "UTF-8", null);
        }
        catch (Exception)
        {
            Dispatcher.DispatchDelayed(TimeSpan.Zero, () => LoadFailed?.Invoke(this, EventArgs.Empty));
        }
    }

    public void Release()
    {
        client = null;
        Updates.Discard();
        Handler?.DisconnectHandler();
    }

    private sealed class TranscriptClient(
        MarkdownTranscriptView owner, IDispatcher dispatcher, MarkdownUpdateQueue updates) : WebViewClient
    {
        private long reportedRevision;

        public override WebResourceResponse? ShouldInterceptRequest(
            NativeWebView? view, IWebResourceRequest? request)
        {
            string? url = request?.Url?.ToString();
            if (url is "about:blank" ||
                (request?.IsForMainFrame == true && url?.StartsWith("data:text/html", StringComparison.Ordinal) == true) ||
                url?.StartsWith("data:font/woff2;base64,", StringComparison.Ordinal) == true)
            {
                return null;
            }

            const string prefix = MarkdownWebDocument.UpdatesUrl + "?after=";
            if (request is not { IsForMainFrame: false, Method: "GET" } || url is null ||
                !url.StartsWith(prefix, StringComparison.Ordinal) ||
                !long.TryParse(url.AsSpan(prefix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out long after))
            {
                return Reply(403, "Forbidden");
            }

            MarkdownUpdateResponse? response = updates.Read(after);
            long acknowledged = updates.AcknowledgedRevision;
            if (acknowledged > Interlocked.Read(ref reportedRevision))
            {
                Interlocked.Exchange(ref reportedRevision, acknowledged);
                dispatcher.Dispatch(() =>
                {
                    if (ReferenceEquals(owner.client, this))
                    {
                        owner.Displayed?.Invoke(owner, acknowledged);
                    }
                });
            }

            return response is null
                ? Reply(204, "No Content")
                : Reply(200, "OK", new MemoryStream(response.Utf8.ToArray(), writable: false));
        }

        public override bool ShouldOverrideUrlLoading(NativeWebView? view, IWebResourceRequest? request)
        {
            if (request is { IsForMainFrame: true, HasGesture: true })
            {
                PostAction(view, request.Url?.ToString());
            }
            return true;
        }

        public override bool ShouldOverrideUrlLoading(NativeWebView? view, string? url)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(24))
            {
                PostAction(view, url);
            }
            return true;
        }

        private void PostAction(NativeWebView? view, string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? action) ||
                !MarkdownWebDocument.IsActionUri(action))
            {
                return;
            }

            view?.Post(() =>
            {
                if (ReferenceEquals(owner.client, this))
                {
                    owner.ActionRequested?.Invoke(owner, action);
                }
            });
        }

        public override bool OnRenderProcessGone(NativeWebView? view, RenderProcessGoneDetail? detail)
        {
            dispatcher.DispatchDelayed(TimeSpan.Zero, () =>
            {
                if (ReferenceEquals(owner.client, this))
                {
                    owner.LoadFailed?.Invoke(owner, EventArgs.Empty);
                }
            });
            return true;
        }

        private static WebResourceResponse Reply(int status, string reason, Stream? stream = null) =>
            new("application/json", "UTF-8", status, reason,
                new Dictionary<string, string> { ["Cache-Control"] = "no-store" }, stream);
    }
}
