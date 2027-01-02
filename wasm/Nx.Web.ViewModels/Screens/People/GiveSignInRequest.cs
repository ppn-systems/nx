// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.People;

// Makes the account of a person who has a record, and says what a refusal means.
internal static class GiveSignInRequest
{
    internal static async Task<Outcome> GiveAsync(
        IStaffRecordSocketClient client,
        Guid recordId,
        long version,
        SignInGrant grant,
        CancellationToken ct)
    {
        GiveSignInOutcome granted = await client.GiveSignInAsync(recordId, version, grant, ct).ConfigureAwait(false);
        if (granted.Status == OpStatus.Ok)
        {
            return new Outcome(granted.MemberId, FirstPasswordCounts: false, null, FormField.None, 0);
        }

        if (granted.MinPasswordLength > 0)
        {
            return new Outcome(Guid.Empty, false, ScreenErrors.PasswordTooShort, FormField.Password, granted.MinPasswordLength);
        }

        if (granted.Status is OpStatus.Conflict or OpStatus.Stale)
        {
            // An earlier send whose answer was lost may have made the account: the record says so.
            (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(recordId, ct).ConfigureAwait(false);
            if (read == OpStatus.Ok && present is not null && present.AccountMemberId != Guid.Empty)
            {
                return new Outcome(present.AccountMemberId, FirstPasswordCounts: true, null, FormField.None, 0);
            }
        }

        string key = granted.Status == OpStatus.Forbidden ? "Person_Error_NeedsAdmin"
            : granted.Status == OpStatus.Conflict ? "Person_Error_EmailTaken"
            : granted.Status == OpStatus.Stale ? "Staff_Error_Stale"
            : ScreenErrors.ForStatus(granted.Status);
        return new Outcome(Guid.Empty, false, key, granted.Status == OpStatus.Conflict ? FormField.Email : FormField.None, 0);
    }

    // AccountId is empty when nothing was made; FirstPasswordCounts says an earlier send made it.
    internal sealed record Outcome(Guid AccountId, bool FirstPasswordCounts, string? ErrorKey, FormField Field, int MinPasswordLength);
}
