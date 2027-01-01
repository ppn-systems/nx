// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Writes <c>group-sender-export-&lt;requestId&gt;.zip</c>: <c>manifest.json</c>, <c>messages-NNNN.json</c> and
/// <c>attachments.json</c>, <c>mentions.json</c> for the group messages one provider user authored on one channel account. Never writes file bytes.
/// </summary>
internal sealed class GroupSenderExportWriter
{
    private const int ReadBatch = 2000;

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
        Nx.Domain.Identifiers.OrganizationId organization = request.OrganizationId;
        long messageCount = 0;
        int messageFiles = 0;
        long attachmentCount = 0;
        long mentionCount = 0;

        ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
        await using (zip.ConfigureAwait(false))
        {
            // Pass 1: messages, files of at most MessagesPerFile objects (keyset paging).
            MessageCursor cursor = new(_reader, organization, accountId, providerId);
            while (await cursor.HasNextAsync(ct).ConfigureAwait(false))
            {
                messageFiles++;
                string name = string.Create(CultureInfo.InvariantCulture, $"messages-{messageFiles:D4}.json");
                messageCount += await WriteMessageFileAsync(zip, name, cursor, ct).ConfigureAwait(false);
                CheckSize(destination, maxBytes);
            }

            if (messageFiles == 0)
            {
                messageFiles = 1;
                await WriteEntryAsync(zip, "messages-0001.json", static w => { w.WriteStartArray(); w.WriteEndArray(); }, ct).ConfigureAwait(false);
            }

            // Pass 2: attachment metadata, one row per message that has one. A zip allows one open entry at a time, so the
            // messages are paged again instead of being held in memory.
            ZipArchiveEntry attachmentsEntry = zip.CreateEntry("attachments.json", CompressionLevel.Optimal);
            Stream attachmentsStream = await attachmentsEntry.OpenAsync(ct).ConfigureAwait(false);
            await using (attachmentsStream.ConfigureAwait(false))
            {
                Utf8JsonWriter attachments = new(attachmentsStream);
                await using (attachments.ConfigureAwait(false))
                {
                    attachments.WriteStartArray();
                    DateTimeOffset afterCreatedAt = DateTimeOffset.MinValue;
                    Guid afterId = Guid.Empty;
                    while (true)
                    {
                        IReadOnlyList<DataSubjectExportGroupMessage> batch = await _reader
                            .ListGroupSenderMessagesAsync(organization, accountId, providerId, afterCreatedAt, afterId, ReadBatch, ct)
                            .ConfigureAwait(false);
                        for (int i = 0; i < batch.Count; i++)
                        {
                            if (batch[i].AttachmentObjectId is not null)
                            {
                                attachmentCount++;
                                attachments.WriteStartObject();
                                attachments.WriteString("messageId", batch[i].MessageId);
                                WriteAttachmentFields(attachments, batch[i]);
                                attachments.WriteEndObject();
                            }
                        }

                        if (batch.Count < ReadBatch)
                        {
                            break;
                        }

                        afterCreatedAt = batch[^1].CreatedAt;
                        afterId = batch[^1].MessageId;
                        ct.ThrowIfCancellationRequested();
                    }

                    attachments.WriteEndArray();
                    await attachments.FlushAsync(ct).ConfigureAwait(false);
                }
            }

            CheckSize(destination, maxBytes);

            // Pass 3: the outbound @mentions that address the subject: message id, position and offsets only, never text or other ids.
            ZipArchiveEntry mentionsEntry = zip.CreateEntry("mentions.json", CompressionLevel.Optimal);
            Stream mentionsStream = await mentionsEntry.OpenAsync(ct).ConfigureAwait(false);
            await using (mentionsStream.ConfigureAwait(false))
            {
                Utf8JsonWriter mentions = new(mentionsStream);
                await using (mentions.ConfigureAwait(false))
                {
                    mentions.WriteStartArray();
                    Guid afterMessageId = Guid.Empty;
                    short afterOrdinal = -1;
                    while (true)
                    {
                        IReadOnlyList<DataSubjectExportGroupMention> batch = await _reader
                            .ListGroupMentionsAsync(organization, accountId, providerId, afterMessageId, afterOrdinal, ReadBatch, ct)
                            .ConfigureAwait(false);
                        for (int i = 0; i < batch.Count; i++)
                        {
                            mentionCount++;
                            mentions.WriteStartObject();
                            mentions.WriteString("messageId", batch[i].MessageId);
                            mentions.WriteString("conversationId", batch[i].ConversationId);
                            mentions.WriteNumber("seq", batch[i].Seq);
                            mentions.WriteNumber("ordinal", batch[i].Ordinal);
                            mentions.WriteNumber("offset", batch[i].Offset);
                            mentions.WriteNumber("length", batch[i].Length);
                            mentions.WriteEndObject();
                        }

                        if (batch.Count < ReadBatch)
                        {
                            break;
                        }

                        afterMessageId = batch[^1].MessageId;
                        afterOrdinal = batch[^1].Ordinal;
                        ct.ThrowIfCancellationRequested();
                    }

                    mentions.WriteEndArray();
                    await mentions.FlushAsync(ct).ConfigureAwait(false);
                }
            }

            CheckSize(destination, maxBytes);

            DateTimeOffset generatedAt = _timeProvider.GetUtcNow();
            int fileCount = messageFiles;
            long totalMessages = messageCount;
            long totalAttachments = attachmentCount;
            long totalMentions = mentionCount;
            await WriteEntryAsync(
                zip,
                "manifest.json",
                w =>
                {
                    w.WriteStartObject();
                    w.WriteNumber("schemaVersion", 1);
                    w.WriteString("requestId", request.Id.ToString("N", CultureInfo.InvariantCulture));
                    w.WriteString("channelAccountId", accountId.ToString("N", CultureInfo.InvariantCulture));
                    w.WriteString("providerUserId", providerId);
                    w.WriteString("generatedAt", Iso(generatedAt));
                    w.WriteStartObject("sections");
                    w.WriteStartObject("messages");
                    w.WriteNumber("count", totalMessages);
                    w.WriteNumber("files", fileCount);
                    w.WriteBoolean("complete", true);
                    w.WriteEndObject();
                    w.WriteStartObject("attachments");
                    w.WriteNumber("count", totalAttachments);
                    w.WriteBoolean("complete", true);
                    w.WriteEndObject();
                    w.WriteStartObject("mentions");
                    w.WriteNumber("count", totalMentions);
                    w.WriteBoolean("complete", true);
                    w.WriteEndObject();
                    w.WriteEndObject();
                    w.WriteEndObject();
                },
                ct).ConfigureAwait(false);
        }

