// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Adds the customers of an imported file, one packet of lines at a time. Each line is answered on its own, by the rules of
/// <see cref="CreateCustomer"/>; existing customers are never changed.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ImportCustomers : PacketBase<ImportCustomers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most lines of one packet.</summary>
    public const int MaxLines = 50;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ImportCustomers;

    /// <summary>The lines, in the order of the file.</summary>
    [SerializeOrder(0)]
    public CustomerImportLineWire[] Lines { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Lines, MaxLines))
        {
            failureReason = "A field exceeds the wire bound.";
            return false;
        }

        for (int i = 0; i < this.Lines.Length; i++)
        {
            CustomerImportLineWire? line = this.Lines[i];
            if (line is null || !line.IsWithinBounds())
            {
                failureReason = "Lines contains an entry that exceeds the wire bound.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }
}
