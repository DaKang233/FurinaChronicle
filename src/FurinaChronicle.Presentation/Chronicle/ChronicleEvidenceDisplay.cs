// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Chronicle;

namespace FurinaChronicle.Presentation.Chronicle;

internal static class ChronicleEvidenceDisplay
{
    public static string DescribeReason(string? key) => key switch
    {
        ChronicleEvidenceText.ItemIdUnknown =>
            AppLanguage.Text("The item has no stable ID, so its acquisition order is unknown."),
        ChronicleEvidenceText.OrderUnknown =>
            AppLanguage.Text("The current archive cannot establish the acquisition order."),
        ChronicleEvidenceText.AcquisitionOrderAmbiguous =>
            AppLanguage.Text("Local records cannot uniquely establish the acquisition order of this item."),
        ChronicleEvidenceText.DeclaredCompleteOrder =>
            AppLanguage.Text("Acquisition order is based on gacha history declared complete."),
        ChronicleEvidenceText.LocalRecordOrder =>
            AppLanguage.Text("Acquisition order is based on local records in this archive."),
        ChronicleEvidenceText.SavedObservation =>
            AppLanguage.Text("Based on a locally saved snapshot."),
        ChronicleEvidenceText.SpiralAbyssCompletion =>
            AppLanguage.Text("Based on completion evidence for Spiral Abyss Floor 12, Chamber 3."),
        ChronicleEvidenceText.CompleteAdjacentObservations =>
            AppLanguage.Text("The comparison uses covered fields from two consecutive complete snapshots."),
        ChronicleEvidenceText.CoveredAdjacentFields =>
            AppLanguage.Text("The comparison uses only fields covered by both snapshots."),
        ChronicleEvidenceText.ImportantAchievementCatalog =>
            AppLanguage.Text("Based on the versioned catalog of major achievements."),
        null or "" => AppLanguage.Text("No evidence description is available."),
        _ => AppLanguage.Text("Unknown evidence type."),
    };

    public static string? DescribeScope(ChronicleEvidenceScope scope) => scope switch
    {
        ChronicleEvidenceScope.LocalArchiveRecords => AppLanguage.Text("Local archive records"),
        ChronicleEvidenceScope.LocalGachaRecords => AppLanguage.Text("Local gacha records"),
        ChronicleEvidenceScope.DeclaredCompleteHistory => AppLanguage.Text("History declared complete"),
        ChronicleEvidenceScope.AccountHistory => AppLanguage.Text("Account history"),
        _ => null,
    };
}
