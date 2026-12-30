// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Saves the personal section (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffPersonal : PacketBase<SaveStaffPersonal>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>.</summary>
    public const int MaxName = 128 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Nationality"/>.</summary>
    public const int MaxNationality = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Residence"/>.</summary>
    public const int MaxResidence = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Phone"/>.</summary>
    public const int MaxPhone = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="EmergencyName"/>.</summary>
    public const int MaxEmergencyName = 128 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="EmergencyRelation"/>.</summary>
    public const int MaxEmergencyRelation = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="EmergencyPhone"/>.</summary>
    public const int MaxEmergencyPhone = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Email"/>.</summary>
    public const int MaxEmail = 254 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffPersonal;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Name.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gender.</summary>
    [SerializeOrder(3)]
    public MemberGender Gender { get; set; }

    /// <summary>Birth date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(4)]
    public int BirthDate { get; set; }

    /// <summary>Nationality.</summary>
    [SerializeOrder(5)]
    public string Nationality { get; set; } = string.Empty;

    /// <summary>Residence.</summary>
    [SerializeOrder(6)]
    public string Residence { get; set; } = string.Empty;

    /// <summary>Phone number.</summary>
    [SerializeOrder(7)]
    public string Phone { get; set; } = string.Empty;

    /// <summary>Name of the emergency contact.</summary>
    [SerializeOrder(8)]
    public string EmergencyName { get; set; } = string.Empty;

    /// <summary>Relation of the emergency contact.</summary>
    [SerializeOrder(9)]
    public string EmergencyRelation { get; set; } = string.Empty;

    /// <summary>Phone number of the emergency contact.</summary>
    [SerializeOrder(10)]
    public string EmergencyPhone { get; set; } = string.Empty;

    /// <summary>Contact e-mail.</summary>
    [SerializeOrder(11)]
    public string Email { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            failureReason = "Name exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Nationality, MaxNationality))
        {
            failureReason = "Nationality exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Residence, MaxResidence))
        {
            failureReason = "Residence exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Phone, MaxPhone))
        {
            failureReason = "Phone exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.EmergencyName, MaxEmergencyName))
        {
            failureReason = "EmergencyName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.EmergencyRelation, MaxEmergencyRelation))
        {
            failureReason = "EmergencyRelation exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.EmergencyPhone, MaxEmergencyPhone))
        {
            failureReason = "EmergencyPhone exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Email, MaxEmail))
        {
            failureReason = "Email exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
