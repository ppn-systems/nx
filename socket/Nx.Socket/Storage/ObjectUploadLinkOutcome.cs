// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Storage;

/// <summary>
/// Result of requesting a finished upload link. Not a record: the link is a credential and must not appear in a
/// generated text form.
/// </summary>
/// <param name="status">Operation status.</param>
/// <param name="objectId">The pending object.</param>
/// <param name="url">The signed URL.</param>
/// <param name="contentType">The content type the PUT must declare.</param>
/// <param name="headers">The further signed headers of the PUT.</param>
public sealed class ObjectUploadLinkOutcome(
    OpStatus status,
    Guid objectId,
    string url,
    string contentType,
    IReadOnlyDictionary<string, string> headers)
{
    /// <summary>Gets the operation status.</summary>
    public OpStatus Status { get; } = status;

    /// <summary>Gets the pending object.</summary>
    public Guid ObjectId { get; } = objectId;

    /// <summary>Gets the signed URL.</summary>
    public string Url { get; } = url;

    /// <summary>Gets the content type the PUT must declare.</summary>
    public string ContentType { get; } = contentType;

    /// <summary>Gets the further signed headers of the PUT.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; } = headers;
}
