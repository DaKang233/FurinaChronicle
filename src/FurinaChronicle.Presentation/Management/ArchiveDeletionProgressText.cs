// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.Presentation.Management;

public static class ArchiveDeletionProgressText
{
    public static string Format(ArchiveDeletionProgress progress)
    {
        string stage = progress.Stage switch
        {
            ArchiveDeletionStage.ClearingHistory => AppLanguage.Text("Clearing local history…"),
            ArchiveDeletionStage.RecordingDeletions when progress.Total > 0 =>
                AppLanguage.Format($"Recording deletions… {progress.Completed:N0}/{progress.Total:N0}"),
            ArchiveDeletionStage.Finalizing => AppLanguage.Text("Finalizing deletion…"),
            _ => AppLanguage.Text("Preparing deletion…"),
        };
        if (progress.Remaining is not TimeSpan remaining || remaining <= TimeSpan.Zero)
        {
            return stage;
        }

        string estimate = remaining.TotalSeconds >= 60
            ? AppLanguage.Format($"About {Math.Ceiling(remaining.TotalMinutes):N0} min left in this step")
            : AppLanguage.Format($"About {Math.Ceiling(remaining.TotalSeconds):N0} s left in this step");
        return $"{stage} · {estimate}";
    }
}
