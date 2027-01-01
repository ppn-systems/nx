// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using static Nx.Application.Identity.DataSubjects.ExportArchive;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Writes <c>group-sender-export-&lt;requestId&gt;.zip</c>: <c>manifest.json</c>, <c>messages-NNNN.json</c> and
/// <c>attachments.json</c>, <c>mentions.json</c> for the group messages one provider user authored on one channel account. Never writes file bytes.
/// </summary>
internal sealed class GroupSenderExportWriter
{
    private readonly IDataSubjectExportReader _reader;
    private readonly TimeProvider _timeProvider;

    internal GroupSenderExportWriter(IDataSubjectExportReader reader, TimeProvider timeProvider)
    {
        _reader = reader;
        _timeProvider = timeProvider;
    }

    internal async Task<DataSubjectExportResult> WriteAsync(DataSubjectRequest request, Stream destination, long maxBytes, CancellationToken ct)
    {
        if (request.SubjectChannelAccountId is not { } accountId || string.IsNullOrEmpty(request.SubjectProviderUserId))
        {
            throw new ArgumentException("A group-sender export needs a channel account and a provider user id.", nameof(request));
        }

        string providerId = request.SubjectProviderUserId;
        OrganizationId organization = request.OrganizationId;
        long messageCount;
        ExportArchive archive = new(destination, maxBytes);
        await using (archive.ConfigureAwait(false))
        {
            // Pass 1: messages.
            messageCount = await archive.WriteMessageFilesAsync(
                "messages",
                (CreatedAt: DateTimeOffset.MinValue, Id: Guid.Empty),
                after => _reader.ListGroupSenderMessagesAsync(organization, accountId, providerId, after.CreatedAt, after.Id, ReadBatch, ct),
                static m => (m.CreatedAt, m.MessageId),
                WriteMessage,
                ct).ConfigureAwait(false);

            // Pass 2: attachment metadata, one row per message that has one. A zip allows one open entry at a time, so the
            // messages are paged again instead of being held in memory.
            await archive.WritePagedAsync(
                "attachments.json",
                "attachments",
                (CreatedAt: DateTimeOffset.MinValue, Id: Guid.Empty),
                after => _reader.ListGroupSenderMessagesAsync(organization, accountId, providerId, after.CreatedAt, after.Id, ReadBatch, ct),
                static m => (m.CreatedAt, m.MessageId),
                static m => m.AttachmentObjectId is not null,
                WriteAttachment,
                ct).ConfigureAwait(false);

            // Pass 3: the outbound @mentions that address the subject: message id, position and offsets only, never text or other ids.
            await archive.WritePagedAsync(
                "mentions.json",
                "mentions",
                (MessageId: Guid.Empty, Ordinal: (short)-1),
                after => _reader.ListGroupMentionsAsync(organization, accountId, providerId, after.MessageId, after.Ordinal, ReadBatch, ct),
                static m => (m.MessageId, m.Ordinal),
                include: null,
                WriteMention,
                ct).ConfigureAwait(false);

            await archive.WriteManifestAsync(
                request.Id,
                w =>
                {
                    w.WriteString("channelAccountId", accountId.ToString("N", CultureInfo.InvariantCulture));
                    w.WriteString("providerUserId", providerId);
                },
                _timeProvider.GetUtcNow(),
                note: null,
                ct).ConfigureAwait(false);
        }

        CheckSize(destination, maxBytes);
        return new DataSubjectExportResult(messageCount, destination.Length);
    }

    private static void WriteAttachment(Utf8JsonWriter w, DataSubjectExportGroupMessage m)
    {
        w.WriteStartObject();
        w.WriteString("messageId", m.MessageId);
        WriteAttachmentFields(w, m);
        w.WriteEndObject();
    }

    private static void WriteMention(Utf8JsonWriter w, DataSubjectExportGroupMention m)
    {
        w.WriteStartObject();
        w.WriteString("messageId", m.MessageId);
        w.WriteString("conversationId", m.ConversationId);
        w.WriteNumber("seq", m.Seq);
        w.WriteNumber("ordinal", m.Ordinal);
        w.WriteNumber("offset", m.Offset);
        w.WriteNumber("length", m.Length);
        w.WriteEndObject();
    }

    private static void WriteAttachmentFields(Utf8JsonWriter w, DataSubjectExportGroupMessage m)
    {
        w.WriteString("objectId", m.AttachmentObjectId!.Value);
        w.WriteString("fileName", m.AttachmentFileName);
        w.WriteString("contentType", m.AttachmentContentType);
        w.WriteNumber("sizeBytes", m.AttachmentSizeBytes);
        WriteNullableDate(w, "attachmentRemovedByAdministratorAt", m.AttachmentRemovedAt);
    }

    private static void WriteMessage(Utf8JsonWriter w, DataSubjectExportGroupMessage m)
    {
        w.WriteStartObject();
        w.WriteString("messageId", m.MessageId);
        w.WriteString("conversationId", m.ConversationId);
        w.WriteNumber("seq", m.Seq);
        w.WriteString("createdAt", Iso(m.CreatedAt));
        WriteNullableDate(w, "recalledAt", m.RecalledAt);

        if (m.SenderDisplayName is { } name)
        {
            w.WriteString("senderDisplayName", name);
        }
        else
        {
            w.WriteNull("senderDisplayName");
        }

        w.WriteString("body", m.Body);
        if (m.PollOptions.Count > 0)
        {
            w.WriteStartArray("pollOptions");
            foreach (string option in m.PollOptions)
            {
                w.WriteStringValue(option);
            }

            w.WriteEndArray();
        }

        if (m.AttachmentObjectId is null)
        {
            w.WriteNull("attachment");
        }
        else
        {
            w.WriteStartObject("attachment");
            WriteAttachmentFields(w, m);
            w.WriteEndObject();
        }

        w.WriteEndObject();
    }
}
