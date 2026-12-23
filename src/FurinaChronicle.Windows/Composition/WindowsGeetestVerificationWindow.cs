// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using System.Text;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Passport;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Interop;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;
using WinRT.Interop;

namespace FurinaChronicle.Windows.Composition;

internal sealed class WindowsGeetestVerificationWindow : Window
{
    private const string DocumentSource = "https://furinachronicle.invalid/geetest-verification";
    private readonly GeetestVerificationDocument document;
    private readonly string browserDataDirectory =
        Path.Combine(new WindowsPaths().TemporaryDirectory, "verification-webview");
    private readonly TaskCompletionSource<PassportGeetestResult?> completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly nint ownerHandle;
    private readonly Button back = new() { Content = AppLanguage.Text("Back"), IsEnabled = false };
    private readonly Button refresh = new() { Content = AppLanguage.Text("Refresh") };
    private readonly ProgressRing progress = new() { IsActive = true, Width = 18, Height = 18 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border browserHost = new() { Child = new WebView2() };
    private readonly DispatcherQueueTimer loadingTimeout;
    private WebView2 Browser => (WebView2)browserHost.Child;
    private PassportGeetestResult? result;
    private bool initializing;
    private bool browserExited;
    private bool documentReady;
    private bool closed;

    internal WindowsGeetestVerificationWindow(XamlRoot owner, PassportGeetestChallenge challenge)
    {
        document = new GeetestVerificationDocument(challenge, useWebMessage: true);
        loadingTimeout = DispatcherQueue.CreateTimer();
        loadingTimeout.Interval = TimeSpan.FromSeconds(25);
        loadingTimeout.IsRepeating = false;
        loadingTimeout.Tick += (_, _) => ShowLoadFailure();
        Title = AppLanguage.Text("Security verification");
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "FurinaChronicle.ico"));
        var close = new Button { Content = AppLanguage.Text("Close") };
        close.Click += (_, _) => Close();
        back.Click += (_, _) => GoBack();
        refresh.Click += async (_, _) => await LoadVerificationAsync();

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(back);
        toolbar.Children.Add(refresh);
        toolbar.Children.Add(close);

        var feedback = new Grid { ColumnSpacing = 8 };
        feedback.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        feedback.ColumnDefinitions.Add(new ColumnDefinition());
        feedback.Children.Add(progress);
        feedback.Children.Add(status);
        Grid.SetColumn(status, 1);

        var layout = new Grid { Padding = new Thickness(16), RowSpacing = 12 };
        if (owner.Content is FrameworkElement element) layout.RequestedTheme = element.ActualTheme;
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(toolbar);
        layout.Children.Add(feedback);
        layout.Children.Add(browserHost);
        Grid.SetRow(feedback, 1);
        Grid.SetRow(browserHost, 2);
        Content = layout;

