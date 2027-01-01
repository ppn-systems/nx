// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Contacts.C2S;

/// <summary>
/// Sets the agent-edited name and phone of a contact. An empty string clears the override. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateContact : PacketBase<UpdateContact>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="DisplayName"/>; must equal <c>ContactService.MaxDisplayNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDisplayName = 100 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Phone"/>; must equal <c>IdentityValidationPolicy.MaxPhoneNumberLength</c> (contact phone numbers share the profile phone bound) plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxPhone = 32 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpdateContact;

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>Display name override.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Phone number.</summary>
    [SerializeOrder(2)]
    public string Phone { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.DisplayName, MaxDisplayName))
        {
            failureReason = "DisplayName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Phone, MaxPhone))
        {
            failureReason = "Phone exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
