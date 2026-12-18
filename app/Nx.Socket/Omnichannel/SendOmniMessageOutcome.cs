// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Client outcome of <c>SendOmniReply</c> or <c>AddOmniInternalNote</c>.
/// </summary>
public sealed record SendOmniMessageOutcome(
    OpStatus Status,
    Guid MessageId,
    long Seq,
    long CreatedAtUnixMs)
{
    /// <summary>Gets a value indicating whether the send succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
