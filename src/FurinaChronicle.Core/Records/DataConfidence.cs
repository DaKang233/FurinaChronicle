// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.Records;

// Retained for reading previously persisted Chronicle entries.
public enum DataConfidence
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Confirmed = 4,
}
