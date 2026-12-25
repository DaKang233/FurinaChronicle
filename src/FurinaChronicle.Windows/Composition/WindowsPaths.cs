// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Windows.Composition;

// Resolves paths without opening the database or inspecting the previous profile.
public sealed class WindowsPaths
{
    public const string PreviewDirectoryVariable = "FURINA_UI1_DIRECTORY";
    public const string ProductionDirectoryVariable = "FURINA_UI6_PRODUCTION_DIRECTORY";

    public WindowsPaths() : this(
        Environment.GetEnvironmentVariable(PreviewDirectoryVariable),
        Environment.GetEnvironmentVariable(ProductionDirectoryVariable),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
    {
    }

    internal WindowsPaths(string? isolated, string? production, string documents, string localAppData)
    {
        IsIsolated = !string.IsNullOrWhiteSpace(isolated);
        string privateProfile = Path.Combine(
            localAppData,
            "User Name",
            "com.companyname.furinachronicle.app");
        bool useDocuments = !IsIsolated && string.IsNullOrWhiteSpace(production);
        try
        {
            string configured = IsIsolated ? isolated! : useDocuments
                ? Path.Combine(documents, "FurinaChronicle")
                : production!;
            if (!Path.IsPathFullyQualified(configured))
            {
                throw new ArgumentException("The data path must be absolute.");
            }
            BaseDirectory = Path.GetFullPath(configured);
        }
        catch (Exception)
        {
            BaseDirectory = Path.GetFullPath(privateProfile);
            ConfigurationError = IsIsolated
                ? AppLanguage.Format($"{PreviewDirectoryVariable} must point to a writable absolute directory.")
                : useDocuments
                    ? AppLanguage.Text("Windows could not resolve the Documents folder.")
                    : AppLanguage.Format($"{ProductionDirectoryVariable} must point to an absolute directory.");
        }

        if (IsIsolated)
        {
            DataRoot = Path.Combine(BaseDirectory, "UI1", "WinUI");
            PrivateDataRoot = DataRoot;
            DatabasePath = Path.Combine(DataRoot, "ui1-preview.db3");
            MetadataDirectory = Path.Combine(DataRoot, "metadata");
            ImageCacheDirectory = Path.Combine(DataRoot, "images");
            TemporaryDirectory = Path.Combine(DataRoot, "temp");
        }
        else
        {
            DataRoot = BaseDirectory;
            PrivateDataRoot = useDocuments ? privateProfile : DataRoot;
            DatabasePath = Path.Combine(DataRoot, "Data", "furinachronicle.db3");
            MetadataDirectory = Path.Combine(PrivateDataRoot, "Data", "metadata");
            ImageCacheDirectory = Path.Combine(PrivateDataRoot, "Cache", "images");
            TemporaryDirectory = Path.Combine(PrivateDataRoot, "Cache", "ui6-temp");
        }

        string settingsRoot = IsIsolated ? BaseDirectory : PrivateDataRoot;
        SettingsDirectory = Path.Combine(settingsRoot, "UI4", "WinUI", "settings");
        SelectionFilePath = Path.Combine(SettingsDirectory, "archive-selection.json");
        CredentialDirectory = Path.Combine(settingsRoot, "UI4", "WinUI", "credentials");
        CredentialFilePath = Path.Combine(CredentialDirectory, "credentials.bin");
        LegacyDatabasePath = useDocuments && ConfigurationError is null
            ? Path.Combine(PrivateDataRoot, "Data", "furinachronicle.db3")
            : null;
        BackupsDirectory = Path.Combine(DataRoot, "Backups");
        AdoptionMarkerPath = Path.Combine(DataRoot, "UI6", "host-adoption.json");
        SessionLockPath = Path.Combine(DataRoot, "session.lock");
    }

    // Kept for callers that need the configured root (isolated root or production data root).
    public string BaseDirectory { get; }

    // The actual single-writer/data root: production app-data root or UI1/WinUI.
    public string DataRoot { get; }

    public string PrivateDataRoot { get; }

    public string? LegacyDatabasePath { get; }

    public bool IsIsolated { get; }

    public bool IsProduction => !IsIsolated;

    public string DatabasePath { get; }

    public string MetadataDirectory { get; }

    public string ImageCacheDirectory { get; }

    public string TemporaryDirectory { get; }

    public string SettingsDirectory { get; }

    public string SelectionFilePath { get; }

    public string CredentialDirectory { get; }

    public string CredentialFilePath { get; }

    public string BackupsDirectory { get; }

    public string AdoptionMarkerPath { get; }

    public string SessionLockPath { get; }

    public string? ConfigurationError { get; }
}
