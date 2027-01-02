// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>The storage limit: admission of uploads, and reading and setting it.</summary>
public sealed class StorageQuotaTests
{
    private readonly InMemoryStorageUsageStore _store = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _uploader = MemberId.NewVersion7();

    [Theory]
    [InlineData(99, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public async Task Admit_BelowAtAndAboveTheLimit(long size, bool admitted)
    {
        _store.Used[_organization] = 900;
        _store.Limits[_organization] = 1000;

        Assert.Equal(admitted, await this.AdmitsAsync(this.Quota(), size).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_WithoutALimit_AdmitsAndNeverSums()
    {
        _store.Used[_organization] = long.MaxValue / 2;

        Assert.True(await this.AdmitsAsync(this.Quota(), 1L << 40).ConfigureAwait(true));
        Assert.Equal(0, _store.SumReads);
    }

    [Fact]
    public async Task Admit_WhenTheLimitIsBelowTheUse_Refuses()
    {
        _store.Used[_organization] = 500;
        _store.Limits[_organization] = 100;

        Assert.False(await this.AdmitsAsync(this.Quota(), 1).ConfigureAwait(true));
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

        Assert.False(await this.AdmitsAsync(quota, 101).ConfigureAwait(true));
        Assert.True(await this.AdmitsAsync(quota, 100).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_CountsEarlierUploadsWithoutSummingAgain()
    {
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();

        Assert.True(await this.AdmitsAsync(quota, 60).ConfigureAwait(true));
        Assert.False(await this.AdmitsAsync(quota, 60).ConfigureAwait(true));
        Assert.True(await this.AdmitsAsync(quota, 40).ConfigureAwait(true));
        Assert.Equal(1, _store.SumReads);
    }

    [Fact]
    public async Task Admit_SeesAPurgeAfterTheLifetime()
    {
        _store.Used[_organization] = 100;
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();
        Assert.False(await this.AdmitsAsync(quota, 10).ConfigureAwait(true));
        _store.Used[_organization] = 50;

        _time.Advance(StorageQuota.Lifetime - TimeSpan.FromSeconds(1));
        Assert.False(await this.AdmitsAsync(quota, 10).ConfigureAwait(true));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await this.AdmitsAsync(quota, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetLimit_AppliesAtOnce_AndIsAuditedWithOldAndNewNumber()
    {
        _store.Used[_organization] = 100;
        StorageQuota quota = this.Quota();
        StorageUsageService service = new(_store, quota, _time);
        Assert.True(await this.AdmitsAsync(quota, 10).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.SetLimitAsync(this.Context("organization.settings.manage"), 100).ConfigureAwait(true));
        Assert.False(await this.AdmitsAsync(quota, 10).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetLimitAsync(this.Context("organization.settings.manage"), 0).ConfigureAwait(true));
        Assert.True(await this.AdmitsAsync(quota, 10).ConfigureAwait(true));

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

    [Fact]
    public async Task Admit_OneMembersUnfinishedTickets_DoNotStopAnother()
    {
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();
        MemberId hoarder = MemberId.NewVersion7();

        Assert.True(await this.AdmitsAsync(quota, 100, hoarder).ConfigureAwait(true));
        Assert.False(await this.AdmitsAsync(quota, 1, hoarder).ConfigureAwait(true));
        Assert.True(await this.AdmitsAsync(quota, 100, MemberId.NewVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_AStoredRowOfAnUnfinishedUpload_CountsForItsMemberOnly_UntilTheTicketExpires()
    {
        _store.Limits[_organization] = 100;
        MemberId uploader = MemberId.NewVersion7();
        _store.Pending[_organization] = [new StoragePendingUpload(uploader, 80, _time.GetUtcNow())];
        StorageQuota quota = this.Quota();

        Assert.False(await this.AdmitsAsync(quota, 30, uploader).ConfigureAwait(true));
        Assert.True(await this.AdmitsAsync(quota, 100, MemberId.NewVersion7()).ConfigureAwait(true));

        _time.Advance(StorageDomainPolicy.TicketLifetime);

        Assert.True(await this.AdmitsAsync(quota, 100, uploader).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_AFinishedUpload_CountsForEverybodyAfterTheLifetime()
    {
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();
        StorageAdmission? admission = await quota.TryAdmitAsync(_organization, MemberId.NewVersion7(), 80).ConfigureAwait(true);
        admission!.Record();
        _store.Used[_organization] = 80;

        _time.Advance(StorageQuota.Lifetime);

        Assert.False(await this.AdmitsAsync(quota, 30).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Admit_AnUploadWhoseRowIsNotStoredYet_StaysCountedAcrossARead(bool released, bool admitted)
    {
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();
        MemberId uploader = MemberId.NewVersion7();
        StorageAdmission? admission = await quota.TryAdmitAsync(_organization, uploader, 80).ConfigureAwait(true);
        if (released)
        {
            admission!.Release();
        }

        quota.Forget(_organization);

        Assert.Equal(admitted, await this.AdmitsAsync(quota, 30, uploader).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_AfterAReadThatFailed_ReadsAgain_AndNeverMixesOldAndNew()
    {
        StorageQuota quota = this.Quota();
        Assert.True(await this.AdmitsAsync(quota, 1).ConfigureAwait(true));
        _store.Used[_organization] = 900;
        _store.Limits[_organization] = 1000;
        quota.Forget(_organization);
        _store.OnSumRead = static () => throw new TimeoutException();

        _ = await Assert.ThrowsAsync<TimeoutException>(() => this.AdmitsAsync(quota, 500)).ConfigureAwait(true);
        _store.OnSumRead = null;

        Assert.False(await this.AdmitsAsync(quota, 500).ConfigureAwait(true));
    }

    [Fact]
    public async Task Admit_AForgetDuringARead_IsKept()
    {
        _store.Limits[_organization] = 100;
        StorageQuota quota = this.Quota();
        _store.OnSumRead = () =>
        {
            quota.Forget(_organization);
            return Task.CompletedTask;
        };
        Assert.True(await this.AdmitsAsync(quota, 1).ConfigureAwait(true));
        _store.OnSumRead = null;

        _ = await this.AdmitsAsync(quota, 1).ConfigureAwait(true);

        Assert.Equal(2, _store.SumReads);
    }

    [Fact]
    public async Task Level_WithoutALimit_IsZeroAndSumsNothing()
    {
        _store.Used[_organization] = 900;
        StorageUsageService service = new(_store, this.Quota(), _time);

        StorageLevelOutcome level = await service.GetLevelAsync(this.Context("organization.settings.manage")).ConfigureAwait(true);

        Assert.Equal(new StorageLevelOutcome(OpStatus.Ok, 0, 0), level);
        Assert.Equal((0, 0), (_store.SumReads, _store.FigureReads));
    }

    [Fact]
    public async Task Level_UsesTheSumHeldForAdmission_AndNeedsThePermission()
    {
        _store.Used[_organization] = 900;
        _store.Limits[_organization] = 1000;
        StorageUsageService service = new(_store, this.Quota(), _time);
        RequestContext admin = this.Context("organization.settings.manage");

        Assert.Equal(new StorageLevelOutcome(OpStatus.Ok, 1000, 900), await service.GetLevelAsync(admin).ConfigureAwait(true));
        _ = await service.GetLevelAsync(admin).ConfigureAwait(true);
        Assert.Equal((1, 0), (_store.SumReads, _store.FigureReads));
        Assert.Equal(
            new StorageLevelOutcome(OpStatus.Forbidden, 0, 0),
            await service.GetLevelAsync(this.Context("session.manage.own")).ConfigureAwait(true));
    }

    [Fact]
    public async Task Figures_AreQueriedOncePerOrganizationAtATime_AndHeld()
    {
        TaskCompletionSource<StorageUsageSums> query = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.OnFiguresRead = (_, _) => query.Task;
        StorageUsageService service = new(_store, this.Quota(), _time);
        RequestContext admin = this.Context("organization.settings.manage");
        using CancellationTokenSource leaving = new();

        Task<StorageUsageOutcome> first = service.GetUsageAsync(admin, leaving.Token);
        Task<StorageUsageOutcome> second = service.GetUsageAsync(admin);
        await leaving.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first).ConfigureAwait(true);
        query.SetResult(Sums(total: 5));

        Assert.Equal(5, (await second.ConfigureAwait(true)).Figures!.TotalBytes);
        _time.Advance(StorageQuota.Lifetime - TimeSpan.FromSeconds(1));
        StorageUsageOutcome held = await service.GetUsageAsync(admin).ConfigureAwait(true);
        Assert.Equal(1, _store.FigureReads);
        Assert.Equal(_time.GetUtcNow() - StorageQuota.Lifetime + TimeSpan.FromSeconds(1), held.AsOf);
        _time.Advance(TimeSpan.FromSeconds(1));
        _ = await service.GetUsageAsync(admin).ConfigureAwait(true);
        Assert.Equal(2, _store.FigureReads);
    }

    [Fact]
    public async Task Figures_AFailedQueryIsNotHeld_AndALimitChangeDropsThem()
    {
        _store.OnFiguresRead = static (_, _) => Task.FromException<StorageUsageSums>(new TimeoutException());
        StorageUsageService service = new(_store, this.Quota(), _time);
        RequestContext admin = this.Context("organization.settings.manage");
        _ = await Assert.ThrowsAsync<TimeoutException>(() => service.GetUsageAsync(admin)).ConfigureAwait(true);
        _store.OnFiguresRead = null;

        _ = await service.GetUsageAsync(admin).ConfigureAwait(true);
        _ = await service.GetUsageAsync(admin).ConfigureAwait(true);
        Assert.Equal(2, _store.FigureReads);
        Assert.Equal(OpStatus.Ok, await service.SetLimitAsync(admin, 100).ConfigureAwait(true));
        _ = await service.GetUsageAsync(admin).ConfigureAwait(true);
        Assert.Equal(3, _store.FigureReads);
    }

    [Fact]
    public async Task Figures_HeldOnce_NameRoomsForEachCaller()
    {
        Guid room = Guid.CreateVersion7();
        _store.OnFiguresRead = (_, _) => Task.FromResult(Sums(total: 9, rooms: [new StorageHolderSum(room, 9)]));
        StorageUsageService service = new(_store, this.Quota(), _time);
        RequestContext inside = this.Context("organization.settings.manage");
        _store.RoomNames[(inside.MemberId, room)] = "Secret";

        StorageUsageFigures named = (await service.GetUsageAsync(inside).ConfigureAwait(true)).Figures!;
        StorageUsageFigures unnamed = (await service.GetUsageAsync(this.Context("organization.settings.manage")).ConfigureAwait(true)).Figures!;

        Assert.Equal([new StorageHolderUsage("Secret", 9)], named.Rooms);
        Assert.Empty(unnamed.Rooms);
        Assert.Equal((0L, 9L), (named.OtherRoomBytes, unnamed.OtherRoomBytes));
        Assert.Equal(1, _store.FigureReads);
    }

    private static StorageUsageSums Sums(long total, params StorageHolderSum[] rooms)
        => new(total, 0, 0, 0, [], [], [], rooms);

    private async Task<bool> AdmitsAsync(StorageQuota quota, long size, MemberId? member = null)
        => await quota.TryAdmitAsync(_organization, member ?? _uploader, size).ConfigureAwait(false) is not null;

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
