// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>A directory of 250 members that a substitute session searches one page at a time.</summary>
internal sealed class PagedDirectory
{
    public const int Count = 250;
    public const int PageSize = 30;

    private readonly Dictionary<string, TaskCompletionSource> _held = [];
    private readonly Dictionary<string, TaskCompletionSource> _requested = [];

    public PagedDirectory(IWorkspaceSession session)
    {
        this.Members =
        [
            .. Enumerable.Range(1, Count).Select(static i => new ConversationMemberItem
            {
                MemberId = Id(i),
                DisplayName = string.Create(CultureInfo.InvariantCulture, $"Người {i:D3}"),
                Email = string.Create(CultureInfo.InvariantCulture, $"u{i:D3}@example.test"),
            }),
        ];
        _ = session.MemberDirectory.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<MemberSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(call => this.SearchAsync(call.Arg<string>(), call.Arg<MemberSearchCursor?>()));
        _ = session.MemberDirectory.ResolveMemberNamesAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyDictionary<Guid, string>>(this.Members
                .Where(m => call.Arg<IReadOnlyList<Guid>>().Contains(m.MemberId))
                .ToDictionary(static m => m.MemberId, static m => m.DisplayName)));
    }

    public IReadOnlyList<ConversationMemberItem> Members { get; }

    /// <summary>Texts the session was asked for, one entry per request.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>While true every search is answered with a failure.</summary>
    public bool Failing { get; set; }

    public static Guid Id(int number)
        => Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-{number:D12}"));

    /// <summary>Keeps the answer for <paramref name="query"/> back until the returned source completes.</summary>
    public TaskCompletionSource Hold(string query)
        => _held[query] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once <paramref name="query"/> has been asked for.</summary>
    public Task Requested(string query) => this.Signal(query).Task;

    private TaskCompletionSource Signal(string query)
    {
        if (!_requested.TryGetValue(query, out TaskCompletionSource? signal))
        {
            signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _requested[query] = signal;
        }

        return signal;
    }

    // Answers even a cancelled request, as a reply already on the wire would.
    private async Task<MemberSearchPage> SearchAsync(string query, MemberSearchCursor? after)
    {
        this.Requests.Add(query);
        _ = this.Signal(query).TrySetResult();
        if (_held.TryGetValue(query, out TaskCompletionSource? held))
        {
            await held.Task.ConfigureAwait(true);
        }

        if (this.Failing)
        {
            return new MemberSearchPage(OpStatus.Fault, [], null);
        }

        FoldedQuery folded = FoldedQuery.Create(query);
        List<ConversationMemberItem> matches = [.. this.Members.Where(m => folded.Matches(m.DisplayName) || folded.Matches(m.Email))];
        int start = after is { } cursor ? int.Parse(cursor.SortName, CultureInfo.InvariantCulture) : 0;
        List<ConversationMemberItem> page = [.. matches.Skip(start).Take(PageSize)];
        int next = start + page.Count;
        return new MemberSearchPage(
            OpStatus.Ok,
            page,
            next < matches.Count ? new MemberSearchCursor(next.ToString(CultureInfo.InvariantCulture), page[^1].MemberId) : null);
    }
}
