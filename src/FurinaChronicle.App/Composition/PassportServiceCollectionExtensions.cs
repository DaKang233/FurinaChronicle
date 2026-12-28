// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Collection;
using FurinaChronicle.App.Persistence;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.Composition;

internal static class PassportServiceCollectionExtensions
{
    public static IServiceCollection AddPassportFeature(
        this IServiceCollection services)
    {
        // Passport credentials are secrets and must not be stored in Preferences
        // or in the main SQLite database.
        services.AddSingleton<
            IPassportAccountStore,
            SecureStoragePassportAccountStore>();
        services.AddSingleton<
            IPassportSelectionStore,
            PreferencesPassportSelectionStore>();
        services.AddSingleton(new PassportCredentialMaintenanceOptions());

        services.AddSingleton<MobileCaptchaCooldown>();
        services.AddSingleton<PrepareCollectionTarget>();
        services.AddSingleton(provider => new PassportCollection(
            provider.GetRequiredService<IPassportSelectionStore>(),
            provider.GetRequiredService<IPassportAccountStore>(),
            provider.GetRequiredService<IMiHoYoAccountProfileClient>(),
            provider.GetRequiredService<PrepareCollectionTarget>(),
            () => provider.GetRequiredService<IPreferences>().Get(PassportCollection.AlwaysAskPreference, false)));

        return services;
    }
}
