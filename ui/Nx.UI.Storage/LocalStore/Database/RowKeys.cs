// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;

namespace Nx.UI.Storage.LocalStore.Database;

internal static class RowKeys
{
    /// <summary>The mark that the media cache of the account was emptied for this store.</summary>
    public static readonly Guid MediaEmptied = new("6d656469-6100-0000-0000-000000000001");

    /// <summary>The key of a kept message, which is identified by two ids.</summary>
    public static Guid Kept(Guid roomId, Guid clientMessageId)
    {
        Span<byte> both = stackalloc byte[32];
        _ = roomId.TryWriteBytes(both);
        _ = clientMessageId.TryWriteBytes(both[16..]);
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(both, hash);
        return new Guid(hash[..16]);
    }
}
