// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Markdown;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace FurinaChronicle.Windows.Controls;

public sealed class MarkdownTranscriptView : Grid
{
    private readonly string profileDirectory = Path.Combine(new WindowsPaths().TemporaryDirectory, "markdown-webview");
    private WebView2? browser;
    private bool allowDocumentNavigation;
    private ulong? documentNavigationId;
    private bool failed;
    private bool updating;
    private bool scrollToBottom;
    private bool? pendingTheme;
    private Func<string?>? pendingTranscript;

    public MarkdownTranscriptView() => Unloaded += OnUnloaded;

    public bool IsReady { get; private set; }

    public event EventHandler? Ready;

    public event EventHandler? Failed;

    public event EventHandler<Uri>? ActionRequested;

    public async Task OpenAsync()
    {
        if (browser is not null || failed)
        {
            return;
        }

        WebView2 view = new() { Opacity = 0, IsHitTestVisible = false };
        browser = view;
        AutomationProperties.SetAutomationId(view, "AiMessages");
        Children.Add(view);
        string stage = "browser environment";
        try
        {
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                string.Empty, profileDirectory, new CoreWebView2EnvironmentOptions());
            if (browser != view)
            {
                return;
            }

            stage = "browser controller";
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await view.EnsureCoreWebView2Async(environment, options);
            if (browser != view)
            {
                return;
            }

            CoreWebView2 core = view.CoreWebView2
                ?? throw new InvalidOperationException("WebView2 initialization returned no controller.");
            stage = "browser policy setup";
            ConfigureBrowser(core);
            stage = "document navigation request";
            allowDocumentNavigation = true;
            core.Navigate(MarkdownWebDocument.BaseUrl);
        }
        catch (Exception exception)
        {
            if (browser == view)
            {
                UseFallback($"{stage} ({exception.GetType().Name} 0x{exception.HResult:X8})");
            }
        }
    }

    public void Update(Func<string?> getPayload)
    {
        pendingTranscript = getPayload;
        _ = ApplyPendingAsync();
    }

    public void SetTheme(bool dark)
    {
        pendingTheme = dark;
        _ = ApplyPendingAsync();
    }

    public void ScrollToBottom()
    {
        scrollToBottom = true;
        _ = ApplyPendingAsync();
    }

    private void ConfigureBrowser(CoreWebView2 core)
    {
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;

        foreach (string filter in new[] { "http://*", "https://*", "file://*" })
        {
            core.AddWebResourceRequestedFilter(filter, CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
        }
        core.WebResourceRequested += ServeResource;
        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += OnNavigationCompleted;
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.ProcessFailed += (_, args) =>
        {
            if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessExited)
            {
                UseFallback("browser process");
            }
        };
    }

    private void ServeResource(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (args.Request.Method == "GET" && args.Request.Uri == MarkdownWebDocument.BaseUrl &&
            args.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            var html = new MemoryStream(Encoding.UTF8.GetBytes(MarkdownWebDocument.HtmlWithLocalFont), writable: false);
            args.Response = sender.Environment.CreateWebResourceResponse(html.AsRandomAccessStream(), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer");
            return;
        }

        if (args.Request.Method == "GET" && args.Request.Uri == MarkdownWebDocument.LocalFontUrl &&
            args.ResourceContext == CoreWebView2WebResourceContext.Font)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "NotoSansSC-Variable.ttf");
            try
            {
                var font = File.OpenRead(path);
                args.Response = sender.Environment.CreateWebResourceResponse(font.AsRandomAccessStream(), 200, "OK",
                    "Content-Type: font/ttf\r\nCache-Control: private, max-age=86400");
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The document keeps its system font fallback.
            }
        }

        args.Response = sender.Environment.CreateWebResourceResponse(null, 403, "Blocked", string.Empty);
    }

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (allowDocumentNavigation && args.Uri == MarkdownWebDocument.BaseUrl)
        {
            allowDocumentNavigation = false;
            documentNavigationId = args.NavigationId;
            return;
        }

        args.Cancel = true;
        if (IsReady && sender.Source == MarkdownWebDocument.BaseUrl &&
            Uri.TryCreate(args.Uri, UriKind.Absolute, out Uri? target) && MarkdownWebDocument.IsActionUri(target))
        {
            DispatcherQueue.TryEnqueue(() => ActionRequested?.Invoke(this, target));
        }
    }

    private async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (args.NavigationId != documentNavigationId)
        {
            return;
        }

        documentNavigationId = null;
        allowDocumentNavigation = false;
        if (!args.IsSuccess || browser is not { } view)
        {
            UseFallback($"document navigation ({args.WebErrorStatus})");
            return;
        }

        try
        {
            string result = await view.ExecuteScriptAsync(
                "typeof window.furinaMarkdown?.receive === 'function' && typeof window.katex?.render === 'function'");
            if (browser != view)
            {
                return;
            }

            if (result != "true")
            {
                UseFallback("document readiness check");
                return;
            }

            await view.ExecuteScriptAsync(MarkdownWebDocument.ThemeScript(ActualTheme == ElementTheme.Dark));
            if (browser != view)
            {
                return;
            }

            view.IsHitTestVisible = true;
            view.Opacity = 1;
            IsReady = true;
            Ready?.Invoke(this, EventArgs.Empty);
            _ = ApplyPendingAsync();
        }
        catch (Exception exception)
        {
            if (browser == view)
            {
                UseFallback($"document startup ({exception.GetType().Name} 0x{exception.HResult:X8})");
            }
        }
    }

    private async Task ApplyPendingAsync()
    {
        if (updating || !IsReady || browser is not { } view)
        {
            return;
        }

        updating = true;
        try
        {
            while (browser == view && (pendingTranscript is not null || pendingTheme is not null || scrollToBottom))
            {
                if (pendingTheme is bool dark)
                {
                    pendingTheme = null;
                    await view.ExecuteScriptAsync(MarkdownWebDocument.ThemeScript(dark));
                }

                Func<string?>? update = pendingTranscript;
                pendingTranscript = null;
                if (update?.Invoke() is { } payload)
                {
                    foreach (string script in MarkdownWebDocument.UpdateScripts(payload))
                    {
                        await view.ExecuteScriptAsync(script);
                    }
                }

                if (scrollToBottom)
                {
                    scrollToBottom = false;
                    await view.ExecuteScriptAsync(MarkdownWebDocument.ScrollToBottomScript);
                }
            }
        }
        catch (Exception exception)
        {
            if (browser == view)
            {
                UseFallback($"transcript update ({exception.GetType().Name} 0x{exception.HResult:X8})");
            }
        }
        finally
        {
            updating = false;
        }
    }

    private void UseFallback(string stage)
    {
        if (failed)
        {
            return;
        }

        failed = true;
        System.Diagnostics.Trace.TraceWarning("Markdown view fell back during {0}.", stage);
        Close();
        Failed?.Invoke(this, EventArgs.Empty);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Close();

    private void Close()
    {
        IsReady = false;
        allowDocumentNavigation = false;
        documentNavigationId = null;
        pendingTranscript = null;
        pendingTheme = null;
        scrollToBottom = false;
        if (browser is { } view)
        {
            browser = null;
            Children.Remove(view);
            view.Close();
        }
    }
}
