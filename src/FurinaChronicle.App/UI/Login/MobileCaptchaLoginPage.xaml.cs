// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App;

public partial class MobileCaptchaLoginPage : ContentPage
{
    private readonly MainlandPassportLoginService passportLoginService;
    private readonly UserPageViewModel userPageViewModel;
    private readonly MobileCaptchaCooldown captchaCooldown;
    private MobileCaptchaChallenge? challenge;
    private string? challengeMobile;
    private CancellationTokenSource? countdownCancellation;
    private CancellationTokenSource? pageCancellation;
    private bool busy;
    private bool dismissed;

    public MobileCaptchaLoginPage(
        MainlandPassportLoginService passportLoginService,
        UserPageViewModel userPageViewModel,
        MobileCaptchaCooldown captchaCooldown)
    {
        InitializeComponent();
        this.passportLoginService = passportLoginService;
        this.userPageViewModel = userPageViewModel;
        this.captchaCooldown = captchaCooldown;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        dismissed = false;
        pageCancellation?.Cancel();
        pageCancellation?.Dispose();
        pageCancellation = new CancellationTokenSource();
        StartCooldownDisplay();
    }

    protected override void OnDisappearing()
    {
        dismissed = true;
        pageCancellation?.Cancel();
        countdownCancellation?.Cancel();
        base.OnDisappearing();
    }

    private async void OnSendClicked(object? sender, EventArgs e)
    {
        if (captchaCooldown.IsActive)
        {
            StartCooldownDisplay();
            return;
        }

        await RunAsync(async token =>
        {
            string mobile = (MobileEntry.Text ?? string.Empty).Trim();
            MobileCaptchaChallenge nextChallenge =
                await passportLoginService.SendMobileCaptchaAsync(
                mobile,
                challenge?.Aigis,
                token);
            token.ThrowIfCancellationRequested();
            MobileEntry.Text = mobile;
            challenge = nextChallenge;
            challengeMobile = mobile;
            StatusLabel.Text = AppLanguage.Text("Check your phone for the verification code.");
            captchaCooldown.Start();
            StartCooldownDisplay();
        });
    }

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        await RunAsync(async token =>
        {
            if (challenge is null || challengeMobile is null)
            {
                throw new InvalidOperationException(AppLanguage.Text("Request an SMS verification code first."));
            }

            PassportAccount account =
                await passportLoginService.LoginWithMobileCaptchaAsync(
                    challengeMobile,
                    CaptchaEntry.Text ?? string.Empty,
                    challenge,
                    token);
            token.ThrowIfCancellationRequested();
            if (dismissed)
            {
                return;
            }

            await LoginNavigation.CompleteAsync(this, userPageViewModel, account);
        });
    }

    private async Task RunAsync(
        Func<CancellationToken, Task> operation)
    {
        if (busy)
        {
            return;
        }

        try
        {
            busy = true;
            BusyIndicator.IsVisible = true;
            BusyIndicator.IsRunning = true;
            LoginButton.IsEnabled = false;
            MobileEntry.IsEnabled = false;
            StatusLabel.TextColor = Colors.Gray;
            CancellationToken token =
                pageCancellation?.Token ?? CancellationToken.None;
            await operation(token);
        }
        catch (OperationCanceledException)
            when (pageCancellation?.IsCancellationRequested == true)
        {
            if (!dismissed)
            {
                StatusLabel.Text = AppLanguage.Text("Operation canceled.");
            }
        }
        catch (Exception exception)
        {
            StatusLabel.TextColor = Colors.Red;
            StatusLabel.Text = exception.Message;
        }
        finally
        {
            busy = false;
            LoginButton.IsEnabled = !dismissed;
            MobileEntry.IsEnabled = !dismissed;
            BusyIndicator.IsRunning = false;
            BusyIndicator.IsVisible = false;
            UpdateSendButton();
        }
    }

    private void StartCooldownDisplay()
    {
        countdownCancellation?.Cancel();
        countdownCancellation?.Dispose();
        countdownCancellation = new CancellationTokenSource();
        _ = RunCooldownDisplayAsync(countdownCancellation.Token);
    }

    private async Task RunCooldownDisplayAsync(CancellationToken token)
    {
        try
        {
            while (captchaCooldown.IsActive && !token.IsCancellationRequested)
            {
                UpdateSendButton();
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        UpdateSendButton();
    }

    private void UpdateSendButton()
    {
        int remaining = captchaCooldown.RemainingSeconds;
        SendButton.Text = remaining > 0
            ? AppLanguage.Format($"Try again in {remaining} seconds")
            : AppLanguage.Text("Send code");
        SendButton.IsEnabled = !dismissed && !busy && remaining == 0;
    }

    private void OnMobileTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (challenge is null || challengeMobile is null ||
            string.Equals(
                e.NewTextValue?.Trim(),
                challengeMobile,
                StringComparison.Ordinal))
        {
            return;
        }

        challenge = null;
        challengeMobile = null;
        CaptchaEntry.Text = string.Empty;
        StatusLabel.TextColor = Colors.Gray;
        StatusLabel.Text = AppLanguage.Text("The phone number changed. Request a new code.");
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        dismissed = true;
        pageCancellation?.Cancel();
        countdownCancellation?.Cancel();
        await LoginNavigation.GoBackAsync(this);
    }
}
