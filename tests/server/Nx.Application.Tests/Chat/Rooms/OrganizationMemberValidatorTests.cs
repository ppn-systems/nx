// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

public sealed class OrganizationMemberValidatorTests
{
    [Fact]
    public async Task ValidateReplacementMembers_TooManyCandidates_IsInvalidBeforeAnythingIsRead()
    {
        IMemberDirectoryReader directory = Substitute.For<IMemberDirectoryReader>();
        List<MemberId> candidates = [.. Enumerable.Range(0, ChatDomainPolicy.MaxMemberIdsPerRequest + 1).Select(static _ => MemberId.NewVersion7())];

        (OpStatus status, List<MemberId> active) = await OrganizationMemberValidator
            .ValidateReplacementMembersAsync(directory, new OrganizationId(Guid.CreateVersion7()), candidates, new HashSet<MemberId>(candidates), CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(active);
        _ = await directory.DidNotReceiveWithAnyArgs().GetMemberStatusesAsync(default, default!, default).ConfigureAwait(true);
    }
}
