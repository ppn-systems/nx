// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.Tests;

/// <summary>
/// Makes a member client answer the search and the single profile as the server does: matches by name or email without
/// accents, in folded name order, in pages with a cursor.
/// </summary>
internal static class FakeMemberDirectory
{
    /// <summary>Members named "Member 0000" and so on, so that their order is their number.</summary>
    public static IReadOnlyList<OrganizationMemberSnapshot> Numbered(int count)
        => [.. Enumerable.Range(0, count).Select(static i => new OrganizationMemberSnapshot(
            Id(i),
            "Member " + i.ToString("D4", CultureInfo.InvariantCulture),
            "m" + i.ToString("D4", CultureInfo.InvariantCulture) + "@example.test"))];

    public static Guid Id(int number) => new(number + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    public static void Serve(IMemberSocketClient client, IReadOnlyList<OrganizationMemberSnapshot> members, OpStatus status = OpStatus.Ok)
    {
        _ = client.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(status == OpStatus.Ok
                ? Page(members, call.ArgAt<string>(0), call.ArgAt<int>(1), call.ArgAt<string>(2), call.ArgAt<Guid>(3))
                : new MemberSearchSnapshot(status, [], false, string.Empty, Guid.Empty)));
        _ = client.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            Guid id = call.ArgAt<Guid>(0);
            OrganizationMemberSnapshot? member = members.FirstOrDefault(m => m.MemberId == id);
            return Task.FromResult<(OpStatus, MemberProfileSnapshot?)>(member is null
                ? (OpStatus.NotFound, null)
                : (OpStatus.Ok, new MemberProfileSnapshot(id, member.DisplayName, member.Email, string.Empty, string.Empty, MemberGender.Unspecified, 0, 0, 0, Guid.Empty, Guid.Empty)));
        });
    }

    /// <summary>Lets the typing pause pass and waits for the answer.</summary>
    public static async Task TypeAsync(MemberSearch search, string text, FakeTimeProvider time)
    {
        search.SetQuery(text);
        time.Advance(MemberSearch.Debounce);
        await search.Settled.ConfigureAwait(true);
    }

    /// <summary>Types on the real clock: for a test that does not drive time.</summary>
    public static async Task SetAndWaitAsync(this MemberSearch search, string text)
    {
        search.SetQuery(text);
        await search.Settled.ConfigureAwait(true);
    }

    /// <summary>The number of search requests sent so far.</summary>
    public static int Searches(IMemberSocketClient client)
        => client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IMemberSocketClient.SearchOrganizationMembersAsync));

    /// <summary>The number of single profiles asked for so far.</summary>
    public static int Lookups(IMemberSocketClient client)
        => client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IMemberSocketClient.GetMemberProfileAsync));

    private static MemberSearchSnapshot Page(IReadOnlyList<OrganizationMemberSnapshot> members, string query, int size, string afterName, Guid afterId)
    {
        string needle = VietnameseText.FoldQuery(query);
        List<(string Name, OrganizationMemberSnapshot Member)> rows = [.. members
            .Where(m => VietnameseText.ContainsPrefolded(VietnameseText.Fold(m.DisplayName), needle)
                || VietnameseText.ContainsPrefolded(VietnameseText.Fold(m.Email), needle))
            .Select(static m => (Name: VietnameseText.Fold(m.DisplayName), Member: m))
            .OrderBy(static r => r.Name, StringComparer.Ordinal)
            .ThenBy(static r => r.Member.MemberId)
            .Where(r => afterId == Guid.Empty
                || string.CompareOrdinal(r.Name, afterName) > 0
                || (r.Name == afterName && r.Member.MemberId.CompareTo(afterId) > 0))];
        bool more = rows.Count > size;
        List<(string Name, OrganizationMemberSnapshot Member)> page = [.. rows.Take(size)];
        return new MemberSearchSnapshot(
            OpStatus.Ok,
            [.. page.Select(static r => r.Member)],
            more,
            more ? page[^1].Name : string.Empty,
            more ? page[^1].Member.MemberId : Guid.Empty);
    }
}
