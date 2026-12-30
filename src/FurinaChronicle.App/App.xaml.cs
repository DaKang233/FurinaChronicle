// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Composition;
using FurinaChronicle.App.UI.Gacha;
#if ANDROID
using AndroidOptions = Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
#endif

namespace FurinaChronicle.App
{
    public partial class App : Application
    {
        private readonly IServiceProvider services;

        public App(
            IServiceProvider services,
            GachaAppearanceSettings appearance,
            MauiSettingsAppearanceStore settingsAppearance)
        {
            InitializeComponent();
#if ANDROID
            AndroidOptions.Application.SetWindowSoftInputModeAdjust(this, AndroidOptions.WindowSoftInputModeAdjust.Resize);
#endif
            appearance.ApplyTo(Resources);
            // Persisted settings-page theme is applied before the first window shows.
            settingsAppearance.ApplyPersistedTheme();
            this.services = services;
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            // Page constructors use the application resource dictionaries initialized above.
            var window = new Window(services.GetRequiredService<AppShell>());
            if (OperatingSystem.IsWindows())
            {
                window.MinimumWidth = 1000;
                window.MinimumHeight = 600;
            }
            return window;
        }
    }
}
