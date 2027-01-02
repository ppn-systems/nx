// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.Organizations;

/// <summary>PostgreSQL-backed organization chat-settings store tests: one transaction, no-op on equal value, tenant isolation.</summary>
[Trait("Category", "Integration")]
public sealed class OrganizationSettingsStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private PostgresOrganizationStore? _store;

    public async Task InitializeAsync()
    {
        await this._postgres.StartAsync().ConfigureAwait(false);
        this._store = new PostgresOrganizationStore(_postgres.Runtime);
    }

    public async Task DisposeAsync() => await _postgres.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SetChatReceiptsEnabled_UpdatesColumn_AndInsertsAuditRowInOneTransaction()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("settings-a").ConfigureAwait(true);
        MemberId actor = MemberId.NewVersion7();

        OpStatus status = await this._store!.SetChatReceiptsEnabledAsync(organization, actor, false, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.False(await this.ReceiptsAsync(organization).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync(
            "SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = $2 AND actor_member_id = $3 AND target_kind = 0 AND detail_json IS NULL",
            organization.Value,
            (short)AuditAction.ChatReceiptsDisabled,
            actor.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetChatReceiptsEnabled_SameValue_ChangesNothingAndInsertsNoAuditRow()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("settings-same").ConfigureAwait(true);

        OpStatus status = await this._store!.SetChatReceiptsEnabledAsync(organization, MemberId.NewVersion7(), true, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(await this.ReceiptsAsync(organization).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", organization.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetChatReceiptsEnabled_OtherOrganizationSession_LeavesFirstOrganizationUntouched()
    {
        OrganizationId a = await this.SeedOrganizationAsync("settings-iso-a").ConfigureAwait(true);
        OrganizationId b = await this.SeedOrganizationAsync("settings-iso-b").ConfigureAwait(true);

        OpStatus status = await this._store!.SetChatReceiptsEnabledAsync(b, MemberId.NewVersion7(), false, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.False(await this.ReceiptsAsync(b).ConfigureAwait(true));
        Assert.True(await this.ReceiptsAsync(a).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", a.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", b.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetChatReceiptsEnabled_UnknownOrganization_ReturnsNotFound()
    {
        OpStatus status = await this._store!
            .SetChatReceiptsEnabledAsync(OrganizationId.NewVersion7(), MemberId.NewVersion7(), false, s_now)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
    }

    [Fact]
    public async Task SetChatReceiptsEnabled_AuditInsertFails_RollsBackTheUpdate()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("settings-rollback").ConfigureAwait(true);
        await _postgres.ExecAsync(
            """
            CREATE FUNCTION nx_it_fail_audit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'forced audit failure'; END $$;
            """).ConfigureAwait(true);
        await _postgres.ExecAsync(
            "CREATE TRIGGER nx_it_fail_audit BEFORE INSERT ON audit_log FOR EACH ROW EXECUTE FUNCTION nx_it_fail_audit();").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(
            () => this._store!.SetChatReceiptsEnabledAsync(organization, MemberId.NewVersion7(), false, s_now)).ConfigureAwait(true);

        Assert.True(await this.ReceiptsAsync(organization).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", organization.Value).ConfigureAwait(true));
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await new PostgresOrganizationStore(_postgres.Runtime).UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);
        return organization;
    }

    private async Task<bool> ReceiptsAsync(OrganizationId organization)
        => (await this._store!.GetOrganizationAsync(organization).ConfigureAwait(false))!.ChatReceiptsEnabled;

    private async Task<long> ScalarAsync(string sql, params object[] args)
    {
        NpgsqlConnection conn = await _postgres.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object arg in args)
            {
                _ = cmd.Parameters.AddWithValue(arg);
            }

            return Convert.ToInt64(await cmd.ExecuteScalarAsync().ConfigureAwait(false), CultureInfo.InvariantCulture);
        }
    }
}
