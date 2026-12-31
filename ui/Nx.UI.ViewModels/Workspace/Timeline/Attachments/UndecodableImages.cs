// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;

namespace Nx.UI.ViewModels.Workspace.Timeline.Attachments;

/// <summary>
/// Image payloads whose decode has failed. Keyed by the array itself and held weakly: the state lasts as long as the
/// bytes do, so it survives a rebuild of rows, and new bytes for the same object start clean.
/// </summary>
public static class UndecodableImages
{
    private static readonly ConditionalWeakTable<byte[], object> s_failed = new();

    /// <summary>Records that <paramref name="bytes"/> cannot be decoded.</summary>
    public static void Add(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        s_failed.AddOrUpdate(bytes, s_failed);
    }

    /// <summary>True when a decode of <paramref name="bytes"/> has failed.</summary>
    public static bool Contains(byte[]? bytes) => bytes is not null && s_failed.TryGetValue(bytes, out _);
}
