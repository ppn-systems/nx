// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Seeding;
using Xunit;

namespace Nx.Application.Tests.Identity.Organizations;

[Trait("Category", "Integration")]
public sealed class PostgresOrganizationProfileIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private PostgresOrganizationStore? _store;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _store = new PostgresOrganizationStore(_postgres.Runtime);
    }

    public async Task DisposeAsync() => await _postgres.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Rename_StoresTheName_AndAuditsWithoutIt_OncePerChange()
    {
        (OrganizationId organization, MemberId admin) = await this.SeedOrganizationAsync("rename").ConfigureAwait(true);
        (OrganizationId other, _) = await this.SeedOrganizationAsync("rename-other").ConfigureAwait(true);

        (OpStatus status, OrganizationProfile? changed) = await _store!.RenameOrganizationAsync(organization, admin, "Trường Lê Lợi", s_now).ConfigureAwait(true);
        (OpStatus again, OrganizationProfile? unchanged) = await _store.RenameOrganizationAsync(organization, admin, "Trường Lê Lợi", s_now).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, OpStatus.Ok), (status, again));
        Assert.Equal("Trường Lê Lợi", changed?.Name);
        Assert.Null(unchanged);
        Assert.Equal("Trường Lê Lợi", (await _store.GetOrganizationAsync(organization).ConfigureAwait(true))!.Name);
        Assert.NotEqual("Trường Lê Lợi", (await _store.GetOrganizationAsync(other).ConfigureAwait(true))!.Name);
        Assert.Equal(1L, await _postgres.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_log WHERE organization_id = '{organization.Value}' AND action = {(short)AuditAction.OrganizationRenamed} AND detail_json IS NULL AND target_id IS NULL").ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await _store.RenameOrganizationAsync(OrganizationId.NewVersion7(), admin, "x", s_now).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Logo_SetReplaceRemove_QueuesEveryReplacedObjectForDeletion()
    {
        (OrganizationId organization, MemberId admin) = await this.SeedOrganizationAsync("logo").ConfigureAwait(true);
        StorageObjectId first = await this.InsertObjectAsync(organization, admin, purpose: 7, status: 2).ConfigureAwait(true);
        StorageObjectId second = await this.InsertObjectAsync(organization, admin, purpose: 7, status: 2).ConfigureAwait(true);

        (OpStatus set, OrganizationProfile? withFirst) = await _store!.SetOrganizationLogoAsync(organization, admin, first, s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, set);
        Assert.Equal(first, withFirst?.LogoObjectId);
        Assert.Equal(first, (await _store.GetOrganizationAsync(organization).ConfigureAwait(true))!.LogoObjectId);

        Assert.Equal(OpStatus.Ok, (await _store.SetOrganizationLogoAsync(organization, admin, second, s_now).ConfigureAwait(true)).Status);
        Assert.Equal((short)3, await this.StatusOfAsync(first).ConfigureAwait(true));
        Assert.Equal((short)2, await this.StatusOfAsync(second).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, (await _store.SetOrganizationLogoAsync(organization, admin, null, s_now).ConfigureAwait(true)).Status);
        Assert.Equal((short)3, await this.StatusOfAsync(second).ConfigureAwait(true));
        Assert.Null((await _store.GetOrganizationAsync(organization).ConfigureAwait(true))!.LogoObjectId);
        Assert.Equal(3L, await _postgres.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_log WHERE organization_id = '{organization.Value}' AND action = {(short)AuditAction.OrganizationLogoChanged}").ConfigureAwait(true));
    }

    [Theory]
    [InlineData((short)1, (short)2, false)]
    [InlineData((short)7, (short)1, false)]
    [InlineData((short)7, (short)2, true)]
    public async Task Logo_OnlyACommittedLogoObjectOfThisOrganizationIsAccepted(short purpose, short status, bool ofAnotherOrganization)
    {
        (OrganizationId organization, MemberId admin) = await this.SeedOrganizationAsync("refused").ConfigureAwait(true);
        (OrganizationId other, MemberId otherAdmin) = await this.SeedOrganizationAsync("refused-other").ConfigureAwait(true);
        StorageObjectId candidate = ofAnotherOrganization
            ? await this.InsertObjectAsync(other, otherAdmin, purpose, status).ConfigureAwait(true)
            : await this.InsertObjectAsync(organization, admin, purpose, status).ConfigureAwait(true);

        (OpStatus result, _) = await _store!.SetOrganizationLogoAsync(organization, admin, candidate, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result);
        Assert.Null((await _store.GetOrganizationAsync(organization).ConfigureAwait(true))!.LogoObjectId);
    }

    [Fact]
    public async Task ErasingTheUploader_LeavesThePresentLogo()
    {
        (OrganizationId organization, MemberId admin) = await this.SeedOrganizationAsync("erase").ConfigureAwait(true);
        StorageObjectId logo = await this.InsertObjectAsync(organization, admin, purpose: 7, status: 2).ConfigureAwait(true);
        StorageObjectId avatar = await this.InsertObjectAsync(organization, admin, purpose: 1, status: 2).ConfigureAwait(true);
        _ = await _store!.SetOrganizationLogoAsync(organization, admin, logo, s_now).ConfigureAwait(true);

        _ = await new PostgresIdentityStores(_postgres.Runtime).DataSubjects.Erasure.QueueMemberProfileObjectsAsync(organization, admin, s_now).ConfigureAwait(true);

        Assert.Equal((short)3, await this.StatusOfAsync(avatar).ConfigureAwait(true));
        Assert.Equal((short)2, await this.StatusOfAsync(logo).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, MemberId Member)> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        await PostgresSeed.OrganizationAsync(_postgres.Admin, organization.Value, $"{slug}-{organization.Value:N}", $"Organization {slug}").ConfigureAwait(false);
        await PostgresSeed.MemberAsync(_postgres.Admin, organization.Value, member.Value, "Member", OrganizationRole.Guest, MemberStatus.Invited).ConfigureAwait(false);
        return (organization, member);
    }

    private async Task<StorageObjectId> InsertObjectAsync(OrganizationId organization, MemberId member, short purpose, short status)
    {
        Guid id = Guid.CreateVersion7();
        await _postgres.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at)
            VALUES ('{organization.Value}', '{id}', '{member.Value}', {purpose}, '{organization.Value:N}/x/{id:N}', 'f.png', 'image/png', 5, {status}, now());
            """).ConfigureAwait(false);
        return new StorageObjectId(id);
    }

    private Task<short> StatusOfAsync(StorageObjectId id)
        => _postgres.ScalarAsync<short>($"SELECT status FROM storage_object WHERE id = '{id.Value}'");
}