        CheckSize(destination, maxBytes);
        return new DataSubjectExportResult(messageCount, destination.Length);
    }

    private static string Iso(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    private sealed class MessageCursor(IDataSubjectExportReader reader, Nx.Domain.Identifiers.OrganizationId organization, Guid accountId, string providerId)
    {
        private IReadOnlyList<DataSubjectExportGroupMessage> _batch = [];
        private int _index;
        private bool _loaded;
        private bool _exhausted;
        private DateTimeOffset _afterCreatedAt = DateTimeOffset.MinValue;
        private Guid _afterId = Guid.Empty;

        internal async Task<bool> HasNextAsync(CancellationToken ct)
        {
            if (_index < _batch.Count)
            {
                return true;
            }

            if (_exhausted)
            {
                return false;
            }

            if (_loaded)
            {
                if (_batch.Count < ReadBatch)
                {
                    _exhausted = true;
                    return false;
                }

                _afterCreatedAt = _batch[^1].CreatedAt;
                _afterId = _batch[^1].MessageId;
                ct.ThrowIfCancellationRequested();
            }

            _batch = await reader
                .ListGroupSenderMessagesAsync(organization, accountId, providerId, _afterCreatedAt, _afterId, ReadBatch, ct)
                .ConfigureAwait(false);
            _index = 0;
            _loaded = true;
            if (_batch.Count == 0)
            {
                _exhausted = true;
                return false;
            }

            return true;
        }

        internal DataSubjectExportGroupMessage Take() => _batch[_index++];
    }

    private static async Task<int> WriteMessageFileAsync(ZipArchive zip, string name, MessageCursor cursor, CancellationToken ct)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        Stream entryStream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (entryStream.ConfigureAwait(false))
        {
            Utf8JsonWriter writer = new(entryStream);
            await using (writer.ConfigureAwait(false))
            {
                writer.WriteStartArray();
                int inFile = 0;
                while (inFile < DataSubjectExportBuilder.MessagesPerFile && await cursor.HasNextAsync(ct).ConfigureAwait(false))
                {
                    WriteMessage(writer, cursor.Take());
                    inFile++;
                }

                writer.WriteEndArray();
                await writer.FlushAsync(ct).ConfigureAwait(false);
                return inFile;
            }
        }
    }

    private static void CheckSize(Stream destination, long maxBytes)
    {
        if (destination.CanSeek && destination.Length > maxBytes)
        {
            throw new DataSubjectExportTooLargeException();
        }
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, Action<Utf8JsonWriter> write, CancellationToken ct)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        Stream stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            Utf8JsonWriter writer = new(stream);
            await using (writer.ConfigureAwait(false))
            {
                write(writer);
                await writer.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private static void WriteAttachmentFields(Utf8JsonWriter w, DataSubjectExportGroupMessage m)
    {
        w.WriteString("objectId", m.AttachmentObjectId!.Value);
        w.WriteString("fileName", m.AttachmentFileName);
        w.WriteString("contentType", m.AttachmentContentType);
        w.WriteNumber("sizeBytes", m.AttachmentSizeBytes);
        if (m.AttachmentRemovedAt is { } removed)
        {
            w.WriteString("attachmentRemovedByAdministratorAt", Iso(removed));
        }
        else
        {
            w.WriteNull("attachmentRemovedByAdministratorAt");
        }
    }

    private static void WriteMessage(Utf8JsonWriter w, DataSubjectExportGroupMessage m)
    {
        w.WriteStartObject();
        w.WriteString("messageId", m.MessageId);
        w.WriteString("conversationId", m.ConversationId);
        w.WriteNumber("seq", m.Seq);
        w.WriteString("createdAt", Iso(m.CreatedAt));
        if (m.RecalledAt is { } recalled)
        {
            w.WriteString("recalledAt", Iso(recalled));
        }
        else
        {
            w.WriteNull("recalledAt");
        }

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
