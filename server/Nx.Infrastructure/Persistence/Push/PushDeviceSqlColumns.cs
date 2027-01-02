// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Push;

/// <summary>What the statements that write push rows share: a row is queued only for a member a push can reach.</summary>
internal static class PushDeviceSqlColumns
{
    // To be closed by the member's id and the closing parenthesis. $1 is the organization, as in every statement that uses it.
    // Whether the session of the device still lives is decided at delivery.
    internal const string ActiveDeviceOfMember = """
        EXISTS (SELECT 1 FROM push_device d
        WHERE d.organization_id = $1 AND d.invalidated_at IS NULL AND d.member_id =
        """;
}
