// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage;

/// <summary>The answer for one picture of a link request.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PictureLinkWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PictureLinkWire Create() => new();

    /// <summary>Message asked for.</summary>
    [SerializeOrder(0)]
    public Guid MessageId { get; set; }

    /// <summary>Ok, NotFound, Forbidden (the room forbids sharing), RateLimited (the hour's limit) or Unavailable (try again).</summary>
    [SerializeOrder(1)]
    public OpStatus Status { get; set; }

    /// <summary>Link to the original; a bearer credential.</summary>
    [SerializeOrder(2)]
    public string Url { get; set; } = string.Empty;

    /// <summary>Name of the file, only when opening or downloading.</summary>
    [SerializeOrder(3)]
    public string FileName { get; set; } = string.Empty;
}
