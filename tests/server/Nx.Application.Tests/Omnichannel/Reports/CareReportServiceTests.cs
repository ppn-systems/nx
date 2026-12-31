// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Reports;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Reports;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Reports;

/// <summary>Who may read the customer-care figures, and what the store is asked for.</summary>
public sealed class CareReportServiceTests
{
    private const long Day = 86_400_000;

    // 2026-12-18 00:00 at +07:00.
    private static readonly long s_from = new DateTimeOffset(2026, 12, 17, 17, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly MemberId s_member = MemberId.NewVersion7();

    private readonly InMemoryIdentityStore _identity = new();
    private readonly ICareReportStore _store = Substitute.For<ICareReportStore>();

    [Fact]
    public async Task WithoutThePermission_TheRequestIsRefused_AndNothingIsRead()
    {
        CareReportResult result = await this.AskAsync(s_from, s_from + Day, 420, Guid.Empty, "omnichannel.conversation.read").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Null(result.Report);
        Assert.Empty(_store.ReceivedCalls());
    }

    [Theory]
    [InlineData(0L, Day, 421)]
    [InlineData(0L, Day, 855)]
    [InlineData(1L, Day, 420)]
    [InlineData(0L, 0L, 420)]
    [InlineData(0L, 93 * Day, 420)]
    public async Task AnUnusablePeriod_IsInvalid(long fromShift, long length, int offset)
    {
        CareReportResult result = await this.AskAsync(s_from + fromShift, s_from + length, offset, Guid.Empty, Permissions.OmnichannelReportRead).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.ReceivedCalls());
    }

    [Fact]
    public async Task TheStoreIsAskedForTheCallersOrganization_AndAnUnknownAccountIsNotFound()
    {
        Guid account = Guid.CreateVersion7();

        CareReportResult result = await this.AskAsync(s_from, s_from + (92 * Day), 420, account, Permissions.OmnichannelReportRead).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        _ = await _store.Received(1).ReadAsync(
            s_organization,
            Arg.Is<CareReportPeriod>(static p => p.Days == 92),
            account,
            CareReportService.MaxMembers,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void OnlyOwnerAdminAndSupervisor_MayReadTheFigures()
    {
        IEnumerable<string> allowed = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UnixEpoch)
            .Where(static role => EffectivePermissionSet.FromDefinitions([role]).HasPermission(Permissions.OmnichannelReportRead))
            .Select(static role => role.Slug);

        Assert.Equal([SystemRoleCatalog.OwnerSlug, SystemRoleCatalog.AdminSlug, SystemRoleCatalog.SupervisorSlug], allowed);
    }

    private async Task<CareReportResult> AskAsync(long from, long to, int offset, Guid account, params string[] permissions)
    {
        await _identity.CreateProvisionedMemberAsync(
            s_organization,
            new MemberRecord
            {
                OrganizationId = s_organization,
                Id = s_member,
                DisplayName = "Member",
                EmailNormalized = "member@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = DateTimeOffset.UnixEpoch,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_member,
                TargetMemberId = s_member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = DateTimeOffset.UnixEpoch,
            }).ConfigureAwait(false);
        RequestContext context = new()
        {
            OrganizationId = s_organization,
            MemberId = s_member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };
        return await new CareReportService(_identity, _store).GetAsync(context, from, to, offset, account).ConfigureAwait(false);
    }
}
