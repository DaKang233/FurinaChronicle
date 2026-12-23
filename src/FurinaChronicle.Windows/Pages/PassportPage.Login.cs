// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class PassportPage
{
    private async void OnLogin(object sender, RoutedEventArgs e)
    {
        if (signingIn) return;
        signingIn = true;
        UpdateActions();
        try
        {
            var choices = new ComboBox { Header = AppLanguage.Text("Sign-in method"), HorizontalAlignment = HorizontalAlignment.Stretch };
            choices.Items.Add(AppLanguage.Text("Miyoushe QR code"));
            choices.Items.Add(AppLanguage.Text("Miyoushe cookie"));
            choices.Items.Add(AppLanguage.Text("Miyoushe SMS verification"));
            choices.Items.Add(AppLanguage.Text("HoYoLAB account and password"));
            choices.SelectedIndex = 0;
            var chooser = LoginDialog(AppLanguage.Text("Sign in"), choices, AppLanguage.Text("Continue"));
            if (await chooser.ShowAsync() != ContentDialogResult.Primary) return;

            PassportAccount? account = choices.SelectedIndex switch
            {
                0 => await SignInWithQrAsync(),
                1 => await SignInWithCookieAsync(),
                2 => await SignInWithSmsAsync(),
                _ => await SignInOverseasAsync()
            };
            if (account is null) return;
            await LoadAsync(account.Id);
            try
            {
                PassportAccountProfile profile = await profiles.GetWithRoleAvatarsAsync(account);
                await credentials.UpdateProfileAsync(account, profile);
                await EnterAsync();
                notifications.Publish(new(
                    NotificationSeverity.Information,
                    NotificationCategory.Passport,
                    AppLanguage.Text("Signed in"),
                    AppLanguage.Format($"Loaded {selection.Roles.Count} Genshin Impact roles."))
                {
                    TaskKey = NotificationTaskKeys.PassportRefresh,
                });
            }
            catch (Exception exception)
            {
                diagnostics.Report(new DiagnosticEvent(
                    NotificationCategory.Passport,
                    "passport-login",
                    AppLanguage.Text("Could not read the profile after sign-in"),
                    AppLanguage.Text("Credentials are encrypted and saved. Choose Refresh profile later to load community and game role details."),
                    DiagnosticSeverity.Warning,
                    exception)
                {
                    TaskKey = NotificationTaskKeys.PassportRefresh,
                });
            }
        }
        catch (OperationCanceledException)
        {
            // The user cancelled the sign-in; no failure feedback is required.
        }
        catch (Exception exception)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Passport,
                "passport-login",
                AppLanguage.Text("Sign-in incomplete"),
                AppLanguage.Text("Check your credentials, connection and verification result, then try again."),
                DiagnosticSeverity.Warning,
                exception));
        }
        finally
        {
            signingIn = false;
            UpdateActions();
        }
    }

    private async Task<PassportAccount?> SignInWithQrAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        PassportQrSession session = await mainland.BeginQrLoginAsync(cancellation.Token);
        using QRCodeData data = QRCodeGenerator.GenerateQrCode(session.Url, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        using var buffer = new MemoryStream(png.GetGraphic(6));
        using var imageStream = buffer.AsRandomAccessStream();
        var source = new BitmapImage();
        await source.SetSourceAsync(imageStream);
        var status = new TextBlock { Text = AppLanguage.Text("Scan with Miyoushe and confirm on your phone."), TextWrapping = TextWrapping.Wrap };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new Image { Source = source, Width = 240, Height = 240 });
        content.Children.Add(status);
        ContentDialog dialog = LoginDialog(AppLanguage.Text("Sign in with a Miyoushe QR code"), content);
        dialog.Closing += (_, _) => cancellation.Cancel();
        // WinRT permits a single completion handler for the dialog operation.
        Task<ContentDialogResult> dismissed = dialog.ShowAsync().AsTask();
        try
        {
            while (!dismissed.IsCompleted)
            {
                Task delay = Task.Delay(TimeSpan.FromSeconds(2), cancellation.Token);
                if (await Task.WhenAny(delay, dismissed) != delay) return null;
                await delay;
                var (result, account) = await mainland.PollQrLoginAsync(session, cancellation.Token);
                if (account is not null) return account;
                if (result == PassportQrStatus.Expired)
                {
                    status.Text = AppLanguage.Text("The QR code expired. Close this dialog and generate a new one.");
                    await dismissed;
                    return null;
                }
                if (result == PassportQrStatus.Scanned) status.Text = AppLanguage.Text("Code scanned. Confirm sign-in on your phone.");
            }
            return null;
        }
        finally
        {
            if (!dismissed.IsCompleted)
            {
                dialog.Hide();
                await dismissed;
            }
        }
    }

    private async Task<PassportAccount?> SignInWithCookieAsync()
    {
        var cookie = new PasswordBox { Header = AppLanguage.Text("Miyoushe cookie"), PasswordRevealMode = PasswordRevealMode.Hidden };
        if (await LoginDialog(AppLanguage.Text("Sign in with a Miyoushe cookie"), cookie, AppLanguage.Text("Sign in")).ShowAsync() != ContentDialogResult.Primary)
            return null;
        string value = cookie.Password;
        cookie.Password = string.Empty;
        return await mainland.LoginWithManualCookieAsync(value);
    }

    private async Task<PassportAccount?> SignInWithSmsAsync()
    {
        var mobile = new TextBox { Header = AppLanguage.Text("Mainland China mobile number"), MaxLength = 11, InputScope = new()
        {
            Names = { new InputScopeName(InputScopeNameValue.TelephoneNumber) }
        } };
        if (await LoginDialog(AppLanguage.Text("Sign in with a Miyoushe mobile number"), mobile, AppLanguage.Text("Send verification code")).ShowAsync() != ContentDialogResult.Primary)
            return null;
        MobileCaptchaChallenge challenge = await mainland.SendMobileCaptchaAsync(mobile.Text);
        var code = new PasswordBox { Header = AppLanguage.Text("SMS verification code"), MaxLength = 8, PasswordRevealMode = PasswordRevealMode.Hidden };
        if (await LoginDialog(AppLanguage.Text("Enter the SMS verification code"), code, AppLanguage.Text("Sign in")).ShowAsync() != ContentDialogResult.Primary)
            return null;
        string value = code.Password;
        code.Password = string.Empty;
        return await mainland.LoginWithMobileCaptchaAsync(mobile.Text, value, challenge);
    }

    private async Task<PassportAccount?> SignInOverseasAsync()
    {
        var account = new TextBox { Header = AppLanguage.Text("HoYoLAB account") };
        var password = new PasswordBox { Header = AppLanguage.Text("Password"), PasswordRevealMode = PasswordRevealMode.Hidden };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(account);
        content.Children.Add(password);
        if (await LoginDialog(AppLanguage.Text("Sign in to HoYoLAB"), content, AppLanguage.Text("Sign in")).ShowAsync() != ContentDialogResult.Primary)
            return null;
        string value = password.Password;
        password.Password = string.Empty;
        return await overseas.LoginWithPasswordAsync(account.Text, value, new WindowsPassportVerification(XamlRoot));
    }

    private ContentDialog LoginDialog(string title, FrameworkElement content, string? primary = null) =>
        new()
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = content,
            PrimaryButtonText = primary ?? string.Empty,
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
}
