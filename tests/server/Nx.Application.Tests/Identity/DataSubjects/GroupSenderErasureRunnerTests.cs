// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class GroupSenderErasureRunnerTests
{
    private const string ProviderId = "90123456789";
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Run_AnonymisesOnlyThatSenderInGroupConversationsOfThatAccount()
    {
        Fixture f = new();
        Guid otherAccount = Guid.CreateVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        Guid groupOne = Guid.CreateVersion7();
        Guid groupTwo = Guid.CreateVersion7();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "target one", s_now, conversationId: groupOne);
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "target two", s_now.AddMinutes(1), conversationId: groupTwo);
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, false, ProviderId, "Name", "direct", s_now);
        _ = f.Store.SeedGroupMessage(f.Organization, otherAccount, true, ProviderId, "Name", "other account", s_now);
        _ = f.Store.SeedGroupMessage(organizationB, f.Account, true, ProviderId, "Name", "organization b", s_now);
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "another-sender", "Another", "same group", s_now, conversationId: groupOne);

        DataSubjectRequest result = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, result.Status);
        IReadOnlyList<(string ProviderUserId, string? DisplayName, string Body, Guid? AttachmentObjectId, Guid ConversationId, long Seq)> rows = f.Store.GroupMessages(f.Organization);
        (string ProviderUserId, string? DisplayName, string Body, Guid? AttachmentObjectId, Guid ConversationId, long Seq)[] changed =
            [.. rows.Where(static r => r.Body is "target one" or "target two")];
        Assert.Equal(2, changed.Length);
        string token = changed[0].ProviderUserId;
        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, token, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderId, token, StringComparison.Ordinal);
        Assert.All(changed, r =>
        {
            Assert.Equal(token, r.ProviderUserId);
            Assert.True(string.IsNullOrEmpty(r.DisplayName));
        });

        foreach (string body in new[] { "direct", "other account", "same group" })
        {
            (string providerUserId, string? displayName, _, _, _, _) = rows.Single(r => r.Body == body);
            Assert.NotEqual(token, providerUserId);
            Assert.False(string.IsNullOrEmpty(displayName));
        }

        Assert.Equal(ProviderId, rows.Single(static r => r.Body == "direct").ProviderUserId);
        Assert.Equal(ProviderId, rows.Single(static r => r.Body == "other account").ProviderUserId);
        Assert.Equal("another-sender", rows.Single(static r => r.Body == "same group").ProviderUserId);
        (string foreignProviderId, string? foreignDisplayName, _, _, _, _) = Assert.Single(f.Store.GroupMessages(organizationB));
        Assert.Equal(ProviderId, foreignProviderId);
        Assert.Equal("Name", foreignDisplayName);
    }

    [Fact]
    public async Task Run_KeepsBodiesAndAttachments()
    {
        Fixture f = new();
        Guid attachment = Guid.CreateVersion7();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "text stays", s_now, attachmentObjectId: attachment);
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "second stays", s_now.AddMinutes(1));

        _ = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        IReadOnlyList<(string ProviderUserId, string? DisplayName, string Body, Guid? AttachmentObjectId, Guid ConversationId, long Seq)> rows = f.Store.GroupMessages(f.Organization);
        Assert.Equal(["text stays", "second stays"], [.. rows.Select(static r => r.Body)]);
        Assert.Equal(attachment, rows[0].AttachmentObjectId);
        Assert.Null(rows[1].AttachmentObjectId);
    }

    [Fact]
    public async Task Run_IsResumableAndIdempotent()
    {
        Fixture f = new();
        int total = DataSubjectErasureRunner.BatchSize + 5;
        for (int i = 0; i < total; i++)
        {
            _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "m", s_now.AddSeconds(i));
        }

        DataSubjectRequest request = await f.InsertAsync().ConfigureAwait(true);
        f.Store.FailNext("group-anonymise", new InvalidOperationException("boom"), skipCalls: 1);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Runner.RunAsync(request, CancellationToken.None)).ConfigureAwait(true);

        // The first batch committed, the second did not: some rows still carry the raw id.
        Assert.Equal(DataSubjectErasureRunner.BatchSize, f.Store.GroupMessages(f.Organization).Count(static r => r.ProviderUserId.StartsWith(GroupSenderPolicy.ErasedPrefix, StringComparison.Ordinal)));
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;

        DataSubjectRequest result = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, result.Status);
        Assert.DoesNotContain(f.Store.GroupMessages(f.Organization), static r => r.ProviderUserId == ProviderId);
        Assert.Equal(total, f.Store.GroupMessages(f.Organization).Count(static r => r.ProviderUserId.StartsWith(GroupSenderPolicy.ErasedPrefix, StringComparison.Ordinal)));

        string[] before = [.. f.Store.GroupMessages(f.Organization).Select(static r => r.ProviderUserId)];
        _ = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(before, f.Store.GroupMessages(f.Organization).Select(static r => r.ProviderUserId).ToArray());
        _ = Assert.Single(f.Store.Audits, static a => a.Action == AuditAction.GroupSenderErased);
    }

    [Fact]
    public async Task Run_LegalHold_Blocks_AndLeavesRowsUntouched()
    {
        Fixture f = new();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "keep", s_now);
        f.Store.SetLegalHold(f.Organization, true);

        DataSubjectRequest result = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        (string providerUserId, string? displayName, _, _, _, _) = Assert.Single(f.Store.GroupMessages(f.Organization));
        Assert.Equal(ProviderId, providerUserId);
        Assert.Equal("Name", displayName);
        Assert.Contains(f.Store.Audits, static a => a.Action == AuditAction.DataSubjectRequestBlocked);
        Assert.DoesNotContain(f.Store.Audits, static a => a.Action == AuditAction.GroupSenderErased);
        Assert.Null(Assert.Single(f.Store.Requests).SubjectProviderUserId);
    }

    [Fact]
    public async Task Run_Completion_KeepsStoredProviderId_ForTheReplayWindow()
    {
        Fixture f = new();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "m", s_now);
        DataSubjectRequest request = await f.InsertAsync().ConfigureAwait(true);
        Assert.Equal(ProviderId, Assert.Single(f.Store.Requests).SubjectProviderUserId);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest stored = Assert.Single(f.Store.Requests);
        Assert.Equal(DataSubjectRequestStatus.Completed, stored.Status);
        Assert.Equal(ProviderId, stored.SubjectProviderUserId);
    }

    [Fact]
    public async Task Run_BatchesAcrossBatchSize_WithOneTokenPerRequest()
    {
        Fixture f = new();
        int total = (DataSubjectErasureRunner.BatchSize * 2) + 1;
        for (int i = 0; i < total; i++)
        {
            _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "m", s_now.AddSeconds(i));
        }

        DataSubjectRequest result = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, result.Status);
        string[] tokens = [.. f.Store.GroupMessages(f.Organization).Select(static r => r.ProviderUserId).Distinct()];
        string token = Assert.Single(tokens);
        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, token, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_TwoErasuresOfTheSameId_YieldDifferentTokensUnrelatedToTheId()
    {
        Fixture f = new();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "first", s_now);
        _ = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);
        // The same person writes again under the real id (no suppression list in this prompt) and is erased once more.
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "second", s_now.AddMinutes(1));
        _ = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        IReadOnlyList<(string ProviderUserId, string? DisplayName, string Body, Guid? AttachmentObjectId, Guid ConversationId, long Seq)> rows = f.Store.GroupMessages(f.Organization);
        string first = rows.Single(static r => r.Body == "first").ProviderUserId;
        string second = rows.Single(static r => r.Body == "second").ProviderUserId;
        Assert.NotEqual(first, second);
        Assert.DoesNotContain(ProviderId, first + second, StringComparison.Ordinal);
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Organization = OrganizationId.NewVersion7();
            this.Store = new InMemoryDataSubjectStore();
            this.Runner = new DataSubjectErasureRunner(this.Store, this.Store, this.Store, new NoopRealtime(), new FakeTimeProvider(s_now));
        }

        public OrganizationId Organization { get; }

        public Guid Account { get; } = Guid.CreateVersion7();

        public InMemoryDataSubjectStore Store { get; }

        public DataSubjectErasureRunner Runner { get; }

        public async Task<DataSubjectRequest> InsertAsync()
        {
            DataSubjectRequest request = new()
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.GroupSenderErasure,
                SubjectChannelAccountId = this.Account,
                SubjectProviderUserId = ProviderId,
                Status = DataSubjectRequestStatus.Running,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
                LockedUntil = s_now.AddMinutes(10),
                Attempts = 1,
            };
            _ = await this.Store.InsertAsync(request, null).ConfigureAwait(false);
            return request;
        }
    }

    private sealed class NoopRealtime : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
