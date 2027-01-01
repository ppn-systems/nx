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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class GroupSenderExportBuilderTests
{
    private const string ProviderId = "90123456789";
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Build_WritesManifestMessagesAndAttachments_ForThatSenderOnly()
    {
        Fixture f = new();
        Guid attachment = Guid.CreateVersion7();
        Guid groupOne = Guid.CreateVersion7();
        Guid first = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Nguyen Van Test", "first body", s_now, attachmentObjectId: attachment, conversationId: groupOne, attachmentRemovedAt: s_now.AddHours(1));
        Guid second = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Nguyen Van Test", "second body", s_now.AddMinutes(1), recalledAt: s_now.AddMinutes(2));
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, "another-sender", "Another", "someone else", s_now);
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, false, ProviderId, "Nguyen Van Test", "direct body", s_now);
        _ = f.Store.SeedGroupMessage(f.Organization, Guid.CreateVersion7(), true, ProviderId, "Nguyen Van Test", "other account body", s_now);
        _ = f.Store.SeedGroupMessage(OrganizationId.NewVersion7(), f.Account, true, ProviderId, "Nguyen Van Test", "organization b body", s_now);

        (Dictionary<string, string> entries, DataSubjectExportResult result) = await f.BuildAsync().ConfigureAwait(true);

        Assert.Equal(["attachments.json", "manifest.json", "mentions.json", "messages-0001.json"], [.. entries.Keys.Order(StringComparer.Ordinal)]);
        Assert.Equal(2, result.MessageCount);

        using JsonDocument manifest = JsonDocument.Parse(entries["manifest.json"]);
        Assert.Equal(1, manifest.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(f.Request.Id.ToString("N"), manifest.RootElement.GetProperty("requestId").GetString());
        Assert.Equal(f.Account.ToString("N"), manifest.RootElement.GetProperty("channelAccountId").GetString());
        Assert.Equal(ProviderId, manifest.RootElement.GetProperty("providerUserId").GetString());
        JsonElement sections = manifest.RootElement.GetProperty("sections");
        Assert.Equal(2, sections.GetProperty("messages").GetProperty("count").GetInt64());
        Assert.Equal(1, sections.GetProperty("messages").GetProperty("files").GetInt32());
        Assert.Equal(1, sections.GetProperty("attachments").GetProperty("count").GetInt64());

        using JsonDocument messages = JsonDocument.Parse(entries["messages-0001.json"]);
        JsonElement[] rows = [.. messages.RootElement.EnumerateArray()];
        Assert.Equal([first, second], [.. rows.Select(static r => r.GetProperty("messageId").GetGuid())]);
        Assert.Equal(["first body", "second body"], [.. rows.Select(static r => r.GetProperty("body").GetString()!)]);
        Assert.Equal(groupOne, rows[0].GetProperty("conversationId").GetGuid());
        Assert.Equal(1, rows[0].GetProperty("seq").GetInt64());
        Assert.Equal("Nguyen Van Test", rows[0].GetProperty("senderDisplayName").GetString());
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("recalledAt").ValueKind);
        Assert.Equal(JsonValueKind.String, rows[1].GetProperty("recalledAt").ValueKind);
        Assert.Equal(attachment, rows[0].GetProperty("attachment").GetProperty("objectId").GetGuid());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("attachment").ValueKind);

        using JsonDocument attachments = JsonDocument.Parse(entries["attachments.json"]);
        JsonElement row = Assert.Single(attachments.RootElement.EnumerateArray());
        Assert.Equal(first, row.GetProperty("messageId").GetGuid());
        Assert.Equal(attachment, row.GetProperty("objectId").GetGuid());
        Assert.Equal(JsonValueKind.String, row.GetProperty("attachmentRemovedByAdministratorAt").ValueKind);
        Assert.Equal(JsonValueKind.String, rows[0].GetProperty("attachment").GetProperty("attachmentRemovedByAdministratorAt").ValueKind);

        string all = string.Concat(entries.Values);
        foreach (string foreign in new[] { "someone else", "direct body", "other account body", "organization b body" })
        {
            Assert.DoesNotContain(foreign, all, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Build_EmptyResult_WritesEmptyMessagesFile()
    {
        Fixture f = new();

        (Dictionary<string, string> entries, DataSubjectExportResult result) = await f.BuildAsync().ConfigureAwait(true);

        Assert.Equal(0, result.MessageCount);
        using JsonDocument messages = JsonDocument.Parse(entries["messages-0001.json"]);
        Assert.Empty(messages.RootElement.EnumerateArray());
        using JsonDocument attachments = JsonDocument.Parse(entries["attachments.json"]);
        Assert.Empty(attachments.RootElement.EnumerateArray());
    }

    [Fact]
    public async Task Build_OverCap_ThrowsTooLarge()
    {
        Fixture f = new();
        for (int i = 0; i < 20; i++)
        {
            _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", new string('x', 500), s_now.AddSeconds(i));
        }

        using MemoryStream buffer = new();
        _ = await Assert.ThrowsAsync<DataSubjectExportTooLargeException>(
            () => f.Builder.BuildAsync(f.Request, buffer, maxBytes: 100, CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public async Task RunOnce_GroupSenderExport_CompletesAndNullsProviderId()
    {
        Fixture f = new();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "body", s_now);
        InMemoryStoredObjectWriter writer = new();
        DataSubjectJobRunner runner = f.NewJobRunner(writer);
        _ = await f.Store.InsertAsync(f.Request, null).ConfigureAwait(true);

        int processed = await runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, processed);
        DataSubjectRequest stored = Assert.Single(f.Store.Requests);
        Assert.Equal(DataSubjectRequestStatus.Completed, stored.Status);
        Assert.Null(stored.SubjectProviderUserId);
        Assert.Equal(1, stored.MessageCount);
        Assert.Equal(1, writer.PutCount);
        AuditLogEntry audit = Assert.Single(f.Store.Audits, static a => a.Action == AuditAction.DataSubjectExportGenerated);
        Assert.Null(audit.TargetMemberId);
        Assert.Equal(AuditTargetKind.DataSubjectRequest, audit.TargetKind);
        Assert.Equal(f.Request.Id, audit.TargetId);
    }

    [Fact]
    public async Task RunOnce_GroupSenderExport_WithoutSubject_FailsWithoutExport()
    {
        Fixture f = new();
        InMemoryStoredObjectWriter writer = new();
        DataSubjectJobRunner runner = f.NewJobRunner(writer);
        _ = await f.Store.InsertAsync(f.Request with { SubjectProviderUserId = null }, null).ConfigureAwait(true);

        _ = await runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, writer.PutCount);
        Assert.NotEqual(DataSubjectRequestStatus.Completed, Assert.Single(f.Store.Requests).Status);
    }

    [Fact]
    public async Task RunOnce_GroupSenderErasure_Completes()
    {
        Fixture f = new();
        _ = f.Store.SeedGroupMessage(f.Organization, f.Account, true, ProviderId, "Name", "body", s_now);
        DataSubjectJobRunner runner = f.NewJobRunner(new InMemoryStoredObjectWriter());
        _ = await f.Store.InsertAsync(
            f.Request with { Kind = DataSubjectRequestKind.GroupSenderErasure },
            null).ConfigureAwait(true);

        int processed = await runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, processed);
        DataSubjectRequest stored = Assert.Single(f.Store.Requests);
        Assert.Equal(DataSubjectRequestStatus.Completed, stored.Status);
        Assert.Equal(ProviderId, stored.SubjectProviderUserId);
        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, Assert.Single(f.Store.GroupMessages(f.Organization)).ProviderUserId, StringComparison.Ordinal);
        _ = Assert.Single(f.Store.Audits, static a => a.Action == AuditAction.GroupSenderErased);
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Organization = OrganizationId.NewVersion7();
            this.Time = new FakeTimeProvider(s_now);
            this.Store = new InMemoryDataSubjectStore();
            this.Builder = new DataSubjectExportBuilder(this.Store, this.Time);
            this.Request = new DataSubjectRequest
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.GroupSenderExport,
                SubjectChannelAccountId = this.Account,
                SubjectProviderUserId = ProviderId,
                Status = DataSubjectRequestStatus.Queued,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
        }

        public OrganizationId Organization { get; }

        public Guid Account { get; } = Guid.CreateVersion7();

        public FakeTimeProvider Time { get; }

        public InMemoryDataSubjectStore Store { get; }

        public DataSubjectExportBuilder Builder { get; }

        public DataSubjectRequest Request { get; }

        public DataSubjectJobRunner NewJobRunner(InMemoryStoredObjectWriter writer)
            => new(
                this.Store,
                this.Store,
                this.Builder,
                new DataSubjectErasureRunner(this.Store, this.Store, this.Store, new NoopRealtime(), this.Time),
                writer,
                this.Time,
                new DataSubjectSettings(),
                NullLogger.Instance);

        public async Task<(Dictionary<string, string> Entries, DataSubjectExportResult Result)> BuildAsync()
        {
            using MemoryStream buffer = new();
            DataSubjectExportResult result = await this.Builder.BuildAsync(this.Request, buffer, DataSubjectPolicy.DefaultExportMaxBytes, CancellationToken.None).ConfigureAwait(false);
            buffer.Position = 0;
            Dictionary<string, string> entries = new(StringComparer.Ordinal);
            using ZipArchive zip = new(buffer, ZipArchiveMode.Read);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                Stream entryStream = await entry.OpenAsync().ConfigureAwait(false);
                await using (entryStream.ConfigureAwait(false))
                {
                    using StreamReader reader = new(entryStream, Encoding.UTF8);
                    entries[entry.FullName] = await reader.ReadToEndAsync().ConfigureAwait(false);
                }
            }

            return (entries, result);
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
