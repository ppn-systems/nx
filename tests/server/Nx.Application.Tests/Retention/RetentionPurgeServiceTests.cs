// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Retention;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Retention;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>Orchestration of <see cref="RetentionPurgeService"/> over fake stores (no database).</summary>
public sealed class RetentionPurgeServiceTests
{
    private const string Body = "secret-body-text";
    private const string FileName = "secret-file-name.pdf";
    private const string ObjectKey = "organization/attachments/secret-object-key";

    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly IRetentionStore _retention = Substitute.For<IRetentionStore>();
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly FakeStoredObjectClient _inspector = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();

    [Fact]
    public async Task Pass_SkipsOrganizationOnLegalHold_AndCallsNoStoreMethod()
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, true)]);

        await this.Service().PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.Received(1).ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = Assert.Single(_retention.ReceivedCalls());
    }

    [Fact]
    public async Task Pass_UsesGraceCutoffFromTimeProvider()
    {
        _ = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        DateTimeOffset now = _time.GetUtcNow();
        _ = await _retention.Received(1).TombstoneExpiredMessagesAsync(
            _organizationA,
            now - TimeSpan.FromHours(1),
            now,
            RetentionPurgeService.DefaultBatchSize,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _retention.Received(1).PurgeAuditLogAsync(
            _organizationA,
            now - TimeSpan.FromDays(365),
            now - TimeSpan.FromDays(730),
            RetentionPurgeService.RecordBatchSize,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _retention.Received(1).PurgeDeviceSessionsAsync(
            _organizationA, now - TimeSpan.FromDays(365), RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PurgeOrganization_DeletesCareFiguresOlderThan400Days()
    {
        DateTimeOffset cutoff = _time.GetUtcNow() - TimeSpan.FromDays(400);
        _ = _retention.PurgeCareFiguresAsync(_organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>())
            .Returns(RetentionPurgeService.RecordBatchSize, 3);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(RetentionPurgeService.RecordBatchSize + 3, result.CareFiguresDeleted);
    }

    [Fact]
    public async Task PurgeOrganization_DeletesAnnouncementsOverForLongerThanTheAuditLog()
    {
        DateTimeOffset cutoff = _time.GetUtcNow() - RetentionPolicy.Defaults.AuditRetention;
        _ = _retention.PurgeAnnouncementsAsync(_organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>()).Returns(3);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(3, result.AnnouncementsDeleted);
    }

    // A different count for every kind, so that a field that is missing or filled from another one shows.
    [Fact]
    public async Task PurgeOrganization_LogsEveryCounterThatMakesThePassWorthALine()
    {
        _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(2, 3));
        _ = this.QueueObject(_organizationA);
        _ = _retention.PurgeAuditLogAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(4);
        _ = _retention.PurgeDeviceSessionsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(5);
        _ = _retention.PurgeNotificationOutboxAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(6);
        _ = _retention.PurgeCareFiguresAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(7);
        _ = _retention.PurgeAnnouncementsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(8);
        _ = _retention.PurgeConnectorCommandsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(9);
        _ = _retention.PurgePollActionsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(10);
        _ = _retention.PurgeInvalidatedPushDevicesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(11);

        _ = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        string completed = Assert.Single(_logger.Messages);
        Assert.Contains(
            "Tombstoned=2, ObjectsQueued=3, ObjectsDeleted=1, AuditDeleted=4, SessionsDeleted=5, NotificationsDeleted=6, "
            + "CareFiguresDeleted=7, AnnouncementsDeleted=8, ConnectorCommandsDeleted=19, PushDevicesDeleted=11.",
            completed,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PurgeOrganization_DeletesOutboxRowsOlderThanSevenDays()
    {
        DateTimeOffset cutoff = _time.GetUtcNow() - TimeSpan.FromDays(7);
        _ = _retention.PurgeNotificationOutboxAsync(_organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>())
            .Returns(RetentionPurgeService.RecordBatchSize, 3);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(RetentionPurgeService.RecordBatchSize + 3, result.NotificationsDeleted);
        _ = await _retention.Received(2).PurgeNotificationOutboxAsync(
            _organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PurgeOrganization_DeletesConnectorCommandsADayAfterTheyExpired_AndLogsAPassThatDidOnlyThat()
    {
        DateTimeOffset cutoff = _time.GetUtcNow() - TimeSpan.FromHours(24);
        _ = _retention.PurgeConnectorCommandsAsync(_organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>())
            .Returns(RetentionPurgeService.RecordBatchSize, 3);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(RetentionPurgeService.RecordBatchSize + 3, result.ConnectorCommandsDeleted);
        _ = await _retention.Received(2).PurgeConnectorCommandsAsync(
            _organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string completed = Assert.Single(_logger.Messages);
        Assert.Contains("ConnectorCommandsDeleted=1003,", completed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PurgeOrganization_DeletesPushRegistrationsSevenDaysAfterTheyEnded_AndLogsAPassThatDidOnlyThat()
    {
        DateTimeOffset cutoff = _time.GetUtcNow() - TimeSpan.FromDays(7);
        _ = _retention.PurgeInvalidatedPushDevicesAsync(_organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>())
            .Returns(RetentionPurgeService.RecordBatchSize, 3);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(RetentionPurgeService.RecordBatchSize + 3, result.PushDevicesDeleted);
        _ = await _retention.Received(2).PurgeInvalidatedPushDevicesAsync(
            _organizationA, cutoff, RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string completed = Assert.Single(_logger.Messages);
        Assert.Contains("PushDevicesDeleted=1003.", completed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pass_StopsBatchingWhenBatchIsShort()
    {
        _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(50, 0), new TombstoneBatchResult(7, 0));

        RetentionPassResult result = await this.Service(batchSize: 50).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(57, result.MessagesTombstoned);
        _ = await _retention.Received(2).TombstoneExpiredMessagesAsync(
            _organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Pass_CapsBatchesPerCall()
    {
        _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(50, 0));

        RetentionPassResult result = await this.Service(batchSize: 50, maxBatches: 3).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(150, result.MessagesTombstoned);
        _ = await _retention.Received(3).TombstoneExpiredMessagesAsync(
            _organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ClearedHistory_Disabled_NeverListsRooms_AndEnabled_AdvancesWatermarkWhenBatchIsShort()
    {
        _ = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);
        _ = await _retention.DidNotReceive().ListClearedHistoryRoomsAsync(Arg.Any<OrganizationId>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        RoomId room = new(Guid.CreateVersion7());
        _ = _retention.ListClearedHistoryRoomsAsync(_organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([new ClearedHistoryRoom(room, 5, 0)]);
        _ = _retention.TombstoneClearedMessagesAsync(_organizationA, room, 0, 5, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(3, 0));
        RetentionPolicy policy = RetentionPolicy.Defaults with { PurgeClearedHistory = true };

        RetentionPassResult result = await this.Service(policy: policy).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(3, result.MessagesTombstoned);
        await _retention.Received(1).AdvanceRoomPurgeWatermarkAsync(_organizationA, room, 5, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ObjectDeletion_InspectorReturnsFalse_RecordsFailureWithBackoff_AndDoesNotCompleteRow()
    {
        StorageObjectId id = this.QueueObject(_organizationA);
        _inspector.DeleteResult = false;
        RetentionPurgeService service = this.Service();

        RetentionPassResult first = await service.PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, first.ObjectsDeferred);
        Assert.NotNull(await _objects.GetObjectAsync(_organizationA, id).ConfigureAwait(true));
        (int attempts, DateTimeOffset next) = _objects.GetDeletionState(_organizationA, id)!.Value;
        Assert.Equal(1, attempts);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromMinutes(2), next);

        _time.Advance(TimeSpan.FromMinutes(2));
        _ = await service.PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);
        (attempts, next) = _objects.GetDeletionState(_organizationA, id)!.Value;
        Assert.Equal(2, attempts);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromMinutes(4), next);
    }

    [Fact]
    public async Task ObjectDeletion_NotYetDue_IsNotRetried()
    {
        StorageObjectId id = this.QueueObject(_organizationA, due: _time.GetUtcNow() + TimeSpan.FromMinutes(5));

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, result.ObjectsDeferred + result.ObjectsDeleted);
        Assert.Empty(_inspector.DeletedKeys);
        Assert.NotNull(await _objects.GetObjectAsync(_organizationA, id).ConfigureAwait(true));
    }

    [Fact]
    public async Task ObjectDeletion_InspectorThrows_ContinuesWithNextObject()
    {
        StorageObjectId failing = this.QueueObject(_organizationA, key: "key-fails");
        StorageObjectId ok = this.QueueObject(_organizationA, key: "key-ok");
        FailingInspector inspector = new("key-fails");

        RetentionPassResult result = await this.Service(inspector: inspector).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Equal(1, result.ObjectsDeferred);
        Assert.NotNull(await _objects.GetObjectAsync(_organizationA, failing).ConfigureAwait(true));
        Assert.Null(await _objects.GetObjectAsync(_organizationA, ok).ConfigureAwait(true));
        Assert.Equal(1, _objects.GetDeletionState(_organizationA, failing)!.Value.Attempts);
    }

    [Fact]
    public async Task ObjectDeletion_Success_CompletesRow()
    {
        StorageObjectId id = this.QueueObject(_organizationA);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Null(await _objects.GetObjectAsync(_organizationA, id).ConfigureAwait(true));
        _ = Assert.Single(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task ObjectDeletion_NoInspector_KeepsRowQueued_AndReportsDeferred()
    {
        StorageObjectId id = this.QueueObject(_organizationA);

        RetentionPassResult result = await this.Service(noInspector: true).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeferred);
        Assert.Equal(StorageObjectStatus.PendingDelete, (await _objects.GetObjectAsync(_organizationA, id).ConfigureAwait(true))!.Status);
        Assert.Equal(0, _objects.GetDeletionState(_organizationA, id)!.Value.Attempts);
        Assert.Contains(_logger.Messages, m => m.Contains("deferred", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OneOrganizationFailing_DoesNotStopTheOthers()
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, false), new OrganizationRetentionState(_organizationB, false)]);
        _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Body));

        await this.Service().PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.Received(1).PurgeAuditLogAsync(
            _organizationB, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string failure = Assert.Single(_logger.Messages, m => m.Contains("step failed", StringComparison.Ordinal));
        Assert.Contains("Step=ExpiredMessages,", failure, StringComparison.Ordinal);
        Assert.Contains(_organizationA.Value.ToString(), failure, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), failure, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrganizationWhosePolicyCannotBeRead_DoesNotStopTheOthers()
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, false), new OrganizationRetentionState(_organizationB, false)]);
        RetentionPurgeService service = new(_retention, _objects, _inspector, new FailingPolicies(_organizationA), _time, _logger);

        await service.PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.DidNotReceive().PurgeAuditLogAsync(
            _organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _retention.Received(1).PurgeAuditLogAsync(
            _organizationB, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string failure = Assert.Single(_logger.Messages);
        Assert.Contains(_organizationA.Value.ToString(), failure, StringComparison.Ordinal);
        Assert.Contains(nameof(TimeoutException), failure, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearedHistory_FullBatches_ShareTheBatchLimitAcrossRooms_AndMoveNoWatermark()
    {
        RoomId first = new(Guid.CreateVersion7());
        RoomId second = new(Guid.CreateVersion7());
        _ = _retention.ListClearedHistoryRoomsAsync(_organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([new ClearedHistoryRoom(first, 500, 0), new ClearedHistoryRoom(second, 500, 0)]);
        _ = _retention.TombstoneClearedMessagesAsync(_organizationA, Arg.Any<RoomId>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(50, 0));

        RetentionPassResult result = await this.Service(batchSize: 50, maxBatches: 2, policy: RetentionPolicy.Defaults with { PurgeClearedHistory = true })
            .PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(100, result.MessagesTombstoned);
        Assert.Equal(
            [first, first],
            _retention.ReceivedCalls()
                .Where(c => c.GetMethodInfo().Name == nameof(IRetentionStore.TombstoneClearedMessagesAsync))
                .Select(c => (RoomId)c.GetArguments()[1]!));
        Assert.DoesNotContain(nameof(IRetentionStore.AdvanceRoomPurgeWatermarkAsync), this.StoreCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetentionFailureLogger_FailsATestWhoseStepFailed(bool everyOrganization)
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, false)]);
        this.FailStep("AuditLog", new TimeoutException());
        RetentionPurgeService service = new(
            _retention, _objects, _inspector, new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults), _time, RetentionFailureLogger.Instance);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => everyOrganization
            ? service.PurgeAllAsync(CancellationToken.None)
            : service.PurgeOrganizationAsync(_organizationA, CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Logs_ContainNoBodyFileNameOrKey()
    {
        StorageObjectId id = this.QueueObject(_organizationA, key: ObjectKey, fileName: FileName);
        _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(4, 1));
        _inspector.DeleteResult = false;

        _ = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        string all = string.Join('\n', _logger.Messages);
        Assert.Contains(_organizationA.Value.ToString(), all, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, all, StringComparison.Ordinal);
        Assert.DoesNotContain(FileName, all, StringComparison.Ordinal);
        Assert.DoesNotContain(ObjectKey, all, StringComparison.Ordinal);
        Assert.DoesNotContain(id.Value.ToString(), all, StringComparison.Ordinal);
    }

    [Fact]
    public void Policy_Defaults_AreTheCoordinatorValues_AndClearedHistoryIsOff()
    {
        RetentionPolicy d = RetentionPolicy.Defaults;
        Assert.Equal(TimeSpan.FromHours(1), d.ExpiredMessageGrace);
        Assert.Equal(TimeSpan.FromDays(365), d.SignInRecordRetention);
        Assert.Equal(TimeSpan.FromDays(730), d.AuditRetention);
        Assert.False(d.PurgeClearedHistory);
        d.Validate();
    }

    [Theory]
    [InlineData(89)]
    [InlineData(3651)]
    public void Policy_Validate_RejectsOutOfRangeAuditDays(int days)
        => _ = Assert.Throws<ArgumentOutOfRangeException>(() => (RetentionPolicy.Defaults with { AuditRetention = TimeSpan.FromDays(days) }).Validate());

    [Fact]
    public async Task PendingDeleteObject_DownloadRequest_ReturnsNotFound()
    {
        MemberId member = MemberId.NewVersion7();
        InMemoryIdentityStore identity = new();
        DateTimeOffset now = _time.GetUtcNow();
        await identity.UpsertOrganizationAsync(new OrganizationRecord { Id = _organizationA, Slug = "organization-a", Name = "Organization", Status = OrganizationStatus.Active, CreatedAt = now }).ConfigureAwait(true);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organizationA, now);
        await identity.EnsureSystemRolesSeededAsync(_organizationA, roles).ConfigureAwait(true);
        await identity.CreateProvisionedMemberAsync(
            _organizationA,
            new MemberRecord { OrganizationId = _organizationA, Id = member, DisplayName = "A", EmailNormalized = "a@example.com", Role = OrganizationRole.Owner, Status = MemberStatus.Active, PasswordHash = "h", CreatedAt = now },
            [new MemberRoleAssignment(roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal)).Id, null)],
            new AuditLogEntry { OrganizationId = _organizationA, Id = Guid.CreateVersion7(), ActorMemberId = member, TargetMemberId = member, Action = AuditAction.MemberProvisioned, CreatedAt = now }).ConfigureAwait(true);
        StorageObjectId id = this.QueueObject(_organizationA);
        InMemoryChatStore chatStore = new(_time, identity);
        StorageService storage = new(_objects, chatStore, chatStore, identity, new HmacKeccakStorageTicketSigner("unit-test-storage-secret-key-2026"), _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext context = new(
            _organizationA,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([.. roles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal))]),
            1,
            1,
            CancellationToken.None);

        RequestObjectDownloadTicketOutcome outcome = await storage.RequestDownloadAsync(context, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, outcome.Status);
    }

    public static TheoryData<string> Steps =>
    [
        "ExpiredMessages",
        "ClearedHistory",
        "DeviceSessions",
        "AuditLog",
        "Announcements",
        "NotificationOutbox",
        "ConnectorCommands",
        "PollActions",
        "MarkerPushes",
        "FriendRequestPeople",
        "PushDevices",
        "CareFigures",
        "RecalledAttachments",
        "UnusedProfilePictures",
        "UnsentChatFiles",
        "UnheldCustomerMedia",
    ];

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task OneStepFailing_RunsEveryOtherStep_DeletesQueuedObjects_AndNamesTheStep(string failing)
    {
        StorageObjectId id = this.QueueObject(_organizationA, key: ObjectKey, fileName: FileName);
        this.GiveOneClearedRoom();
        this.FailStep(failing, new TimeoutException(Body));

        RetentionPassResult result = await this.Service(policy: RetentionPolicy.Defaults with { PurgeClearedHistory = true })
            .PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(s_allStoreCalls, this.StoreCallsBeforeWatermark());
        Assert.Equal(1, result.StepsFailed);
        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Null(await _objects.GetObjectAsync(_organizationA, id).ConfigureAwait(true));
        string failure = Assert.Single(_logger.Messages, m => m.Contains("step failed", StringComparison.Ordinal));
        Assert.Contains("Step=" + failing + ",", failure, StringComparison.Ordinal);
        Assert.Contains(_organizationA.Value.ToString(), failure, StringComparison.Ordinal);
        Assert.Contains(nameof(TimeoutException), failure, StringComparison.Ordinal);
        _ = Assert.Single(_logger.Messages, m => m.Contains("incomplete", StringComparison.Ordinal) && m.Contains("StepsFailed=1", StringComparison.Ordinal));
        Assert.All(_logger.Messages, m =>
        {
            Assert.DoesNotContain(Body, m, StringComparison.Ordinal);
            Assert.DoesNotContain(ObjectKey, m, StringComparison.Ordinal);
            Assert.DoesNotContain(FileName, m, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task QueuedObjectStepFailing_RunsEveryOtherStep_AndNamesTheStep()
    {
        IStorageObjectDeletionQueue objects = Substitute.For<IStorageObjectDeletionQueue>();
        _ = objects.ListObjectsPendingDeletionAsync(Arg.Any<OrganizationId>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException(Body));
        this.GiveOneClearedRoom();
        RetentionPurgeService service = new(
            _retention, objects, _inspector, new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults with { PurgeClearedHistory = true }), _time, _logger);

        RetentionPassResult result = await service.PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(s_allStoreCalls, this.StoreCallsBeforeWatermark());
        Assert.Equal(1, result.StepsFailed);
        string failure = Assert.Single(_logger.Messages, m => m.Contains("step failed", StringComparison.Ordinal));
        Assert.Contains("Step=QueuedObjects,", failure, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StepFailingAfterABatch_KeepsTheCountOfTheCommittedBatches()
    {
        _ = _retention.PurgeCareFiguresAsync(_organizationA, Arg.Any<DateTimeOffset>(), RetentionPurgeService.RecordBatchSize, Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(RetentionPurgeService.RecordBatchSize),
                _ => Task.FromException<int>(new TimeoutException()));

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(RetentionPurgeService.RecordBatchSize, result.CareFiguresDeleted);
        Assert.Equal(1, result.StepsFailed);
    }

    [Fact]
    public async Task CancellationInsideAStep_EndsThePass_AndIsNotLoggedAsAFailure()
    {
        using CancellationTokenSource cts = new();
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, false), new OrganizationRetentionState(_organizationB, false)]);
        _ = _retention.PurgeAuditLogAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => CancelThenAsync(cts, () => throw new OperationCanceledException(cts.Token)));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Service().PurgeAllAsync(cts.Token)).ConfigureAwait(true);

        Assert.Equal(nameof(IRetentionStore.PurgeAuditLogAsync), this.StoreCalls()[^1]);
        Assert.Empty(_logger.Messages);
    }

    [Fact]
    public async Task CancelledTokenThatAStoreIgnores_StartsNoFurtherStep()
    {
        using CancellationTokenSource cts = new();
        _ = _retention.PurgeDeviceSessionsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => CancelThenAsync(cts, () => 0));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Service().PurgeOrganizationAsync(_organizationA, cts.Token)).ConfigureAwait(true);

        Assert.Equal(nameof(IRetentionStore.PurgeDeviceSessionsAsync), this.StoreCalls()[^1]);
    }

    [Fact]
    public async Task CancellationException_ThatIsNotOfThePass_IsAStepFailure()
    {
        this.FailStep("AuditLog", new TaskCanceledException());

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, result.StepsFailed);
        _ = await _retention.Received(1).PurgeAnnouncementsAsync(
            _organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task FailingStepOfOneOrganization_LeavesTheOtherPassComplete()
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, false), new OrganizationRetentionState(_organizationB, false)]);
        this.FailStep("AuditLog", new TimeoutException());
        StorageObjectId other = this.QueueObject(_organizationB);

        await this.Service().PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Null(await _objects.GetObjectAsync(_organizationB, other).ConfigureAwait(true));
        _ = await _retention.Received(1).PurgeAuditLogAsync(
            _organizationB, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string incomplete = Assert.Single(_logger.Messages, m => m.Contains("incomplete", StringComparison.Ordinal));
        Assert.Contains(_organizationA.Value.ToString(), incomplete, StringComparison.Ordinal);
    }

    private static readonly string[] s_allStoreCalls =
    [
        nameof(IRetentionStore.TombstoneExpiredMessagesAsync),
        nameof(IRetentionStore.ListClearedHistoryRoomsAsync),
        nameof(IRetentionStore.TombstoneClearedMessagesAsync),
        nameof(IRetentionStore.PurgeDeviceSessionsAsync),
        nameof(IRetentionStore.PurgeAuditLogAsync),
        nameof(IRetentionStore.PurgeAnnouncementsAsync),
        nameof(IRetentionStore.PurgeNotificationOutboxAsync),
        nameof(IRetentionStore.PurgeConnectorCommandsAsync),
        nameof(IRetentionStore.PurgePollActionsAsync),
        nameof(IRetentionStore.PurgeMarkerPushesAsync),
        nameof(IRetentionStore.ForgetFriendRequestPeopleAsync),
        nameof(IRetentionStore.PurgeInvalidatedPushDevicesAsync),
        nameof(IRetentionStore.PurgeCareFiguresAsync),
        nameof(IRetentionStore.QueueRecalledAttachmentsAsync),
        nameof(IRetentionStore.QueueUnusedProfilePicturesAsync),
        nameof(IRetentionStore.QueueUnheldFilesAsync),
        nameof(IRetentionStore.QueueUnheldFilesAsync),
    ];

    private static async Task<int> CancelThenAsync(CancellationTokenSource cts, Func<int> answer)
    {
        await cts.CancelAsync().ConfigureAwait(false);
        return answer();
    }

    private List<string> StoreCalls() => [.. _retention.ReceivedCalls().Select(c => c.GetMethodInfo().Name)];

    // The watermark moves only when the cleared-history batch succeeded, so it is not one of the calls every pass makes.
    private List<string> StoreCallsBeforeWatermark()
        => [.. this.StoreCalls().Where(c => c != nameof(IRetentionStore.AdvanceRoomPurgeWatermarkAsync))];

    private void GiveOneClearedRoom()
        => _ = _retention.ListClearedHistoryRoomsAsync(_organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([new ClearedHistoryRoom(new RoomId(Guid.CreateVersion7()), 5, 0)]);

    private void FailStep(string step, Exception error)
    {
        switch (step)
        {
            case "ExpiredMessages":
                _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "ClearedHistory":
                _ = _retention.TombstoneClearedMessagesAsync(_organizationA, Arg.Any<RoomId>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "DeviceSessions":
                _ = _retention.PurgeDeviceSessionsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "AuditLog":
                _ = _retention.PurgeAuditLogAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "Announcements":
                _ = _retention.PurgeAnnouncementsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "NotificationOutbox":
                _ = _retention.PurgeNotificationOutboxAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "ConnectorCommands":
                _ = _retention.PurgeConnectorCommandsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "PollActions":
                _ = _retention.PurgePollActionsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "MarkerPushes":
                _ = _retention.PurgeMarkerPushesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "FriendRequestPeople":
                _ = _retention.ForgetFriendRequestPeopleAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "PushDevices":
                _ = _retention.PurgeInvalidatedPushDevicesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "CareFigures":
                _ = _retention.PurgeCareFiguresAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "RecalledAttachments":
                _ = _retention.QueueRecalledAttachmentsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "UnusedProfilePictures":
                _ = _retention.QueueUnusedProfilePicturesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            case "UnsentChatFiles":
            case "UnheldCustomerMedia":
                UnheldFileKind kind = step == "UnsentChatFiles" ? UnheldFileKind.ChatAttachment : UnheldFileKind.CustomerMedia;
                _ = _retention.QueueUnheldFilesAsync(_organizationA, kind, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(step));
        }
    }

    private StorageObjectId QueueObject(OrganizationId organization, string key = "key", string fileName = "f.bin", DateTimeOffset? due = null)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        StorageObjectRecord record = new()
        {
            OrganizationId = organization,
            Id = id,
            UploaderId = MemberId.NewVersion7(),
            ObjectKey = key + "-" + id.Value.ToString("N"),
            OriginalFileName = fileName,
            ContentType = "application/pdf",
            SizeBytes = 10,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        };
        _objects.CreatePendingObjectAsync(organization, record).GetAwaiter().GetResult();
        _objects.QueueForDeletion(organization, id, due ?? _time.GetUtcNow());
        return id;
    }

    [Fact]
    public async Task Pass_PromotesRecalledAttachments_UsingNowMinusRecalledGraceAsCutoff_BeforeDeletingTheQueue()
    {
        DateTimeOffset now = _time.GetUtcNow();

        _ = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.Received(1).QueueRecalledAttachmentsAsync(
            _organizationA,
            now - RetentionPurgeService.RecalledAttachmentGrace,
            now,
            RetentionPurgeService.DefaultBatchSize,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);

        // Promotion runs after the tombstone/audit phases and before the queue is read for deletion.
        StorageObjectId id = this.QueueObject(_organizationB);
        _ = _retention.QueueRecalledAttachmentsAsync(_organizationB, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(1);
        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationB, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Null(await _objects.GetObjectAsync(_organizationB, id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Pass_RecalledPromotion_StopsBatchingWhenBatchIsShort_AndCapsBatchesPerCall()
    {
        _ = _retention.QueueRecalledAttachmentsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>())
            .Returns(50, 7);

        _ = await this.Service(batchSize: 50).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.Received(2).QueueRecalledAttachmentsAsync(
            _organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        _retention.ClearReceivedCalls();
        _ = _retention.QueueRecalledAttachmentsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>())
            .Returns(50);

        _ = await this.Service(batchSize: 50, maxBatches: 3).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.Received(3).QueueRecalledAttachmentsAsync(
            _organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), 50, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Pass_RecalledPromotion_CountsPromotedObjectsIntoObjectsQueued()
    {
        _ = _retention.TombstoneExpiredMessagesAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new TombstoneBatchResult(2, 2));
        _ = _retention.QueueRecalledAttachmentsAsync(_organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(3);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(5, result.ObjectsQueued);
        Assert.Equal(2, result.MessagesTombstoned);
    }

    [Fact]
    public async Task Pass_LegalHoldOrganization_NeverCallsQueueRecalledAttachments()
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organizationA, true)]);

        await this.Service().PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _retention.DidNotReceive().QueueRecalledAttachmentsAsync(
            Arg.Any<OrganizationId>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void RecalledAttachmentGrace_IsMoreThanTwiceTheDownloadTicketLifetime()
        => Assert.True(RetentionPurgeService.RecalledAttachmentGrace > 2 * StorageDomainPolicy.TicketLifetime);

    private RetentionPurgeService Service(
        int batchSize = 500,
        int maxBatches = 20,
        RetentionPolicy? policy = null,
        IStoredObjectClient? inspector = null,
        bool noInspector = false)
        => new(
            _retention,
            _objects,
            noInspector ? null : inspector ?? _inspector,
            new GlobalRetentionPolicyProvider(policy ?? RetentionPolicy.Defaults),
            _time,
            _logger,
            batchSize,
            maxBatches);

    private sealed class FailingPolicies(OrganizationId failing) : IRetentionPolicyProvider
    {
        public ValueTask<RetentionPolicy> GetAsync(OrganizationId organizationId, CancellationToken ct = default)
            => organizationId == failing ? throw new TimeoutException(Body) : ValueTask.FromResult(RetentionPolicy.Defaults);
    }

    private sealed class FailingInspector(string failingKeyPrefix) : IStoredObjectClient
    {
        public Task<StoredObjectProbe> ProbeAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
            => Task.FromResult(new StoredObjectProbe(StoredObjectProbeStatus.Missing, 0, string.Empty));

        public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
            => objectKey.StartsWith(failingKeyPrefix, StringComparison.Ordinal)
                ? throw new InvalidOperationException(objectKey)
                : Task.FromResult(true);
    }

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages => [.. _messages];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _messages.Add(formatter(state, exception) + (exception is null ? string.Empty : "\n" + exception));
    }
}
