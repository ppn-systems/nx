// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

// The names and the order of the entries and of the manifest are what people receive.
public sealed class DataSubjectExportLayoutTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MemberExport_HasTheseEntriesAndSections_InThisOrder()
    {
        (string[] entries, string[] manifest) = await BuildAsync(
            Request(DataSubjectRequestKind.Export) with { SubjectMemberId = MemberId.NewVersion7() }).ConfigureAwait(true);

        Assert.Equal(
            [
                "profile.json", "memberships.json", "messages-0001.json", "attachments.json", "audit-events.json",
                "privacy-acknowledgements.json", "sessions.json", "quick-replies.json", "deal-pipelines.json",
                "answered-waits.json", "reply-counts.json", "announcements.json", "announcement-confirmations.json",
                "poll-votes.json", "polls.json", "board-items.json", "friend-requests.json", "channel-poll-actions.json",
                "conversation-labels.json", "reactions.json", "manifest.json",
            ],
            entries);
        Assert.Equal(
            [
                "schemaVersion", "requestId", "memberId", "generatedAt", "note", "sections",
                "profile: count,complete", "memberships: count,complete", "messages: count,files,complete",
                "attachments: count,complete", "auditEvents: count,complete", "privacyAcknowledgements: count,complete",
                "sessions: count,complete", "quickReplies: count,complete", "dealPipelines: count,complete",
                "answeredWaits: count,complete", "replyCounts: count,complete", "announcements: count,complete",
                "announcementConfirmations: count,complete", "pollVotes: count,complete,note", "polls: count,complete",
                "boardItems: count,complete", "friendRequests: count,complete", "channelPollActions: count,complete",
                "conversationLabels: count,complete", "reactions: count,complete",
            ],
            manifest);
    }

    [Fact]
    public async Task ContactExport_HasTheseEntriesAndSections_InThisOrder()
    {
        (string[] entries, string[] manifest) = await BuildAsync(
            Request(DataSubjectRequestKind.ContactExport) with { SubjectContactId = Guid.CreateVersion7() }).ConfigureAwait(true);

        Assert.Equal(
            [
                "contacts.json", "identities.json", "conversations.json", "messages-0001.json", "internal-notes-0001.json",
                "attachments.json", "tags.json", "deals.json", "follow-ups.json", "friend-requests.json", "manifest.json",
            ],
            entries);
        Assert.Equal(
            [
                "schemaVersion", "requestId", "contactId", "generatedAt", "note", "sections",
                "contacts: count,files,complete", "identities: count,files,complete", "conversations: count,files,complete",
                "messages: count,files,complete", "internal-notes: count,files,complete", "attachments: count,files,complete",
                "tags: count,files,complete", "deals: count,files,complete", "follow-ups: count,files,complete",
                "friend-requests: count,files,complete",
            ],
            manifest);
    }

    [Fact]
    public async Task GroupSenderExport_HasTheseEntriesAndSections_InThisOrder()
    {
        (string[] entries, string[] manifest) = await BuildAsync(
            Request(DataSubjectRequestKind.GroupSenderExport) with
            {
                SubjectChannelAccountId = Guid.CreateVersion7(),
                SubjectProviderUserId = "90123456789",
            }).ConfigureAwait(true);

        Assert.Equal(["messages-0001.json", "attachments.json", "mentions.json", "manifest.json"], entries);
        Assert.Equal(
            [
                "schemaVersion", "requestId", "channelAccountId", "providerUserId", "generatedAt", "sections",
                "messages: count,files,complete", "attachments: count,complete", "mentions: count,complete",
            ],
            manifest);
    }

    private static DataSubjectRequest Request(DataSubjectRequestKind kind)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            Kind = kind,
            Status = DataSubjectRequestStatus.Running,
            RequestedBy = MemberId.NewVersion7(),
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };

    // The manifest is given as its property names, and under "sections" each section with the names of its fields.
    private static async Task<(string[] Entries, string[] Manifest)> BuildAsync(DataSubjectRequest request)
    {
        DataSubjectExportBuilder builder = new(new InMemoryDataSubjectStore(), new FakeTimeProvider(s_now));
        using MemoryStream buffer = new();
        _ = await builder.BuildAsync(request, buffer, DataSubjectPolicy.DefaultExportMaxBytes, CancellationToken.None).ConfigureAwait(true);

        buffer.Position = 0;
        using ZipArchive zip = new(buffer, ZipArchiveMode.Read);
        Stream stream = await zip.GetEntry("manifest.json")!.OpenAsync().ConfigureAwait(true);
        await using (stream.ConfigureAwait(true))
        {
            using JsonDocument manifest = await JsonDocument.ParseAsync(stream).ConfigureAwait(true);
            string[] layout =
            [
                .. manifest.RootElement.EnumerateObject().Select(static p => p.Name),
                .. manifest.RootElement.GetProperty("sections").EnumerateObject().Select(
                    static s => s.Name + ": " + string.Join(',', s.Value.EnumerateObject().Select(static f => f.Name))),
            ];
            return ([.. zip.Entries.Select(static e => e.FullName)], layout);
        }
    }
}
