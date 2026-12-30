// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Changes the name, kind and link of a file (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChangeStaffFile : PacketBase<ChangeStaffFile>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>.</summary>
    public const int MaxName = StaffFileLimits.MaxName + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ChangeStaffFile;

    /// <summary>File id.</summary>
    [SerializeOrder(0)]
    public Guid FileId { get; set; }

    /// <summary>Version of the file the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Kind.</summary>
    [SerializeOrder(2)]
    public StaffFileKind Kind { get; set; }

    /// <summary>File name; dropped for the two ID card kinds.</summary>
    [SerializeOrder(3)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Contract row the file belongs to; <see cref="Guid.Empty"/> for none.</summary>
    [SerializeOrder(4)]
    public Guid ContractRowId { get; set; }

    /// <summary>Event the file belongs to; <see cref="Guid.Empty"/> for none.</summary>
    [SerializeOrder(5)]
    public Guid EventRowId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            failureReason = "Name exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
