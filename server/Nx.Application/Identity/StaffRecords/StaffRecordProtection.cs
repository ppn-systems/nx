// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>Whether the protected values of an organization can be opened with the key this server has.</summary>
internal static class StaffRecordProtection
{
    public static StaffProtectionState StateOf(
        IStaffValueProtector? protector,
        ILogger logger,
        RequestContext context,
        byte[]? keyCheck)
    {
        if (protector is null)
        {
            return StaffProtectionState.NoKey;
        }

        if (keyCheck is null || protector.CanOpenCheck(context.OrganizationId, keyCheck))
        {
            return StaffProtectionState.Available;
        }

        logger.StaffRecordKeyMismatch(context.OrganizationId.Value);
        return StaffProtectionState.WrongKey;
    }
}
