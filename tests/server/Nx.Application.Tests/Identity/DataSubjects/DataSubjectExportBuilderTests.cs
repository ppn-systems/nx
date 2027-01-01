// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class DataSubjectExportBuilderTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Export_ContainsAllSections_AndManifestCounts()
    {
        Fixture f = new();
        f.SeedMessages(3, recalled: false);

        (Dictionary<string, string> entries, DataSubjectExportResult result) = await f.BuildAsync().ConfigureAwait(true);

        foreach (string name in new[] { "manifest.json", "profile.json", "memberships.json", "messages-0001.json", "attachments.json", "audit-events.json", "privacy-acknowledgements.json", "sessions.json", "quick-replies.json", "board-items.json", "friend-requests.json", "channel-poll-actions.json", "conversation-labels.json", "reactions.json" })
        {
            Assert.True(entries.ContainsKey(name), name);
        }

        Assert.Equal(3, result.MessageCount);
        using JsonDocument manifest = JsonDocument.Parse(entries["manifest.json"]);
        JsonElement sections = manifest.RootElement.GetProperty("sections");
        Assert.Equal(3, sections.GetProperty("messages").GetProperty("count").GetInt64());
        Assert.Equal(1, sections.GetProperty("memberships").GetProperty("count").GetInt64());
        Assert.Equal(1, sections.GetProperty("attachments").GetProperty("count").GetInt64());
        Assert.Equal(1, sections.GetProperty("auditEvents").GetProperty("count").GetInt64());
        Assert.Equal(1, sections.GetProperty("privacyAcknowledgements").GetProperty("count").GetInt64());
        Assert.Equal(1, sections.GetProperty("sessions").GetProperty("count").GetInt64());
        Assert.True(sections.GetProperty("messages").GetProperty("complete").GetBoolean());
        Assert.Equal(
            "Votes in anonymous polls are not included, because an administrator downloads this file.",
            sections.GetProperty("pollVotes").GetProperty("note").GetString());
        Assert.Equal(1, manifest.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(f.Request.Id.ToString("N"), manifest.RootElement.GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task Export_WhatTheMemberWrote_IsCountedInTheManifestAsItIsWritten()
    {
        Fixture f = new();

        // A different number in each section, so a count taken from the wrong list shows.
        for (int i = 0; i < 4; i++)
        {
            if (i < 1)
            {
                f.Store.SeedBoardItem(f.Organization, f.Member, BoardItem("content"));
            }

            if (i < 2)
            {
                f.Store.SeedFriendRequest(f.Organization, f.Member, FriendRequest("hello"));
            }

            if (i < 3)
            {
                f.Store.SeedConversationLabel(f.Organization, f.Member, Label("label"));
            }

            f.Store.SeedReaction(f.Organization, f.Member, new DataSubjectExportReaction(Guid.CreateVersion7(), Guid.CreateVersion7(), "x", s_now));
        }

        (Dictionary<string, string> entries, _) = await f.BuildAsync().ConfigureAwait(true);

        using JsonDocument manifest = JsonDocument.Parse(entries["manifest.json"]);
        Assert.Equal(
            "Internal notes and replies to customers are not included, because they can hold data of customers and an administrator downloads this file. Names and topics of rooms, and which conversations carry which private label, are not included either. The server keeps a secret part of the key of the data on the member's devices once a device has asked for it; the value is not included. An employment record about the member, with files such as copies of papers, may exist and is not included either; the employer shows it on request.",
            manifest.RootElement.GetProperty("note").GetString());
        AssertSection(entries, manifest, "boardItems", "board-items.json", 1);
        AssertSection(entries, manifest, "friendRequests", "friend-requests.json", 2);
        AssertSection(entries, manifest, "conversationLabels", "conversation-labels.json", 3);
        AssertSection(entries, manifest, "reactions", "reactions.json", 4);
    }

    [Fact]
    public async Task Export_SaysThatAFileWasRemovedByAnAdministrator_AndWhen()
    {
        Fixture f = new();
        Guid room = Guid.CreateVersion7();
        f.Store.SeedMessages(
            f.Organization,
            f.Member,
            [
                new DataSubjectExportMessage(Guid.CreateVersion7(), room, 1, s_now, null, null, 0, null, "giữ nguyên", Guid.CreateVersion7()),
                new DataSubjectExportMessage(Guid.CreateVersion7(), room, 2, s_now.AddSeconds(1), null, null, 0, null, "chữ còn lại", Guid.CreateVersion7(), s_now.AddDays(2)),
            ]);

        (Dictionary<string, string> entries, _) = await f.BuildAsync().ConfigureAwait(true);

        using JsonDocument messages = JsonDocument.Parse(entries["messages-0001.json"]);
        List<JsonElement> written = [.. messages.RootElement.EnumerateArray()];
        Assert.Equal(JsonValueKind.Null, written[0].GetProperty("attachmentRemovedByAdministratorAt").ValueKind);
        Assert.Equal(s_now.AddDays(2), written[1].GetProperty("attachmentRemovedByAdministratorAt").GetDateTimeOffset());
        Assert.Equal("chữ còn lại", written[1].GetProperty("body").GetString());
    }

    [Fact]
    public async Task Export_WritesTheSectionsAMemberHasNothingIn()
    {
        Fixture f = new();

        (Dictionary<string, string> entries, _) = await f.BuildAsync().ConfigureAwait(true);

        using JsonDocument manifest = JsonDocument.Parse(entries["manifest.json"]);
        AssertSection(entries, manifest, "boardItems", "board-items.json", 0);
        AssertSection(entries, manifest, "friendRequests", "friend-requests.json", 0);
        AssertSection(entries, manifest, "conversationLabels", "conversation-labels.json", 0);
        AssertSection(entries, manifest, "reactions", "reactions.json", 0);
    }

    // The archive is measured after each section, so an oversized one ends the build before the next is read.
    [Theory]
    [InlineData("boardItems", "friendRequests")]
    [InlineData("friendRequests", "conversationLabels")]
    [InlineData("conversationLabels", "reactions")]
    public async Task Export_TooLargeSection_StopsBeforeTheNextRead(string oversized, string next)
    {
        Fixture f = new();
        string bulk = string.Concat(Enumerable.Range(0, 2000).Select(static _ => Guid.NewGuid().ToString("N")));
        if (oversized == "boardItems")
        {
            f.Store.SeedBoardItem(f.Organization, f.Member, BoardItem(bulk));
        }
        else if (oversized == "friendRequests")
        {
            f.Store.SeedFriendRequest(f.Organization, f.Member, FriendRequest(bulk));
        }
        else
        {
            f.Store.SeedConversationLabel(f.Organization, f.Member, Label(bulk));
        }

        _ = await Assert.ThrowsAsync<DataSubjectExportTooLargeException>(async () =>
        {
            using MemoryStream buffer = new();
            _ = await f.Builder.BuildAsync(f.Request, buffer, maxBytes: 20_000, CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);

        Assert.Contains(oversized, f.Store.WrittenSectionReads);
        Assert.DoesNotContain(next, f.Store.WrittenSectionReads);
    }

    // Said in every customer export, so a reworded or dropped sentence has to be seen.
    [Fact]
    public async Task ContactExport_ManifestSaysWhatIsLeftOut()
    {
        Fixture f = new();
        using MemoryStream buffer = new();
        _ = await f.Builder.BuildAsync(
            f.Request with { Kind = DataSubjectRequestKind.ContactExport, SubjectMemberId = null, SubjectContactId = Guid.CreateVersion7() },
            buffer,
            DataSubjectPolicy.DefaultExportMaxBytes,
            CancellationToken.None).ConfigureAwait(true);

        buffer.Position = 0;
        using ZipArchive zip = new(buffer, ZipArchiveMode.Read);
        Stream entry = await zip.GetEntry("manifest.json")!.OpenAsync().ConfigureAwait(true);
        await using (entry.ConfigureAwait(true))
        {
            using JsonDocument manifest = await JsonDocument.ParseAsync(entry).ConfigureAwait(true);
            Assert.Equal(
                "Messages of group conversations are not included. Members of the organization are not named: \"agent\" stands for any of them. A recalled message is marked and keeps the text the server still holds. Files are listed, not included.",
                manifest.RootElement.GetProperty("note").GetString());
        }
    }

    // No writer has to remember the cap: the archive measures itself after each entry.
    [Fact]
    public async Task Archive_EntryOverTheCap_ThrowsAsItIsWritten()
    {
        using MemoryStream buffer = new();
        ExportArchive archive = new(buffer, maxBytes: 10);
        await using (archive.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAsync<DataSubjectExportTooLargeException>(
                () => archive.WriteObjectAsync("a.json", "a", 0, static w => { w.WriteStartObject(); w.WriteEndObject(); }, CancellationToken.None)).ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<DataSubjectExportTooLargeException>(
                () => archive.WriteListAsync("b.json", "b", [1], static (w, n) => w.WriteNumberValue(n), note: null, CancellationToken.None)).ConfigureAwait(true);
        }
    }

    // Without a flush the writer keeps the whole list, and nothing of it reaches the archive until the last row is written.
    [Fact]
    public async Task Export_LongList_ReachesTheArchiveWhileItIsWritten()
    {
        Fixture f = new();
        using MemoryStream buffer = new();
        MeasuredReactions rows = new(5000, buffer);
        f.Store.ReactionsAsGiven = rows;

        _ = await f.Builder.BuildAsync(f.Request, buffer, DataSubjectPolicy.DefaultExportMaxBytes, CancellationToken.None).ConfigureAwait(true);

        Assert.True(rows.LengthAtLastRow > rows.LengthAtFirstRow + 20_000, $"{rows.LengthAtFirstRow} to {rows.LengthAtLastRow}");
        buffer.Position = 0;
        using ZipArchive zip = new(buffer, ZipArchiveMode.Read);
        Stream entry = await zip.GetEntry("reactions.json")!.OpenAsync().ConfigureAwait(true);
        await using (entry.ConfigureAwait(true))
        {
            using JsonDocument written = await JsonDocument.ParseAsync(entry).ConfigureAwait(true);
            Assert.Equal(5000, written.RootElement.GetArrayLength());
        }
    }

    // Notes how long the archive is when the builder takes the first and the last row.
    private sealed class MeasuredReactions(int count, Stream archive) : IReadOnlyList<DataSubjectExportReaction>
    {
        public long LengthAtFirstRow { get; private set; }

        public long LengthAtLastRow { get; private set; }

        public int Count => count;

        public DataSubjectExportReaction this[int index]
        {
            get
            {
                if (index == 0)
                {
                    this.LengthAtFirstRow = archive.Length;
                }
                else if (index == count - 1)
                {
                    this.LengthAtLastRow = archive.Length;
                }

                return new DataSubjectExportReaction(Guid.NewGuid(), Guid.NewGuid(), "x", s_now);
            }
        }

        public IEnumerator<DataSubjectExportReaction> GetEnumerator() => Enumerable.Range(0, count).Select(i => this[i]).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    private static DataSubjectExportBoardItem BoardItem(string content)
        => new(Guid.CreateVersion7(), Guid.CreateVersion7(), 1, "title", content, null, false, s_now, s_now);

    private static DataSubjectExportFriendRequest FriendRequest(string greeting)
        => new(Guid.CreateVersion7(), Guid.CreateVersion7(), true, greeting, "search", 1, s_now, s_now);

    private static DataSubjectExportConversationLabel Label(string name)
        => new(Guid.CreateVersion7(), name, 0, 0, s_now);

    private static void AssertSection(Dictionary<string, string> entries, JsonDocument manifest, string section, string file, int count)
    {
        JsonElement entry = manifest.RootElement.GetProperty("sections").GetProperty(section);
        Assert.Equal(count, entry.GetProperty("count").GetInt32());
        Assert.True(entry.GetProperty("complete").GetBoolean());
        using JsonDocument rows = JsonDocument.Parse(entries[file]);
        Assert.Equal(count, rows.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Export_MessagesPagedAcrossFiles_NoDuplicatesNoGaps()
    {
        Fixture f = new();
        f.SeedMessages((ExportArchive.MessagesPerFile * 2) + 1, recalled: false);

        (Dictionary<string, string> entries, DataSubjectExportResult result) = await f.BuildAsync().ConfigureAwait(true);

        string[] files = [.. entries.Keys.Where(static k => k.StartsWith("messages-", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        Assert.Equal(["messages-0001.json", "messages-0002.json", "messages-0003.json"], files);
        List<long> seqs = [];
        foreach (string file in files)
        {
            using JsonDocument doc = JsonDocument.Parse(entries[file]);
            seqs.AddRange(doc.RootElement.EnumerateArray().Select(static e => e.GetProperty("roomSeq").GetInt64()));
        }

        Assert.Equal((ExportArchive.MessagesPerFile * 2) + 1, result.MessageCount);
        Assert.Equal(Enumerable.Range(1, (ExportArchive.MessagesPerFile * 2) + 1).Select(static i => (long)i), seqs);
    }

    [Fact]
    public async Task Export_OmitsPasswordHashAndTokenHashes()
    {
        Fixture f = new();
        f.SeedMessages(1, recalled: false);

        (Dictionary<string, string> entries, _) = await f.BuildAsync().ConfigureAwait(true);

        foreach (string text in entries.Values)
        {
            Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tokenHash", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("token_hash", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Export_AuditRowsAboutStaffRecords_HoldNoRecordFileOrKind()
    {
        Fixture f = new();
        Guid record = Guid.CreateVersion7();
        Guid file = Guid.CreateVersion7();
        f.Store.SeedSections(
            f.Organization,
            f.Member,
            memberships: [],
            attachments: [],
            auditEvents:
            [
                .. new[] { AuditAction.StaffFileAdded, AuditAction.StaffFileOpened, AuditAction.StaffFileDeleted, AuditAction.StaffValueRevealed }.Select(
                    action => new DataSubjectExportAuditEvent(Guid.CreateVersion7(), (short)action, s_now.AddDays(-1), (short)AuditTargetKind.StaffRecord, record, f.Member.Value, null, $"{{\"fileId\":\"{file}\",\"fileKind\":7}}")),
            ],
            acks: [],
            sessions: []);

        (Dictionary<string, string> entries, _) = await f.BuildAsync().ConfigureAwait(true);

        foreach (string text in entries.Values)
        {
            Assert.DoesNotContain(record.ToString(), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(file.ToString(), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("fileKind", text, StringComparison.Ordinal);
        }

        Assert.Contains(entries.Values, static text => text.Contains(((int)AuditAction.StaffFileOpened).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Export_AuditRowsOfTheFileLibrary_NameTheViewing_WithoutWhoseFilesOrTheFilter()
    {
        Fixture f = new();
        Guid other = Guid.CreateVersion7();
        Guid file = Guid.CreateVersion7();
        AuditAction[] actions =
        [
            AuditAction.FileListViewed, AuditAction.FileLinksGiven, AuditAction.FileOpened, AuditAction.FileDownloaded,
            AuditAction.FileFiguresViewed,
        ];
        f.Store.SeedSections(
            f.Organization,
            f.Member,
            memberships: [],
            attachments: [],
            auditEvents:
            [
                .. actions.Select(action => new DataSubjectExportAuditEvent(
                    Guid.CreateVersion7(), (short)action, s_now.AddDays(-1), 1, other, f.Member.Value, other, $"{{\"objectId\":\"{file}\"}}")),
            ],
            acks: [],
            sessions: []);

        (Dictionary<string, string> entries, _) = await f.BuildAsync().ConfigureAwait(true);

        foreach (string text in entries.Values)
        {
            Assert.DoesNotContain(other.ToString(), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(file.ToString(), text, StringComparison.OrdinalIgnoreCase);
        }

        using JsonDocument audit = JsonDocument.Parse(entries["audit-events.json"]);
        Assert.Equal(
            actions.Select(static a => (int)a),
            audit.RootElement.EnumerateArray().Select(static row => row.GetProperty("action").GetInt32()));
    }

    [Fact]
    public async Task Export_TooLarge_FailsWithoutDelivering()
    {
        Fixture f = new();
        f.SeedMessages(500, recalled: false);

        _ = await Assert.ThrowsAsync<DataSubjectExportTooLargeException>(async () =>
        {
            using MemoryStream buffer = new();
            _ = await f.Builder.BuildAsync(f.Request, buffer, maxBytes: 100, CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Export_IncludesRecalledMessages()
    {
        Fixture f = new();
        f.SeedMessages(2, recalled: true);

        (Dictionary<string, string> entries, DataSubjectExportResult result) = await f.BuildAsync().ConfigureAwait(true);

        Assert.Equal(2, result.MessageCount);
        using JsonDocument doc = JsonDocument.Parse(entries["messages-0001.json"]);
        JsonElement first = doc.RootElement[0];
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("recalledAt").ValueKind);
    }

    [Fact]
    public async Task Export_Retry_OverwritesSameObjectId()
    {
        Fixture f = new();
        f.SeedMessages(1, recalled: false);
        InMemoryStoredObjectWriter writer = new();
        FakeTimeProvider time0 = new(s_now);
        DataSubjectJobRunner runner = new(
            f.Store,
            f.Store,
            f.Builder,
            new DataSubjectErasureRunner(f.Store, f.Store, f.Store, new NoopRealtime(), time0),
            writer,
            time0,
            new DataSubjectSettings(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        _ = await f.Store.InsertAsync(f.Request with { Status = DataSubjectRequestStatus.Queued, Attempts = 0 }, null).ConfigureAwait(true);

        // A crash after the PUT but before the completion write: the request is retried and reuses the same object id and key.
        f.Store.FailNext("complete-export", new IOException("crash"));
        _ = await runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(1, writer.PutCount);
        DataSubjectRequest afterCrash = (await f.Store.GetAsync(f.Organization, f.Request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Queued, afterCrash.Status);

        time0.Advance(TimeSpan.FromHours(1));
        _ = await runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest done = (await f.Store.GetAsync(f.Organization, f.Request.Id).ConfigureAwait(true))!;

        Assert.Equal(DataSubjectRequestStatus.Completed, done.Status);
        Assert.Equal(new StorageObjectId(f.Request.Id), done.ResultObjectId);
        _ = Assert.Single(f.Store.Objects, static o => o.Purpose == Nx.Contracts.Storage.StorageObjectPurpose.DataExport);
        Assert.Equal(2, writer.PutCount);
        Assert.Equal(1, writer.KeyCount);
    }

    private sealed class NoopRealtime : Nx.Abstractions.Realtime.ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, Nx.Contracts.Identity.Sessions.SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, Nx.Contracts.Identity.Sessions.SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Organization = OrganizationId.NewVersion7();
            this.Member = MemberId.NewVersion7();
            this.Store = new InMemoryDataSubjectStore();
            this.Builder = new DataSubjectExportBuilder(this.Store, new FakeTimeProvider(s_now));
            this.Request = new DataSubjectRequest
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.Export,
                SubjectMemberId = this.Member,
                Status = DataSubjectRequestStatus.Running,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
            Guid room = Guid.CreateVersion7();
            this.Store.SeedProfile(
                this.Organization,
                new DataSubjectExportProfile(this.Member.Value, "Canary Person", "canary@example.test", "0900000000", "bio", 1, 1, 2, 1990, 2, ["member"], s_now.AddDays(-30), s_now.AddDays(-1), null, null, null));
            this.Store.SeedSections(
                this.Organization,
                this.Member,
                memberships: [new DataSubjectExportMembership(room, 2, 1, s_now.AddDays(-20), 5, 0)],
                attachments: [new DataSubjectExportAttachment(Guid.CreateVersion7(), 4, "a.png", "image/png", 10, s_now.AddDays(-2), s_now.AddDays(-2))],
                auditEvents: [new DataSubjectExportAuditEvent(Guid.CreateVersion7(), 6, s_now.AddDays(-1), 1, this.Member.Value, this.Member.Value, this.Member.Value, "{\"kind\":1}")],
                acks: [new DataSubjectExportAck(1, s_now.AddDays(-25))],
                sessions: [new DataSubjectExportSession(Guid.CreateVersion7(), "Laptop", s_now.AddDays(-3), s_now.AddDays(-1), null, null)]);
        }

        public OrganizationId Organization { get; }

        public MemberId Member { get; }

        public InMemoryDataSubjectStore Store { get; }

        public DataSubjectExportBuilder Builder { get; }

        public DataSubjectRequest Request { get; }

        public void SeedMessages(int count, bool recalled)
        {
            Guid room = Guid.CreateVersion7();
            this.Store.SeedMessages(
                this.Organization,
                this.Member,
                Enumerable.Range(1, count).Select(i => new DataSubjectExportMessage(
                    Guid.CreateVersion7(),
                    room,
                    i,
                    s_now.AddSeconds(i),
                    null,
                    recalled ? s_now.AddDays(1) : null,
                    0,
                    null,
                    recalled ? null : "hello " + i,
                    null)));
        }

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
}
