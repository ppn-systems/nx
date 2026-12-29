// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members;

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>One customer of an imported file, as a client sends it.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CustomerImportLineWire
{
    /// <summary>Wire-level bound for <see cref="DisplayName"/>.</summary>
    public const int MaxDisplayName = 100 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="PhoneNumber"/>.</summary>
    public const int MaxPhoneNumber = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Email"/>.</summary>
    public const int MaxEmail = 254 + WireBounds.TextSlack;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CustomerImportLineWire Create() => new();

    /// <summary>
    /// Made by the client for this line and kept when the line is sent again. It becomes the id of the contact, so a line is
    /// written once.
    /// </summary>
    [SerializeOrder(0)]
    public Guid Id { get; set; }

    /// <summary>Name; required.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Phone number, or empty.</summary>
    [SerializeOrder(2)]
    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Day of birth; <c>0</c> with a month of <c>0</c> = no birthday.</summary>
    [SerializeOrder(3)]
    public byte BirthDay { get; set; }

    /// <summary>Month of birth.</summary>
    [SerializeOrder(4)]
    public byte BirthMonth { get; set; }

    /// <summary>Year of birth; <c>0</c> = not given.</summary>
    [SerializeOrder(5)]
    public short BirthYear { get; set; }

    /// <summary>E-mail address, or empty.</summary>
    [SerializeOrder(6)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Gender.</summary>
    [SerializeOrder(7)]
    public MemberGender Gender { get; set; }

    /// <summary>Returns <see langword="true"/> when every bounded member is within its wire bound.</summary>
    public bool IsWithinBounds()
        => WireBounds.Within(this.DisplayName, MaxDisplayName)
            && WireBounds.Within(this.PhoneNumber, MaxPhoneNumber)
            && WireBounds.Within(this.Email, MaxEmail);
}
