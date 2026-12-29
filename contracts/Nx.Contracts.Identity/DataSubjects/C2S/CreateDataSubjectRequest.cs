// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.DataSubjects.C2S;

/// <summary>
/// Organization-admin request creating a member export, a member erasure, a customer-contact export or erasure, or a Zalo group-sender export or anonymisation (kinds 4 and 5).
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateDataSubjectRequest : PacketBase<CreateDataSubjectRequest>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Confirmation"/>; must equal <c>IdentityValidationPolicy.MaxEmailLength</c> (the typed confirmation equals the subject email or display name) plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxConfirmation = 254 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="TargetProviderUserId"/>; must equal <c>GroupSenderPolicy.MaxProviderUserIdLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxTargetProviderUserId = 128 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.CreateDataSubjectRequest;

    /// <summary>Request kind.</summary>
    [SerializeOrder(0)]
    public DataSubjectRequestKind Kind { get; set; }

    /// <summary>Subject member (kinds 1 and 2), otherwise empty.</summary>
    [SerializeOrder(1)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Subject customer contact (kinds 3 and 6), otherwise empty.</summary>
    [SerializeOrder(2)]
    public Guid TargetContactId { get; set; }

    /// <summary>Typed confirmation for erasure kinds (empty for export); never stored or logged.</summary>
    [SerializeOrder(3)]
    public string Confirmation { get; set; } = string.Empty;

    /// <summary>Channel account of a group sender (kinds 4 and 5), otherwise empty.</summary>
    [SerializeOrder(4)]
    public Guid TargetChannelAccountId { get; set; }

    /// <summary>Provider user id of a group sender (kinds 4 and 5), otherwise empty; never logged.</summary>
    [SerializeOrder(5)]
    public string TargetProviderUserId { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Confirmation, MaxConfirmation))
        {
            failureReason = "Confirmation exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.TargetProviderUserId, MaxTargetProviderUserId))
        {
            failureReason = "TargetProviderUserId exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
