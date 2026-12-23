// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Composition;

public sealed class WindowsPassportVerification(XamlRoot root) : IPassportSecurityVerificationHandler
{
    private readonly WinUiDispatcher dispatcher = new(root.Content.DispatcherQueue);

    public async Task<PassportGeetestResult?> VerifyGeetestAsync(
        PassportGeetestChallenge challenge, CancellationToken cancellationToken = default)
    {
        Task<PassportGeetestResult?>? pending = null;
        await dispatcher.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var window = new WindowsGeetestVerificationWindow(root, challenge);
            pending = window.ShowAsync(cancellationToken);
        });
        return await pending!;
    }

    public async Task<string?> RequestAccountVerificationCodeAsync(
        PassportAccountVerificationChallenge challenge, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = new PasswordBox
        {
            Header = challenge.Method == HoYoLabVerificationMethod.Mobile ? "手机验证码" : "邮箱验证码",
            MaxLength = 8,
            PasswordRevealMode = PasswordRevealMode.Hidden
        };
        var dialog = new ContentDialog
        {
            Title = "HoYoLAB 账号安全验证", XamlRoot = root, Content = input,
            PrimaryButtonText = "验证", CloseButtonText = AppLanguage.Text("Cancel")
        };
        bool open = true;
        var pending = dialog.ShowAsync();
        using var registration = cancellationToken.Register(() =>
            dialog.DispatcherQueue.TryEnqueue(() => { if (open) dialog.Hide(); }));
        try
        {
            var response = await pending;
            cancellationToken.ThrowIfCancellationRequested();
            return response == ContentDialogResult.Primary ? input.Password.Trim() : null;
        }
        finally
        {
            open = false;
            input.Password = string.Empty;
        }
    }
}
