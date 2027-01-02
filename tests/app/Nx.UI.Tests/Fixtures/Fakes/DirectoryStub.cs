// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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

/// <summary>Makes a substitute session search and name members of a small fixed directory.</summary>
internal static class DirectoryStub
{
    /// <summary>One page holds every match; <paramref name="self"/> is left out, as the real session does.</summary>
    public static void Answers(IWorkspaceSession session, IReadOnlyList<ConversationMemberItem> directory, Guid self = default)
    {
        _ = session.MemberDirectory.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<MemberSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                FoldedQuery folded = FoldedQuery.Create(call.Arg<string>());
                return Task.FromResult(new MemberSearchPage(
                    OpStatus.Ok,
                    [.. directory.Where(m => m.MemberId != self && (folded.Matches(m.DisplayName) || folded.Matches(m.Email)))],
                    null));
            });
        _ = session.MemberDirectory.ResolveMemberNamesAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyDictionary<Guid, string>>(directory
                .Where(m => call.Arg<IReadOnlyList<Guid>>().Contains(m.MemberId))
                .ToDictionary(static m => m.MemberId, static m => m.DisplayName)));
    }
}
