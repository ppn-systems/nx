// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>Files of one sender.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LibrarySenderWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static LibrarySenderWire Create() => new();

    /// <summary>The member, the customer or the group chat conversation.</summary>
    [SerializeOrder(0)]
    public Guid Id { get; set; }

    /// <summary>Name of the sender.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The member was erased.</summary>
    [SerializeOrder(2)]
    public bool IsErased { get; set; }

    /// <summary>The sender is a customer.</summary>
    [SerializeOrder(3)]
    public bool IsCustomer { get; set; }

    /// <summary>The files of the members of one customer group chat, who are not named.</summary>
    [SerializeOrder(4)]
    public bool IsGroupMember { get; set; }

    /// <summary>Files.</summary>
    [SerializeOrder(5)]
    public long Count { get; set; }

    /// <summary>Their stored bytes.</summary>
    [SerializeOrder(6)]
    public long SizeBytes { get; set; }
}
