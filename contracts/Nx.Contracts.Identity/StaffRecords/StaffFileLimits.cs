// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>What a file of a staff record may be. The server enforces these; a client reads them to say so beforehand.</summary>
public static class StaffFileLimits
{
    /// <summary>Largest file, in bytes (25 MB).</summary>
    public const long MaxBytes = 25L * 1024 * 1024;

    /// <summary>Most files of one record.</summary>
    public const int MaxFilesPerRecord = 100;

    /// <summary>Longest file name.</summary>
    public const int MaxName = 200;

    /// <summary>The accepted content types: PDF, JPEG, PNG, WebP and Word.</summary>
    public static IReadOnlyList<string> ContentTypes { get; } =
    [
        "application/pdf",
        "image/jpeg",
        "image/png",
        "image/webp",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    ];
}