        var ownerId = owner.ContentIslandEnvironment.AppWindowId;
        ownerHandle = Win32Interop.GetWindowFromWindowId(ownerId);
        if (ownerHandle != 0)
        {
            const int ownerIndex = -8; // GWLP_HWNDPARENT sets the owner of a top-level window.
            SetWindowLongPtr(WindowNative.GetWindowHandle(this), ownerIndex, ownerHandle);
            AppWindow.IsShownInSwitchers = false;
        }

        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsResizable = true;
        AppWindow.SetPresenter(presenter);
        PositionWindow(ownerId, owner.RasterizationScale, presenter);
        layout.Loaded += OnLoaded;
        Closed += OnClosed;
        ShowLoading();
    }

    internal async Task<PassportGeetestResult?> ShowAsync(CancellationToken cancellationToken)
    {
        var queue = DispatcherQueue;
        using var registration = cancellationToken.Register(() => queue.TryEnqueue(() =>
        {
            if (!closed) Close();
        }));
        bool disabledOwner = ownerHandle != 0 && TrayNative.IsWindowEnabled(ownerHandle);
        if (disabledOwner) EnableWindow(ownerHandle, false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Activate();
            var answer = await completion.Task;
            cancellationToken.ThrowIfCancellationRequested();
            return answer;
        }
        finally
        {
            if (disabledOwner) EnableWindow(ownerHandle, true);
            if (!closed) Close();
            if (disabledOwner) TrayNative.SetForegroundWindow(ownerHandle);
        }
    }

    private void PositionWindow(WindowId ownerId, double scale, OverlappedPresenter presenter)
    {
        var placement = ownerHandle == 0 ? AppWindow.Id : ownerId;
        RectInt32 area = DisplayArea.GetFromWindowId(placement, DisplayAreaFallback.Nearest).WorkArea;
        int width = Math.Min((int)(640 * scale), area.Width);
        int height = Math.Min((int)(560 * scale), area.Height);
        presenter.PreferredMinimumWidth = Math.Min((int)(360 * scale), width);
        presenter.PreferredMinimumHeight = Math.Min((int)(420 * scale), height);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        ((FrameworkElement)sender).Loaded -= OnLoaded;
        await LoadVerificationAsync();
    }

    private async Task LoadVerificationAsync()
    {
        if (closed || initializing) return;
        initializing = true;
        refresh.IsEnabled = false;
        back.IsEnabled = false;
        ShowLoading();
        try
        {
            if (browserExited)
            {
                Browser.Close();
                browserHost.Child = new WebView2();
                browserExited = false;
            }
            var core = Browser.CoreWebView2;
            if (core is null)
            {
                var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                    string.Empty, browserDataDirectory, new CoreWebView2EnvironmentOptions());
                if (closed) return;
                var options = environment.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                await Browser.EnsureCoreWebView2Async(environment, options);
                if (closed) return;
                core = Browser.CoreWebView2;
                if (core is null)
                {
                    ShowLoadFailure();
                    return;
                }
                ConfigureBrowser(core);
            }
            if (core.Source == DocumentSource) documentReady = false;
            if (core.Source == DocumentSource || GeetestVerificationDocument.IsProviderPage(core.Source))
                core.Reload();
            else
                core.Navigate(DocumentSource);
        }
        catch (Exception)
        {
            if (!closed) ShowLoadFailure();
        }
        finally
        {
            initializing = false;
            if (!closed) refresh.IsEnabled = true;
        }
    }

    private void ConfigureBrowser(CoreWebView2 core)
    {
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        // A fixed, locally served HTTPS origin keeps the verification document navigable and
        // lets the host reject messages from the provider pages and unrelated sites.
        core.AddWebResourceRequestedFilter(DocumentSource, CoreWebView2WebResourceContext.Document,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, args) =>
        {
            if (args.Request.Uri != DocumentSource) return;
            var html = new MemoryStream(Encoding.UTF8.GetBytes(document.Html), writable: false);
            args.Response = core.Environment.CreateWebResourceResponse(html.AsRandomAccessStream(), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer");
        };
        core.NavigationStarting += (_, args) =>
        {
            args.Cancel = args.Uri != DocumentSource && !GeetestVerificationDocument.IsProviderPage(args.Uri);
            if (!args.Cancel) ShowLoading();
        };
        core.NavigationCompleted += (_, args) =>
        {
            if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                ShowLoadFailure();
            else if (args.IsSuccess && (documentReady || GeetestVerificationDocument.IsProviderPage(core.Source)))
                StopLoading(string.Empty);
        };
        core.HistoryChanged += (_, _) => back.IsEnabled = core.CanGoBack;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.ProcessFailed += (_, args) =>
        {
            browserExited |= args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
            if (browserExited || args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                ShowLoadFailure();
        };
        core.WebMessageReceived += OnWebMessageReceived;
    }

    private void GoBack()
    {
        if (!closed && Browser.CoreWebView2 is { CanGoBack: true } core) core.GoBack();
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (closed || args.Source != DocumentSource) return;
        var message = document.ReadMessage(args.WebMessageAsJson);
        if (message.Kind == GeetestVerificationMessageKind.Ready)
        {
            documentReady = true;
            StopLoading(string.Empty);
        }
        else if (message.Kind == GeetestVerificationMessageKind.Failed)
        {
            ShowLoadFailure();
        }
        else if (message.Kind == GeetestVerificationMessageKind.Completed && message.Result is { } answer)
        {
            result = answer;
            Close();
        }
    }

    private void ShowLoading()
    {
        if (closed) return;
        loadingTimeout.Stop();
        loadingTimeout.Start();
        progress.Visibility = Visibility.Visible;
        progress.IsActive = true;
        status.Text = AppLanguage.Text("Loading security verification…");
    }

    private void ShowLoadFailure() =>
        StopLoading(AppLanguage.Text("Security verification could not load. Select Refresh to try again."));

    private void StopLoading(string message)
    {
        if (closed) return;
        loadingTimeout.Stop();
        progress.IsActive = false;
        progress.Visibility = Visibility.Collapsed;
        status.Text = message;
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closed = true;
        loadingTimeout.Stop();
        completion.TrySetResult(result);
        Browser.Close();
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(nint window, bool enable);
}
