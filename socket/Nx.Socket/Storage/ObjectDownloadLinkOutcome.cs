// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Socket.Storage;

/// <summary>
/// Result of requesting a finished download link. Not a record: the link is a credential and must not appear in a
/// generated text form.
/// </summary>
/// <param name="status">Operation status.</param>
/// <param name="url">The signed URL.</param>
public sealed class ObjectDownloadLinkOutcome(OpStatus status, string url)
{
    /// <summary>Gets the operation status.</summary>
    public OpStatus Status { get; } = status;

    /// <summary>Gets the signed URL.</summary>
    public string Url { get; } = url;
}
