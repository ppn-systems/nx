// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity;

public sealed class AuditLogServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ListAsync_WithoutAuditReadPermission_ReturnsForbidden()
    {
        StubReader reader = new(5);
        AuditLogService service = new(reader);

        (OpStatus status, IReadOnlyList<AuditLogListItem> items, bool hasMore, _) = await service
            .ListAsync(BuildContext(SystemRoleCatalog.MemberSlug), new AuditLogQuery { Limit = 10 })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(items);
        Assert.False(hasMore);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task ListAsync_FromNotBeforeTo_ReturnsInvalid()
    {
        AuditLogService service = new(new StubReader(5));

        (OpStatus status, _, _, _) = await service
            .ListAsync(
                BuildContext(SystemRoleCatalog.OwnerSlug),
                new AuditLogQuery { Limit = 10, FromUtc = s_now, ToUtc = s_now })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task ListAsync_MoreRowsThanLimit_SetsHasMore()
    {
        StubReader reader = new(3);
        AuditLogService service = new(reader);
        RequestContext ctx = BuildContext(SystemRoleCatalog.OwnerSlug);

        (OpStatus status, IReadOnlyList<AuditLogListItem> items, bool hasMore, _) = await service
            .ListAsync(ctx, new AuditLogQuery { Limit = 2 })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(2, items.Count);
        Assert.True(hasMore);
        Assert.Equal(3, reader.LastLimit);

        (_, IReadOnlyList<AuditLogListItem> all, bool noMore, _) = await service
            .ListAsync(ctx, new AuditLogQuery { Limit = 3 })
            .ConfigureAwait(true);

        Assert.Equal(3, all.Count);
        Assert.False(noMore);
    }

    private static RequestContext BuildContext(string roleSlug)
    {
        OrganizationId organizationId = OrganizationId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organizationId, s_now);
        OrganizationRoleDefinition? role = null;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                role = roles[i];
            }
        }

        Assert.NotNull(role);
        return new RequestContext(
            organizationId,
            MemberId.NewVersion7(),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([role]),
            1,
            1UL,
            CancellationToken.None);
    }

    private sealed class StubReader : IAuditLogReader
    {
        private readonly int _rows;

        public StubReader(int rows) => _rows = rows;

        public int Calls { get; private set; }

        public int LastLimit { get; private set; }

        public Task<AuditLogPage> ListAuditLogAsync(
            OrganizationId organizationId,
            AuditLogQuery query,
            CancellationToken ct = default)
        {
            this.Calls++;
            this.LastLimit = query.Limit;
            List<AuditLogListItem> items = [];
            for (int i = 0; i < Math.Min(_rows, query.Limit); i++)
            {
                items.Add(new AuditLogListItem
                {
                    Entry = AuditLogEntry.Create(organizationId, null, AuditAction.MemberProvisioned, s_now),
                });
            }

            return Task.FromResult(new AuditLogPage(items, PageTotal.Of(_rows)));
        }
    }
}
