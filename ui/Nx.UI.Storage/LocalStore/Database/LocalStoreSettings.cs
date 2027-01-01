// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Database.Abstractions.Storage;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>What a test changes about a store; the app opens with the defaults.</summary>
internal sealed record LocalStoreSettings
{
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Makes the device a folder is reached through; <see langword="null"/> is the file system.</summary>
    public Func<string, IStorageDevice>? Device { get; init; }

    /// <summary>Off only where a test searches the files for a text.</summary>
    public bool CompressSnapshots { get; init; } = true;

    /// <summary>How often a busy or forbidden folder is tried again, a quarter second apart: about 5 s.</summary>
    public int BusyAttempts { get; init; } = 20;
}
