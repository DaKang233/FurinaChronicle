// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.App.Composition;
using FurinaChronicle.App.Persistence;
using FurinaChronicle.App.UI.TechnicalPreview;
using FurinaChronicle.Composition;
using FurinaChronicle.Presentation.Localization;
using Microsoft.Extensions.Logging;

namespace FurinaChronicle.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        CultureInfo systemLanguage = CultureInfo.CurrentUICulture;
#if WINDOWS && (PHASE8C_VALIDATION || PHASE8B_VALIDATION)
        IPreferences languagePreferences = new ValidationPreferences();
#elif UI1_PREVIEW
        IPreferences? languagePreferences = null;
#else
        IPreferences languagePreferences = Preferences.Default;
#endif
        AppLanguage.Initialize(languagePreferences?.Get(AppLanguage.PreferenceName, AppLanguage.System), systemLanguage);
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
#if UI1_PREVIEW
            .UseMauiApp<Ui1PreviewApp>()
#else
            .UseMauiApp<App>()
#endif
            .ConfigureMauiHandlers(handlers =>
            {
#if ANDROID
                handlers.AddHandler<
                    MaterialExtendedActionButton,
                    AndroidMaterialExtendedActionButtonHandler>();
#endif
            })
            .ConfigureFonts(fonts =>
            {
#if WINDOWS
                fonts.AddFont("NotoSansSC-Variable.ttf", "AppBody");
#else
                fonts.AddFont("OpenSans-Regular.ttf", "AppBody");
#endif
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

#if UI1_PREVIEW
        // The standalone preview never resolves production startup, database or credential services.
        builder.Services.AddSingleton<UI.Pages.Ui1GachaPage>();
#else
        builder.Services
            .AddSharedServices()
            .AddPlatformServices()
            .AddPersistence()
            .AddArchiveFeature()
            .AddPassportFeature()
            .AddGachaFeature()
            .AddPresentation();
#endif

        return builder.Build();
    }
}
