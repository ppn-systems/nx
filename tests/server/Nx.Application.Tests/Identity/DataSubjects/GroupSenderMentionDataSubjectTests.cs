// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

/// <summary>The group-sender erasure and export cover the outbound @mentions that address the subject.</summary>
public sealed class GroupSenderMentionDataSubjectTests
{
    private const string ProviderId = "90123456789";
    private static readonly DateTimeOffset s_now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Erasure_PseudonymisesMentionIdsWithTheSamePseudonymAsTheMessages()
    {
        Fixture f = new();
        Guid conversation = Guid.CreateVersion7();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "@x", s_now, conversationId: conversation);
        Guid agentMessage = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "agent-side", "Agent", "@Name hi", s_now.AddMinutes(1), conversationId: conversation);
        f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 2, agentMessage, 0, ProviderId, 0, 5);

        _ = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        string messageToken = f.Store.GroupMessages(f.Organization).Single(static r => r.Body == "@x").ProviderUserId;
        (string mentionId, int offset, int length) = Assert.Single(f.Store.GroupMentions(f.Organization));
        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, mentionId, StringComparison.Ordinal);
        Assert.Equal(messageToken, mentionId);
        Assert.DoesNotContain(ProviderId, mentionId, StringComparison.Ordinal);
        Assert.Equal((0, 5), (offset, length));
    }

    [Fact]
    public async Task Erasure_LeavesMentionsOfOtherUsersAndOtherAccountsUntouched()
    {
        Fixture f = new();
        Guid conversation = Guid.CreateVersion7();
        Guid otherAccount = Guid.CreateVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        Guid message = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "agent-side", "Agent", "@a @b", s_now, conversationId: conversation);
        f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 1, message, 0, ProviderId, 0, 2);
        f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 1, message, 1, "another-user", 3, 2);
        f.Store.SeedGroupMention(f.Organization, otherAccount, true, conversation, 1, message, 2, ProviderId, 6, 2);
        f.Store.SeedGroupMention(f.Organization, f.Account, false, conversation, 1, message, 3, ProviderId, 9, 2);
        f.Store.SeedGroupMention(organizationB, f.Account, true, conversation, 1, message, 0, ProviderId, 0, 2);

        _ = await f.Runner.RunAsync(await f.InsertAsync().ConfigureAwait(true), CancellationToken.None).ConfigureAwait(true);

        string[] own = [.. f.Store.GroupMentions(f.Organization).Select(static m => m.ProviderUserId)];
        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, own[0], StringComparison.Ordinal);
        Assert.Equal(["another-user", ProviderId, ProviderId], own[1..]);
        Assert.Equal(ProviderId, Assert.Single(f.Store.GroupMentions(organizationB)).ProviderUserId);
    }

    [Fact]
    public async Task Erasure_MentionsLoopRunsBeforeThePhaseAdvances()
    {
        Fixture f = new();
        Guid conversation = Guid.CreateVersion7();
        Guid message = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "agent-side", "Agent", "@a", s_now, conversationId: conversation);
        f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 1, message, 0, ProviderId, 0, 2);
        DataSubjectRequest request = await f.InsertAsync().ConfigureAwait(true);
        f.Store.FailNext("group-mention-anonymise", new InvalidOperationException("boom"));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Runner.RunAsync(request, CancellationToken.None)).ConfigureAwait(true);

        // The mention step failed before the phase advanced, so the request is still at phase 0 and not completed.
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(0, persisted.Phase);
        Assert.NotEqual(DataSubjectRequestStatus.Completed, persisted.Status);
        Assert.Equal(ProviderId, Assert.Single(f.Store.GroupMentions(f.Organization)).ProviderUserId);
    }

    [Fact]
    public async Task Erasure_IsResumableAfterAMentionBatchFault()
    {
        Fixture f = new();
        Guid conversation = Guid.CreateVersion7();
        Guid message = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "agent-side", "Agent", "@a", s_now, conversationId: conversation);
        int total = DataSubjectErasureRunner.BatchSize + 5;
        for (int i = 0; i < total; i++)
        {
            f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 1, message, (short)i, ProviderId, 0, 2);
        }

        DataSubjectRequest request = await f.InsertAsync().ConfigureAwait(true);
        f.Store.FailNext("group-mention-anonymise", new InvalidOperationException("boom"), skipCalls: 1);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Runner.RunAsync(request, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(DataSubjectErasureRunner.BatchSize, f.Store.GroupMentions(f.Organization).Count(static m => m.ProviderUserId.StartsWith(GroupSenderPolicy.ErasedPrefix, StringComparison.Ordinal)));
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;

        DataSubjectRequest result = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, result.Status);
        Assert.DoesNotContain(f.Store.GroupMentions(f.Organization), static m => m.ProviderUserId == ProviderId);
        Assert.Equal(total, f.Store.GroupMentions(f.Organization).Count(static m => m.ProviderUserId.StartsWith(GroupSenderPolicy.ErasedPrefix, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Export_ListsMentionsOfTheSubjectWithoutBodyOrOtherIds()
    {
        Fixture f = new();
        Guid conversation = Guid.CreateVersion7();
        Guid message = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "agent-side", "Agent", "secret agent body @Name", s_now, conversationId: conversation);
        f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 1, message, 0, ProviderId, 18, 5);
        f.Store.SeedGroupMention(f.Organization, f.Account, true, conversation, 1, message, 1, "another-user-id", 0, 2);

        using MemoryStream buffer = new();
        DataSubjectExportBuilder builder = new(f.Store, new FakeTimeProvider(s_now));
        _ = await builder.BuildAsync(f.ExportRequest(), buffer, DataSubjectPolicy.DefaultExportMaxBytes, CancellationToken.None).ConfigureAwait(true);
        buffer.Position = 0;
        Dictionary<string, string> entries = new(StringComparer.Ordinal);
        using (ZipArchive zip = new(buffer, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                Stream stream = await entry.OpenAsync().ConfigureAwait(true);
                await using (stream.ConfigureAwait(true))
                {
                    using StreamReader reader = new(stream, Encoding.UTF8);
                    entries[entry.FullName] = await reader.ReadToEndAsync().ConfigureAwait(true);
                }
            }
        }

        using JsonDocument mentions = JsonDocument.Parse(entries["mentions.json"]);
        JsonElement row = Assert.Single(mentions.RootElement.EnumerateArray());
        Assert.Equal(message, row.GetProperty("messageId").GetGuid());
        Assert.Equal(conversation, row.GetProperty("conversationId").GetGuid());
        Assert.Equal(18, row.GetProperty("offset").GetInt32());
        Assert.Equal(5, row.GetProperty("length").GetInt32());
        Assert.DoesNotContain("secret agent body", entries["mentions.json"], StringComparison.Ordinal);
        Assert.DoesNotContain("another-user-id", string.Concat(entries.Values), StringComparison.Ordinal);

        using JsonDocument manifest = JsonDocument.Parse(entries["manifest.json"]);
        JsonElement section = manifest.RootElement.GetProperty("sections").GetProperty("mentions");
        Assert.Equal(1, section.GetProperty("count").GetInt64());
        Assert.True(section.GetProperty("complete").GetBoolean());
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

        public DataSubjectRequest ExportRequest()
            => this.NewRequest(DataSubjectRequestKind.GroupSenderExport, DataSubjectRequestStatus.Queued);

        public async Task<DataSubjectRequest> InsertAsync()
        {
            DataSubjectRequest request = this.NewRequest(DataSubjectRequestKind.GroupSenderErasure, DataSubjectRequestStatus.Running) with
            {
                LockedUntil = s_now.AddMinutes(10),
                Attempts = 1,
            };
            _ = await this.Store.InsertAsync(request, null).ConfigureAwait(false);
            return request;
        }

        private DataSubjectRequest NewRequest(DataSubjectRequestKind kind, DataSubjectRequestStatus status)
            => new()
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = kind,
                SubjectChannelAccountId = this.Account,
                SubjectProviderUserId = ProviderId,
                Status = status,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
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
