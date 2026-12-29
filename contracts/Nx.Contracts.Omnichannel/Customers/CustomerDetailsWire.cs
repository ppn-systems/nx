// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;
using Nx.Contracts.Identity.Members;

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>
/// What is known about a customer beyond name and phone.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CustomerDetailsWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CustomerDetailsWire Create() => new();

    /// <summary>The version a change names; a change based on another one is refused as stale.</summary>
    [SerializeOrder(0)]
    public long Version { get; set; }

    /// <summary>Day of birth; <c>0</c> without a birthday.</summary>
    [SerializeOrder(1)]
    public byte BirthDay { get; set; }

    /// <summary>Month of birth; <c>0</c> without a birthday.</summary>
    [SerializeOrder(2)]
    public byte BirthMonth { get; set; }

    /// <summary>Year of birth; <c>0</c> = not given.</summary>
    [SerializeOrder(3)]
    public short BirthYear { get; set; }

    /// <summary>E-mail address, or empty.</summary>
    [SerializeOrder(4)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Gender; <see cref="MemberGender.Unspecified"/> = not given.</summary>
    [SerializeOrder(5)]
    public MemberGender Gender { get; set; }
}
