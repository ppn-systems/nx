// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Adds or corrects an event (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffEventEntry : PacketBase<SaveStaffEventEntry>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Text"/>.</summary>
    public const int MaxText = 1000 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffEventEntry;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Row id, made by the client.</summary>
    [SerializeOrder(2)]
    public Guid RowId { get; set; }

    /// <summary>Kind.</summary>
    [SerializeOrder(3)]
    public StaffEventKind Kind { get; set; }

    /// <summary>Date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(4)]
    public int Date { get; set; }

    /// <summary>Text.</summary>
    [SerializeOrder(5)]
    public string Text { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Text, MaxText))
        {
            failureReason = "Text exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
