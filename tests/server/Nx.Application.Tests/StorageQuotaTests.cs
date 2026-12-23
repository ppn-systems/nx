// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The storage limit: admission of uploads, and reading and setting it.</summary>
public sealed class StorageQuotaTests
{
    private readonly InMemoryStorageUsageStore _store = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();

    [Theory]
    [InlineData(99, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public async Task Admit_BelowAtAndAboveTheLimit(long size, bool admitted)
    {
        _store.Used[_organization] = 900;
        _store.Limits[_organization] = 1000;

        Assert.Equal(admitted, await this.Quota().TryAdmitAsync(_organization, size).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_WithoutALimit_AdmitsAndNeverSums()
    {
        _store.Used[_organization] = long.MaxValue / 2;

        Assert.True(await this.Quota().TryAdmitAsync(_organization, 1L << 40).ConfigureAwait(true));
        Assert.Equal(0, _store.SumReads);
    }

    [Fact]
    public async Task Admit_WhenTheLimitIsBelowTheUse_Refuses()
    {
        _store.Used[_organization] = 500;
        _store.Limits[_organization] = 100;

        Assert.False(await this.Quota().TryAdmitAsync(_organization, 1).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5000L)]
    public async Task Admit_AppliesTheCeilingOverNoLimitAndOverAHigherOne(long? own)
    {
        _store.Used[_organization] = 900;
        if (own is { } limit)
        {
            _store.Limits[_organization] = limit;
        }

        StorageQuota quota = new(_store, _time, ceilingBytes: 1000);

        Assert.False(await quota.TryAdmitAsync(_organization, 101).ConfigureAwait(true));
        Assert.True(await quota.TryAdmitAsync(_organization, 100).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_CountsEarlierUploadsWithoutSummingAgain()
    {
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();

        Assert.True(await quota.TryAdmitAsync(_organization, 60).ConfigureAwait(true));
        Assert.False(await quota.TryAdmitAsync(_organization, 60).ConfigureAwait(true));
        Assert.True(await quota.TryAdmitAsync(_organization, 40).ConfigureAwait(true));
        Assert.Equal(1, _store.SumReads);
    }

    [Fact]
    public async Task Admit_SeesAPurgeAfterTheLifetime()
    {
        _store.Used[_organization] = 100;
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();
        Assert.False(await quota.TryAdmitAsync(_organization, 10).ConfigureAwait(true));
        _store.Used[_organization] = 50;

        _time.Advance(StorageQuota.Lifetime - TimeSpan.FromSeconds(1));
        Assert.False(await quota.TryAdmitAsync(_organization, 10).ConfigureAwait(true));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await quota.TryAdmitAsync(_organization, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetLimit_AppliesAtOnce_AndIsAuditedWithOldAndNewNumber()
    {
        _store.Used[_organization] = 100;
        StorageQuota quota = this.Quota();
        StorageUsageService service = new(_store, quota, _time);
        Assert.True(await quota.TryAdmitAsync(_organization, 10).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.SetLimitAsync(this.Context("organization.settings.manage"), 100).ConfigureAwait(true));
        Assert.False(await quota.TryAdmitAsync(_organization, 10).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetLimitAsync(this.Context("organization.settings.manage"), 0).ConfigureAwait(true));
        Assert.True(await quota.TryAdmitAsync(_organization, 10).ConfigureAwait(true));

        Assert.Equal(
            [
                """{"before":{"storageLimitBytes":0},"after":{"storageLimitBytes":100}}""",
                """{"before":{"storageLimitBytes":100},"after":{"storageLimitBytes":0}}""",
            ],
            _store.Audits);
    }

    [Theory]
    [InlineData(-1, OpStatus.Invalid)]
    [InlineData(1000, OpStatus.Ok)]
    [InlineData(1001, OpStatus.Invalid)]
    public async Task SetLimit_NeverAboveTheCeiling(long limit, OpStatus expected)
    {
        StorageUsageService service = new(_store, new StorageQuota(_store, _time, 1000), _time);

        Assert.Equal(expected, await service.SetLimitAsync(this.Context("organization.settings.manage"), limit).ConfigureAwait(true));
        Assert.Equal(1000, (await service.GetUsageAsync(this.Context("organization.settings.manage")).ConfigureAwait(true)).CeilingBytes);
    }

    [Fact]
    public async Task ReadAndSet_WithoutThePermission_AreForbidden()
    {
        _store.Used[_organization] = 7;
        StorageUsageService service = new(_store, this.Quota(), _time);
        RequestContext member = this.Context("session.manage.own");

        StorageUsageOutcome read = await service.GetUsageAsync(member).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, read.Status);
        Assert.Null(read.Figures);
        Assert.Equal(OpStatus.Forbidden, await service.SetLimitAsync(member, 10).ConfigureAwait(true));
        Assert.Empty(_store.Limits);
    }

    private StorageQuota Quota() => new(_store, _time, ceilingBytes: null);

    private RequestContext Context(string node)
        => new(
            _organization,
            MemberId.NewVersion7(),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = _organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "custom",
                    DisplayName = "custom",
                    Priority = 1,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [node],
                    CreatedAt = _time.GetUtcNow(),
                },
            ]),
            1,
            101,
            default);
}
