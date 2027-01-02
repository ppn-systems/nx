// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeMemberDirectory? _memberDirectoryCalls;

    /// <inheritdoc />
    public IMemberDirectoryWorkspaceSession MemberDirectory => _memberDirectoryCalls ??= new FakeMemberDirectory(this);

    private sealed class FakeMemberDirectory(FakeWorkspaceSession session) : IMemberDirectoryWorkspaceSession
    {
        /// <inheritdoc />
        public Task<MemberSearchPage> SearchOrganizationMembersAsync(
            string query,
            MemberSearchCursor? after = null,
            CancellationToken ct = default)
        {
            _ = ct;
            FoldedQuery folded = FoldedQuery.Create(query);
            List<ConversationMemberItem> matches =
            [
                .. session.BuildDirectory()
                    .Where(m => m.MemberId != session.Account.MemberId && (folded.Matches(m.DisplayName) || folded.Matches(m.Email)))
                    .OrderBy(static m => VietnameseTextFolder.Fold(m.DisplayName), StringComparer.Ordinal)
                    .ThenBy(static m => m.MemberId),
            ];

            // Every match fits one page of seed data.
            _ = after;
            return Task.FromResult(new MemberSearchPage(OpStatus.Ok, matches, null));
        }

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(
            IReadOnlyList<Guid> memberIds,
            CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(session.BuildDirectory()
                .Where(m => memberIds.Contains(m.MemberId))
                .ToDictionary(static m => m.MemberId, static m => m.DisplayName));
        }
    }
}
