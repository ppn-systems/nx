// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity;

/// <summary>Totals, several actions and reading upwards from a cursor, on PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class AuditLogPagingIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly AuditAction[] s_six =
    [
        AuditAction.MemberProvisioned,
        AuditAction.MemberDisabled,
        AuditAction.CustomRoleUpserted,
        AuditAction.MemberRolesUpdated,
        AuditAction.StaffRecordCreated,
        AuditAction.FileListViewed,
    ];

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await SqlMigrationRunner.MigrateAsync(_dataSource).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Total_EqualsTheRowsOverAllPages_ForWhatTheReaderMaySee(bool staffRecords, bool fileLibrary)
    {
        OrganizationId organization = await this.SeedAsync("al-total").ConfigureAwait(true);
        _ = await this.SeedAsync("al-total-other").ConfigureAwait(true);
        RequestContext reader = Reader(organization, staffRecords, fileLibrary);
        AuditLogService service = this.Service();

        List<AuditLogListItem> all = [];
        Guid? before = null;
        bool more;
        int total = -1;
        do
        {
            (OpStatus status, IReadOnlyList<AuditLogListItem> items, bool hasMore, PageTotal count) = await service
                .ListAsync(reader, new AuditLogQuery { Limit = 7, BeforeId = before }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, status);
            Assert.False(count.IsMore);
            Assert.True(total < 0 || total == count.Total, "The total is the same on every page.");
            total = count.Total;
            all.AddRange(items);
            before = items[^1].Entry.Id;
            more = hasMore;
        }
        while (more);

        // Twenty of each of six actions, and five changes that only tie an account, which a reader without staff records does not see.
        Assert.Equal(staffRecords ? 125 : 120, all.Count);
        Assert.Equal(all.Count, total);
        Assert.Equal(all.Count, all.Select(static i => i.Entry.Id).Distinct().Count());
        Assert.All(all, i => Assert.Equal(organization, i.Entry.OrganizationId));

        // A list about one member leaves out the file library rows about them without the right to it.
        (_, IReadOnlyList<AuditLogListItem> aboutThem, _, PageTotal aboutTotal) = await service
            .ListAsync(reader, new AuditLogQuery { Limit = 100, TargetMemberId = new MemberId(organization.Value) }).ConfigureAwait(true);
        Assert.Equal(aboutThem.Count, aboutTotal.Total);
        Assert.Equal(fileLibrary ? 2 : 1, aboutThem.Count);
    }

    [Fact]
    public async Task SixActionsInOneRequest_AreTheMergeOfSixRequests()
    {
        OrganizationId organization = await this.SeedAsync("al-six").ConfigureAwait(true);
        RequestContext reader = Reader(organization, true, true);
        AuditLogService service = this.Service();

        List<Guid> merged = [];
        int totals = 0;
        foreach (AuditAction action in s_six)
        {
            (_, IReadOnlyList<AuditLogListItem> items, _, PageTotal count) = await service
                .ListAsync(reader, new AuditLogQuery { Actions = [action], Limit = 100 }).ConfigureAwait(true);
            merged.AddRange(items.Select(static i => i.Entry.Id));
            totals += count.Total;
        }

        (_, IReadOnlyList<AuditLogListItem> six, bool hasMore, PageTotal total) = await service
            .ListAsync(reader, new AuditLogQuery { Actions = s_six, Limit = 100 }).ConfigureAwait(true);

        Assert.True(hasMore);
        Assert.Equal(totals, total.Total);
        Assert.Equal(merged.OrderByDescending(static i => i.ToString("N"), StringComparer.Ordinal).Take(100), six.Select(static i => i.Entry.Id));
    }

    [Fact]
    public async Task AfterTheFirstRowOfPageTwo_PageOneComesBack()
    {
        OrganizationId organization = await this.SeedAsync("al-up").ConfigureAwait(true);
        RequestContext reader = Reader(organization, true, true);
        AuditLogService service = this.Service();

        (_, IReadOnlyList<AuditLogListItem> one, _, _) = await service.ListAsync(reader, new AuditLogQuery { Limit = 10 }).ConfigureAwait(true);
        (_, IReadOnlyList<AuditLogListItem> two, _, _) = await service.ListAsync(reader, new AuditLogQuery { Limit = 10, BeforeId = one[^1].Entry.Id }).ConfigureAwait(true);
        (_, IReadOnlyList<AuditLogListItem> three, _, _) = await service.ListAsync(reader, new AuditLogQuery { Limit = 10, BeforeId = two[^1].Entry.Id }).ConfigureAwait(true);

        (_, IReadOnlyList<AuditLogListItem> back, bool newerThanBack, PageTotal total) = await service
            .ListAsync(reader, new AuditLogQuery { Limit = 10, AfterId = two[0].Entry.Id }).ConfigureAwait(true);
        (_, IReadOnlyList<AuditLogListItem> backFromThree, bool newerThanTwo, _) = await service
            .ListAsync(reader, new AuditLogQuery { Limit = 10, AfterId = three[0].Entry.Id }).ConfigureAwait(true);

        Assert.Equal(one.Select(static i => i.Entry.Id), back.Select(static i => i.Entry.Id));
        Assert.False(newerThanBack);
        Assert.Equal(125, total.Total);

        // Going upwards "more" means newer entries, and the page is the one next to the cursor.
        Assert.Equal(two.Select(static i => i.Entry.Id), backFromThree.Select(static i => i.Entry.Id));
        Assert.True(newerThanTwo);
    }

    [Fact]
    public async Task BothCursorsAndUnknownActions_AreRefused()
    {
        AuditLogService service = this.Service();
        RequestContext reader = Reader(OrganizationId.NewVersion7(), true, true);

        foreach (AuditLogQuery query in new AuditLogQuery[]
        {
            new() { Limit = 10, BeforeId = Guid.CreateVersion7(), AfterId = Guid.CreateVersion7() },
            new() { Limit = 10, Actions = [AuditAction.None] },
            new() { Limit = 10, Actions = [(AuditAction)250] },
            new() { Limit = 10, Actions = [.. Enumerable.Repeat(AuditAction.MemberDisabled, 17)] },
        })
        {
            (OpStatus status, _, _, _) = await service.ListAsync(reader, query).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, status);
        }
    }

    [Fact]
    public async Task Count_StopsOneBehindItsCap()
    {
        OrganizationId organization = await this.SeedAsync("al-cap").ConfigureAwait(true);
        Nx.Infrastructure.Persistence.Identity.Audit.PostgresAuditLogReader reader = new(_dataSource!);

        AuditLogPage capped = await reader.ListAuditLogAsync(organization, new AuditLogQuery { Limit = 5, CountCap = 124, ShowStaffRecords = true, ShowFileLibrary = true }).ConfigureAwait(true);
        AuditLogPage exact = await reader.ListAuditLogAsync(organization, new AuditLogQuery { Limit = 5, CountCap = 125, ShowStaffRecords = true, ShowFileLibrary = true }).ConfigureAwait(true);

        Assert.Equal(new PageTotal(124, true), capped.Total);
        Assert.Equal(new PageTotal(125, false), exact.Total);
    }

    private AuditLogService Service() => new(new Nx.Infrastructure.Persistence.Identity.Audit.PostgresAuditLogReader(_dataSource!));

    // Twenty rows of each of the six actions and five changes that only tie an account to a staff record; one member is the
    // target of one account row and of one file library row.
    private async Task<OrganizationId> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        PostgresIdentityStores stores = new(_dataSource!);
        await stores.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        Nx.Infrastructure.Persistence.Identity.Audit.PostgresAuditLogWriter writer = new(_dataSource!);
        MemberId target = new(organization.Value);
        for (int i = 0; i < 125; i++)
        {
            bool tie = i >= 120;
            AuditAction action = tie ? AuditAction.StaffRecordChanged : s_six[i % 6];
            AuditLogEntry entry = AuditLogEntry.Create(
                organization,
                null,
                action,
                s_now.AddSeconds(i),
                targetMemberId: i is 0 or 5 ? target : null,
                detailJson: tie ? """{"fields":["account"]}""" : null,
                targetKind: tie || action == AuditAction.StaffRecordCreated ? AuditTargetKind.StaffRecord : null);
            await writer.AppendAsync(organization, entry with { Id = Guid.CreateVersion7(s_now.AddSeconds(i)) }).ConfigureAwait(true);
        }

        return organization;
    }

    private static RequestContext Reader(OrganizationId organization, bool staffRecords, bool fileLibrary)
    {
        List<string> nodes = [Permissions.ComplianceAuditRead];
        if (staffRecords)
        {
            nodes.Add(Permissions.StaffRecordRead);
        }

        if (fileLibrary)
        {
            nodes.Add(Permissions.ComplianceFileRead);
        }

        OrganizationRoleDefinition role = new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = organization,
            Slug = "auditor",
            DisplayName = "Auditor",
            Priority = 10,
            AuthorityTier = PermissionLevel.USER,
            Permissions = nodes,
        };
        return new RequestContext(
            organization,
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
}
