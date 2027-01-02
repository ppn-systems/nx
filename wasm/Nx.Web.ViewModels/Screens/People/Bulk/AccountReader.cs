// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

// What the numbered list cannot take from its one page: named accounts, the count of active owners, every address of an
// account. All of it is read with the list of people, which waits when it is asked too often.
internal sealed class AccountReader(
    Func<IStaffRecordSocketClient?> client,
    Func<bool> isOffline,
    Func<TimeSpan, CancellationToken, Task> delay)
{
    private const int Step = 100;
    private const int Patience = 30;
    private static readonly TimeSpan s_pause = TimeSpan.FromSeconds(2);

    public async Task<(OpStatus Status, IReadOnlyList<MemberRow> Rows)> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        List<MemberRow> rows = [];
        foreach (Guid[] chunk in ids.Where(static id => id != Guid.Empty).Distinct().Chunk(Step))
        {
            (OpStatus status, PeoplePage? page) = await this.AskAsync(new PeopleQuery { AccountIds = chunk }, ct).ConfigureAwait(false);
            if (page is null)
            {
                return (status, []);
            }

            rows.AddRange(Rows(page));
        }

        return (OpStatus.Ok, rows);
    }

    // Counts only as far as the question "is this the last one" needs.
    public async Task<(OpStatus Status, int Count)> CountActiveOwnersAsync(Guid ownerRoleId, CancellationToken ct)
    {
        (OpStatus status, PeoplePage? page) = await this
            .AskAsync(new PeopleQuery { RoleId = ownerRoleId, Page = 1, Limit = Step }, ct).ConfigureAwait(false);
        return page is null ? (status, 0) : (OpStatus.Ok, Rows(page).Count(static r => r.Status != Nx.Contracts.Identity.Members.MemberStatus.Disabled));
    }

    public async Task<(OpStatus Status, IReadOnlyList<string> Emails)> ReadEmailsAsync(CancellationToken ct)
    {
        List<string> emails = [];
        PeopleCursor? after = null;
        do
        {
            (OpStatus status, PeoplePage? page) = await this
                .AskAsync(new PeopleQuery { After = after, Limit = Step }, ct).ConfigureAwait(false);
            if (page is null)
            {
                return (status, []);
            }

            emails.AddRange(page.People.Select(static p => p.AccountEmail).Where(static e => e.Length > 0));
            after = page.Next;
        }
        while (after is not null);

        return (OpStatus.Ok, emails);
    }

    private static IEnumerable<MemberRow> Rows(PeoplePage page)
        => page.People.Select(static p => p.Account).OfType<AdminMemberSnapshot>().Select(MembersScreen.RowOf);

    private async Task<(OpStatus Status, PeoplePage? Page)> AskAsync(PeopleQuery query, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            if (client() is not { } people || isOffline())
            {
                return (OpStatus.Unavailable, null);
            }

            (OpStatus status, PeoplePage? page) = await people.ListPeopleAsync(query, ct).ConfigureAwait(false);
            if (status != OpStatus.RateLimited || attempt >= Patience)
            {
                return (status, status == OpStatus.Ok ? page : null);
            }

            await delay(s_pause, ct).ConfigureAwait(false);
        }
    }
}
