// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>Real PostgreSQL behavior of the paged member search.</summary>
[Trait("Category", "Integration")]
public sealed class MemberSearchIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _dataSource;
    private PostgresIdentityStores? _identity;

    // The test login bypasses row-level security, so another organization's rows are kept out by the predicate alone.
    private PostgresMemberDirectory? _directory;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await SqlMigrationRunner.MigrateAsync(_dataSource).ConfigureAwait(false);
        _identity = new PostgresIdentityStores(_dataSource);
        _directory = new PostgresMemberDirectory(_dataSource);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Pages_CoverMoreThan200Members_ExactlyOnce_AcrossEqualNames()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("search-pages").ConfigureAwait(true);
        List<MemberId> expected = [];
        for (int i = 0; i < 205; i++)
        {
            string name = "Member " + i.ToString("D3", CultureInfo.InvariantCulture);
            expected.Add(await this.AddMemberAsync(organization, name, $"m{i}@x.vn").ConfigureAwait(true));
        }

        // Seven people with one name, more than a page, so a page border falls inside the equal names.
        List<MemberId> twins = [];
        for (int i = 0; i < 7; i++)
        {
            twins.Add(await this.AddMemberAsync(organization, "Trần Twin", $"twin{i}@x.vn").ConfigureAwait(true));
        }

        List<MemberId> seen = await this.ReadAllAsync(organization, string.Empty, pageSize: 3).ConfigureAwait(true);

        Assert.Equal(212, seen.Count);
        Assert.Equal(212, seen.Distinct().Count());
        Assert.Equal(expected, seen.Take(205));
        Assert.Equal(twins.OrderBy(static id => id.Value), seen.Skip(205));
        Assert.Equal(expected[204], Assert.Single(await this.ReadAllAsync(organization, "member 204", pageSize: 50).ConfigureAwait(true)));
    }

    [Fact]
    public async Task Text_IgnoresCaseAndAccents_AndMatchesNameOrEmail()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("search-text").ConfigureAwait(true);
        MemberId duc = await this.AddMemberAsync(organization, "Đỗ Văn Đức", "teacher.one@x.vn").ConfigureAwait(true);
        MemberId lan = await this.AddMemberAsync(organization, "Nguyễn Thị Lan", "lan.kho@x.vn").ConfigureAwait(true);

        foreach (string text in new[] { "do van duc", "ĐỨC", "Đỗ Văn", "TEACHER.ONE", "  duc  ", "Đỗ Văn Đức".Normalize(NormalizationForm.FormD), "Đức".Normalize(NormalizationForm.FormD) })
        {
            Assert.Equal(duc, Assert.Single(await this.ReadAllAsync(organization, text.Trim(), 50).ConfigureAwait(true)));
        }

        Assert.Equal(lan, Assert.Single(await this.ReadAllAsync(organization, "kho@", 50).ConfigureAwait(true)));
        Assert.Empty(await this.ReadAllAsync(organization, "khong-co-ai", 50).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("%", "100% Sure")]
    [InlineData("_", "under_score")]
    [InlineData("\\", @"back\slash")]
    public async Task LikeCharacters_ArePlainText(string text, string name)
    {
        OrganizationId organization = await this.SeedOrganizationAsync("search-like").ConfigureAwait(true);
        MemberId match = await this.AddMemberAsync(organization, name, "a@x.vn").ConfigureAwait(true);
        _ = await this.AddMemberAsync(organization, "Plain Name", "b@x.vn").ConfigureAwait(true);

        Assert.Equal(match, Assert.Single(await this.ReadAllAsync(organization, text, 50).ConfigureAwait(true)));
    }

    [Fact]
    public async Task DisabledErasedAndOtherOrganizationMembers_AreNeverFound()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("search-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("search-b").ConfigureAwait(true);
        MemberId active = await this.AddMemberAsync(organizationA, "Same Name", "active@x.vn").ConfigureAwait(true);
        MemberId disabled = await this.AddMemberAsync(organizationA, "Same Name", "disabled@x.vn").ConfigureAwait(true);
        MemberId erased = await this.AddMemberAsync(organizationA, "Same Name", "erased@x.vn").ConfigureAwait(true);
        MemberId foreign = await this.AddMemberAsync(organizationB, "Same Name", "foreign@x.vn").ConfigureAwait(true);
        await this.ExecuteAsync("UPDATE member SET status = $2 WHERE id = $1", disabled.Value, (short)MemberStatus.Disabled).ConfigureAwait(true);

        // What an erasure leaves behind.
        await this.ExecuteAsync(
            "UPDATE member SET status = $2, display_name = '', email_normalized = NULL WHERE id = $1",
            erased.Value,
            (short)MemberStatus.Disabled).ConfigureAwait(true);

        Assert.Equal(active, Assert.Single(await this.ReadAllAsync(organizationA, "same", 50).ConfigureAwait(true)));
        Assert.Equal(active, Assert.Single(await this.ReadAllAsync(organizationA, string.Empty, 50).ConfigureAwait(true)));
        Assert.Equal(foreign, Assert.Single(await this.ReadAllAsync(organizationB, "same", 50).ConfigureAwait(true)));

        // A cursor taken from the other organization is only a place in the order.
        IReadOnlyList<MemberSearchRow> after = await _directory!
            .SearchActiveMembersAsync(organizationA, string.Empty, new MemberSearchCursor("same name", new MemberId(Guid.Empty)), 50)
            .ConfigureAwait(true);
        Assert.Equal(active, Assert.Single(after).Member.Id);
    }

    private async Task<List<MemberId>> ReadAllAsync(OrganizationId organization, string text, int pageSize)
    {
        List<MemberId> ids = [];
        MemberSearchCursor? after = null;
        while (true)
        {
            IReadOnlyList<MemberSearchRow> rows = await _directory!
                .SearchActiveMembersAsync(organization, text, after, pageSize)
                .ConfigureAwait(false);
            ids.AddRange(rows.Select(static r => r.Member.Id));

            // A cursor that does not move would otherwise read the same page for ever.
            Assert.True(ids.Count <= 1000, "The pages never end.");
            if (rows.Count < pageSize)
            {
                return ids;
            }

            after = new MemberSearchCursor(rows[^1].SortName, rows[^1].Member.Id);
        }
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await _identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug + "-" + organization.Value.ToString("N"),
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);
        return organization;
    }

    private async Task<MemberId> AddMemberAsync(OrganizationId organization, string name, string email)
    {
        MemberId id = MemberId.NewVersion7();
        await _identity!.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = id,
                DisplayName = name,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [],
            AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        return id;
    }

    private async Task ExecuteAsync(string sql, params object[] values)
    {
        NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        await using (command.ConfigureAwait(false))
        {
            foreach (object value in values)
            {
                _ = command.Parameters.AddWithValue(value);
            }

            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
