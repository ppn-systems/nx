// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Adds a customer by hand.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateCustomer : PacketBase<CreateCustomer>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="DisplayName"/>.</summary>
    public const int MaxDisplayName = 100 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="PhoneNumber"/>.</summary>
    public const int MaxPhoneNumber = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Email"/>.</summary>
    public const int MaxEmail = 254 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.CreateCustomer;

    /// <summary>Name; required.</summary>
    [SerializeOrder(0)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Phone number, or empty. A number another customer has is refused.</summary>
    [SerializeOrder(1)]
    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Day of birth; <c>0</c> with a month of <c>0</c> = no birthday.</summary>
    [SerializeOrder(2)]
    public byte BirthDay { get; set; }

    /// <summary>Month of birth.</summary>
    [SerializeOrder(3)]
    public byte BirthMonth { get; set; }

    /// <summary>Year of birth; <c>0</c> = not given.</summary>
    [SerializeOrder(4)]
    public short BirthYear { get; set; }

    /// <summary>E-mail address, or empty.</summary>
    [SerializeOrder(5)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Gender.</summary>
    [SerializeOrder(6)]
    public MemberGender Gender { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.DisplayName, MaxDisplayName) || !WireBounds.Within(this.PhoneNumber, MaxPhoneNumber) || !WireBounds.Within(this.Email, MaxEmail))
        {
            failureReason = "A field exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
