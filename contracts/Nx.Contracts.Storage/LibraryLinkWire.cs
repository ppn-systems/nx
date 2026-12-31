// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage;

/// <summary>The answer for one file of a link request.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LibraryLinkWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static LibraryLinkWire Create() => new();

    /// <summary>Stored object asked for.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }

    /// <summary>Outcome for this file.</summary>
    [SerializeOrder(1)]
    public OpStatus Status { get; set; }

    /// <summary>Short-lived link to the original; empty unless the status is ok.</summary>
    [SerializeOrder(2)]
    public string Url { get; set; } = string.Empty;

    /// <summary>File name, when opening or downloading.</summary>
    [SerializeOrder(3)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Name of the group chat member who sent it, when opening or downloading.</summary>
    [SerializeOrder(4)]
    public string SenderName { get; set; } = string.Empty;
}
