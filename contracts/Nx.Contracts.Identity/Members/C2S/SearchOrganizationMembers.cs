// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Members.C2S;

/// <summary>
/// Searches the active members of the caller's organization by name or email, ignoring case and accents, ordered by
/// name. The two <c>After</c> fields are the cursor of the previous reply; both empty asks for the first page.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SearchOrganizationMembers : PacketBase<SearchOrganizationMembers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Maximum length of <see cref="Query"/>.</summary>
    public const int MaxQuery = 100;

    /// <summary>Maximum length of <see cref="AfterSortName"/>; folding a display name can lengthen it.</summary>
    public const int MaxAfterSortName = 512;

    /// <summary>Largest page the server returns; a request for more is refused.</summary>
    public const int MaxPageSize = 200;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SearchOrganizationMembers;

    /// <summary>Text to look for; empty matches every active member.</summary>
    [SerializeOrder(0)]
    public string Query { get; set; } = string.Empty;

    /// <summary>Members wanted (1..<see cref="MaxPageSize"/>).</summary>
    [SerializeOrder(1)]
    public int PageSize { get; set; }

    /// <summary>Cursor: the sort name of the last member of the previous page.</summary>
    [SerializeOrder(2)]
    public string AfterSortName { get; set; } = string.Empty;

    /// <summary>Cursor: the id of the last member of the previous page, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid AfterMemberId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Query, MaxQuery))
        {
            failureReason = nameof(this.Query);
            return false;
        }

        if (!WireBounds.Within(this.AfterSortName, MaxAfterSortName))
        {
            failureReason = nameof(this.AfterSortName);
            return false;
        }

        failureReason = null;
        return true;
    }
}
