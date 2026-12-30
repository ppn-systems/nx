// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Links a record to an account, with a sentence for every refusal.</summary>
public static class StaffLinking
{
    /// <summary>Key of "this account already has a record".</summary>
    public const string AccountTaken = "Staff_Error_AccountTaken";

    /// <summary>
    /// Reads the record and links it, once more when it changed in between. A record that is linked to this account already
    /// (an answer that was lost) counts as done.
    /// </summary>
    /// <returns>Null when linked, otherwise the localization key of why not.</returns>
    public static async Task<string?> LinkAsync(IStaffRecordSocketClient? client, Guid recordId, Guid accountId, CancellationToken ct = default)
    {
        if (client is null)
        {
            return ScreenErrors.Network;
        }

        try
        {
            OpStatus status = OpStatus.Stale;
            for (int attempt = 0; attempt < 2 && status == OpStatus.Stale; attempt++)
            {
                (OpStatus read, StaffRecordSnapshot? record) = await client.GetAsync(recordId, ct).ConfigureAwait(false);
                if (read != OpStatus.Ok || record is null)
                {
                    return read == OpStatus.NotFound ? "Staff_Error_LinkGone" : ScreenErrors.ForStatus(read);
                }

                if (record.AccountMemberId == accountId)
                {
                    return null;
                }

                if (record.AccountMemberId != Guid.Empty)
                {
                    return "Staff_Error_RecordTaken";
                }

                status = await client.SetAccountAsync(recordId, record.Version, accountId, ct).ConfigureAwait(false);
            }

            return status == OpStatus.Ok ? null
                : status == OpStatus.Conflict ? AccountTaken
                : status == OpStatus.NotFound ? "Staff_Error_LinkGone"
                : ScreenErrors.ForStatus(status);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            return ScreenErrors.ForException(ex);
        }
    }
}
