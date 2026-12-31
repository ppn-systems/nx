// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Members;

/// <summary>The picture a member set of themselves.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MemberPictureWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static MemberPictureWire Create() => new();

    /// <summary>Member.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Storage object of the picture; a new picture is a new object.</summary>
    [SerializeOrder(1)]
    public Guid AvatarObjectId { get; set; }
}
