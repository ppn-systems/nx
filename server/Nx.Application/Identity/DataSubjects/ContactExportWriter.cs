// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Writes <c>customer-export-&lt;requestId&gt;.zip</c> for one customer contact and those merged into it: <c>contacts.json</c>,
/// <c>identities.json</c>, <c>conversations.json</c>, <c>messages-NNNN.json</c>, <c>internal-notes-NNNN.json</c>,
/// <c>attachments.json</c>, <c>tags.json</c>, <c>deals.json</c>, <c>follow-ups.json</c>, <c>friend-requests.json</c> and
/// <c>manifest.json</c>.
/// Members are never named: who wrote for the organization is "agent". Never writes file bytes.
/// </summary>
internal sealed class ContactExportWriter
{
    private const int ReadBatch = 2000;

    // How often a file is made again because a merge changed the customer meanwhile, before the request is tried later.
    private const int MaxBuilds = 3;

    // Said in every export, so that the file is not read as everything that was ever written about the customer.
    private const string LeftOutNote =
        "Messages of group conversations are not included. Members of the organization are not named: \"agent\" stands for any of them. "
        + "A recalled message is marked and keeps the text the server still holds. Files are listed, not included.";

    private readonly IDataSubjectExportReader _reader;
    private readonly TimeProvider _timeProvider;

    internal ContactExportWriter(IDataSubjectExportReader reader, TimeProvider timeProvider)
    {
        _reader = reader;
        _timeProvider = timeProvider;
    }

    internal async Task<DataSubjectExportResult> WriteAsync(DataSubjectRequest request, Stream destination, long maxBytes, CancellationToken ct)
    {
        if (request.SubjectContactId is not { } subject)
        {
            throw new ArgumentException("A contact export needs a subject contact.", nameof(request));
        }

        OrganizationId organization = request.OrganizationId;
        IReadOnlyList<DataSubjectExportContact> contacts = await _reader.ListExportContactsAsync(organization, subject, ct).ConfigureAwait(false);
        for (int build = 1; ; build++)
        {
            long messages = await this.BuildAsync(request, subject, contacts, destination, maxBytes, ct).ConfigureAwait(false);

            // A merge moves conversations, deals and follow-ups to another contact. One that happened during the build can
            // leave the file without them, so the file is thrown away and made again.
            IReadOnlyList<DataSubjectExportContact> now = await _reader.ListExportContactsAsync(organization, subject, ct).ConfigureAwait(false);
            if (IsSameCustomer(contacts, now))
            {
                CheckSize(destination, maxBytes);
                return new DataSubjectExportResult(messages, destination.Length);
            }

            if (build == MaxBuilds)
            {
                throw new DataSubjectTransientException(DataSubjectFailureCode.Unknown);
            }

            contacts = now;
            destination.SetLength(0);
            destination.Position = 0;
        }
    }

    private static bool IsSameCustomer(IReadOnlyList<DataSubjectExportContact> before, IReadOnlyList<DataSubjectExportContact> after)
        => before.Select(static c => (c.ContactId, c.MergedIntoId)).Order().SequenceEqual(after.Select(static c => (c.ContactId, c.MergedIntoId)).Order());

    private async Task<long> BuildAsync(
        DataSubjectRequest request,
        Guid subject,
        IReadOnlyList<DataSubjectExportContact> contacts,
        Stream destination,
        long maxBytes,
        CancellationToken ct)
    {
        OrganizationId organization = request.OrganizationId;
        Guid[] contactIds = new Guid[contacts.Count];
        for (int i = 0; i < contacts.Count; i++)
        {
            contactIds[i] = contacts[i].ContactId;
        }

        IReadOnlyList<DataSubjectExportContactConversation> conversations = await _reader
            .ListExportContactConversationsAsync(organization, contactIds, ct).ConfigureAwait(false);
        Guid[] conversationIds = new Guid[conversations.Count];
        for (int i = 0; i < conversations.Count; i++)
        {
            conversationIds[i] = conversations[i].ConversationId;
        }

        List<(string Name, long Count, int Files)> sections = [];
        long messages;
        ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
        await using (zip.ConfigureAwait(false))
        {
            await WriteListAsync(zip, "contacts", contacts, WriteContact, sections, ct).ConfigureAwait(false);
            IReadOnlyList<DataSubjectExportContactIdentity> identities = await _reader
                .ListExportContactIdentitiesAsync(organization, contactIds, ct).ConfigureAwait(false);
            await WriteListAsync(zip, "identities", identities, WriteIdentity, sections, ct).ConfigureAwait(false);
            await WriteListAsync(zip, "conversations", conversations, WriteConversation, sections, ct).ConfigureAwait(false);
            CheckSize(destination, maxBytes);

            messages = await this.WriteMessagesAsync(zip, "messages", organization, conversationIds, internalNotes: false, destination, maxBytes, sections, ct).ConfigureAwait(false);
            _ = await this.WriteMessagesAsync(zip, "internal-notes", organization, conversationIds, internalNotes: true, destination, maxBytes, sections, ct).ConfigureAwait(false);

            await WritePagedAsync(
                zip,
                "attachments",
                (Conversation: Guid.Empty, Seq: 0L),
                after => _reader.ListExportContactAttachmentsAsync(organization, conversationIds, after.Conversation, after.Seq, ReadBatch, ct),
                static a => (a.ConversationId, a.Seq),
                WriteAttachment,
                destination,
                maxBytes,
                sections,
                ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportContactTag> tags = await _reader
                .ListExportContactTagsAsync(organization, conversationIds, ct).ConfigureAwait(false);
            await WriteListAsync(zip, "tags", tags, WriteTag, sections, ct).ConfigureAwait(false);

            await WritePagedAsync(
                zip,
                "deals",
                Guid.Empty,
                after => _reader.ListExportContactDealsAsync(organization, contactIds, after, ReadBatch, ct),
                static d => d.DealId,
                WriteDeal,
                destination,
                maxBytes,
                sections,
                ct).ConfigureAwait(false);
            await WritePagedAsync(
                zip,
                "follow-ups",
                Guid.Empty,
                after => _reader.ListExportContactFollowUpsAsync(organization, contactIds, after, ReadBatch, ct),
                static f => f.FollowUpId,
                WriteFollowUp,
                destination,
                maxBytes,
                sections,
                ct).ConfigureAwait(false);
            await WritePagedAsync(
                zip,
                "friend-requests",
                (Conversation: Guid.Empty, Seq: 0L),
                after => _reader.ListExportContactFriendRequestsAsync(organization, conversationIds, after.Conversation, after.Seq, ReadBatch, ct),
                static f => (f.ConversationId, f.Seq),
                WriteFriendRequest,
                destination,
                maxBytes,
                sections,
                ct).ConfigureAwait(false);

            DateTimeOffset generatedAt = _timeProvider.GetUtcNow();
            await WriteEntryAsync(
                zip,
                "manifest.json",
                w =>
                {
                    w.WriteStartObject();
                    w.WriteNumber("schemaVersion", 1);
                    w.WriteString("requestId", request.Id.ToString("N", CultureInfo.InvariantCulture));
                    w.WriteString("contactId", contacts.Count > 0 ? contacts[0].ContactId : subject);
                    w.WriteString("generatedAt", Iso(generatedAt));
                    w.WriteString("note", LeftOutNote);
                    w.WriteStartObject("sections");
                    foreach ((string name, long count, int files) in sections)
                    {
                        w.WriteStartObject(name);
                        w.WriteNumber("count", count);
                        w.WriteNumber("files", files);
                        w.WriteBoolean("complete", true);
                        w.WriteEndObject();
                    }

                    w.WriteEndObject();
                    w.WriteEndObject();
                },
                ct).ConfigureAwait(false);
        }

        return messages;
    }

    // Messages and notes: keyset pages, files of at most MessagesPerFile objects.
    private async Task<long> WriteMessagesAsync(
        ZipArchive zip,
        string name,
        OrganizationId organization,
        Guid[] conversationIds,
        bool internalNotes,
        Stream destination,
        long maxBytes,
        List<(string Name, long Count, int Files)> sections,
        CancellationToken ct)
    {
        Guid afterConversation = Guid.Empty;
        long afterSeq = 0;
        long count = 0;
        int files = 0;
        List<DataSubjectExportContactMessage> file = [];
        while (true)
        {
            IReadOnlyList<DataSubjectExportContactMessage> batch = await _reader
                .ListExportContactMessagesAsync(organization, conversationIds, internalNotes, afterConversation, afterSeq, ReadBatch, ct)
                .ConfigureAwait(false);
            bool last = batch.Count < ReadBatch;
            for (int i = 0; i < batch.Count; i++)
            {
                file.Add(batch[i]);
                if (file.Count == DataSubjectExportBuilder.MessagesPerFile)
                {
                    await WriteFileAsync().ConfigureAwait(false);
                }
            }

            if (last)
            {
                break;
            }

            afterConversation = batch[^1].ConversationId;
            afterSeq = batch[^1].Seq;
            ct.ThrowIfCancellationRequested();
        }

        if (file.Count > 0 || files == 0)
        {
            await WriteFileAsync().ConfigureAwait(false);
        }

        sections.Add((name, count, files));
        return count;

        async Task WriteFileAsync()
        {
            files++;
            count += file.Count;
            string entry = string.Create(CultureInfo.InvariantCulture, $"{name}-{files:D4}.json");
            await WriteEntryAsync(zip, entry, w => WriteArray(w, file, WriteMessage), ct).ConfigureAwait(false);
            file.Clear();
            CheckSize(destination, maxBytes);
        }
    }

    private static async Task WriteListAsync<T>(
        ZipArchive zip,
        string name,
        IReadOnlyList<T> rows,
        Action<Utf8JsonWriter, T> write,
        List<(string Name, long Count, int Files)> sections,
        CancellationToken ct)
    {
        await WriteEntryAsync(zip, name + ".json", w => WriteArray(w, rows, write), ct).ConfigureAwait(false);
        sections.Add((name, rows.Count, 1));
    }

    // One entry written page by page, so that no more than a page is held.
    private static async Task WritePagedAsync<T, TCursor>(
        ZipArchive zip,
        string name,
        TCursor start,
        Func<TCursor, Task<IReadOnlyList<T>>> read,
        Func<T, TCursor> cursor,
        Action<Utf8JsonWriter, T> write,
        Stream destination,
        long maxBytes,
        List<(string Name, long Count, int Files)> sections,
        CancellationToken ct)
    {
        long count = 0;
        ZipArchiveEntry entry = zip.CreateEntry(name + ".json", CompressionLevel.Optimal);
        Stream stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            Utf8JsonWriter writer = new(stream);
            await using (writer.ConfigureAwait(false))
            {
                writer.WriteStartArray();
                TCursor after = start;
                while (true)
                {
                    IReadOnlyList<T> batch = await read(after).ConfigureAwait(false);
                    for (int i = 0; i < batch.Count; i++)
                    {
                        write(writer, batch[i]);
                    }

                    count += batch.Count;
                    await writer.FlushAsync(ct).ConfigureAwait(false);
                    CheckSize(destination, maxBytes);
                    if (batch.Count < ReadBatch)
                    {
                        break;
                    }

                    after = cursor(batch[^1]);
                    ct.ThrowIfCancellationRequested();
                }

                writer.WriteEndArray();
                await writer.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        sections.Add((name, count, 1));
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

    private static void WriteArray<T>(Utf8JsonWriter w, IReadOnlyList<T> rows, Action<Utf8JsonWriter, T> write)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            write(w, rows[i]);
        }

        w.WriteEndArray();
    }

    private static void CheckSize(Stream destination, long maxBytes)
    {
        if (destination.CanSeek && destination.Length > maxBytes)
        {
            throw new DataSubjectExportTooLargeException();
        }
    }

    private static string Iso(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    private static void WriteDate(Utf8JsonWriter w, string name, DateTimeOffset? value)
    {
        if (value is { } date)
        {
            w.WriteString(name, Iso(date));
        }
        else
        {
            w.WriteNull(name);
        }
    }

    private static void WriteContact(Utf8JsonWriter w, DataSubjectExportContact c)
    {
        w.WriteStartObject();
        w.WriteString("contactId", c.ContactId);
        if (c.MergedIntoId is { } merged)
        {
            w.WriteString("mergedInto", merged);
        }
        else
        {
            w.WriteNull("mergedInto");
        }

        w.WriteString("name", c.DisplayName);
        w.WriteString("nameGivenByOrganization", c.NameGivenByOrganization);
        w.WriteString("nameFromChannel", c.NameFromChannel);
        w.WriteString("phone", c.Phone);
        w.WriteString("phoneSource", c.PhoneSource switch { 1 => "customer-message", 2 => "agent", _ => "none" });
        w.WriteBoolean("hasPicture", c.HasPicture);
        w.WriteNumber("birthDay", c.BirthDay);
        w.WriteNumber("birthMonth", c.BirthMonth);
        w.WriteNumber("birthYear", c.BirthYear);
        w.WriteString("email", c.Email);
        w.WriteNumber("gender", c.Gender);
        w.WriteString("createdAt", Iso(c.CreatedAt));
        w.WriteString("updatedAt", Iso(c.UpdatedAt));
        w.WriteEndObject();
    }

    private static void WriteIdentity(Utf8JsonWriter w, DataSubjectExportContactIdentity i)
    {
        w.WriteStartObject();
        w.WriteString("contactId", i.ContactId);
        w.WriteString("channel", ((ChannelKind)i.ChannelKind).ToString());
        w.WriteString("channelUserId", i.ProviderUserId);
        w.WriteString("name", i.DisplayName);
        w.WriteString("pictureAddress", i.AvatarUrl);
        w.WriteString("createdAt", Iso(i.CreatedAt));
        w.WriteEndObject();
    }

    private static void WriteConversation(Utf8JsonWriter w, DataSubjectExportContactConversation c)
    {
        w.WriteStartObject();
        w.WriteString("conversationId", c.ConversationId);
        w.WriteString("contactId", c.ContactId);
        w.WriteString("channel", ((ChannelKind)c.ChannelKind).ToString());
        w.WriteString("startedAt", Iso(c.StartedAt));
        WriteDate(w, "lastMessageAt", c.LastMessageAt);
        w.WriteEndObject();
    }

    private static void WriteMessage(Utf8JsonWriter w, DataSubjectExportContactMessage m)
    {
        w.WriteStartObject();
        w.WriteString("messageId", m.MessageId);
        w.WriteString("conversationId", m.ConversationId);
        w.WriteNumber("seq", m.Seq);
        MessageDirection direction = (MessageDirection)m.Direction;
        w.WriteString("direction", direction.ToString());
        w.WriteString("from", direction == MessageDirection.Inbound ? "customer" : "agent");
        w.WriteString("createdAt", Iso(m.CreatedAt));
        WriteDate(w, "recalledAt", m.RecalledAt);
        w.WriteString("body", m.Body);
        w.WriteString("customerReaction", ((Reaction)m.CustomerReaction).ToString());
        w.WriteEndObject();
    }

    private static void WriteAttachment(Utf8JsonWriter w, DataSubjectExportContactAttachment a)
    {
        w.WriteStartObject();
        w.WriteString("messageId", a.MessageId);
        w.WriteString("conversationId", a.ConversationId);
        if (a.ObjectId is { } id)
        {
            w.WriteString("objectId", id);
        }
        else
        {
            w.WriteNull("objectId");
        }

        w.WriteString("fileName", a.FileName);
        w.WriteString("contentType", a.ContentType);
        w.WriteNumber("sizeBytes", a.SizeBytes);
        WriteDate(w, "attachmentRemovedByAdministratorAt", a.AttachmentRemovedAt);
        w.WriteEndObject();
    }

    private static void WriteTag(Utf8JsonWriter w, DataSubjectExportContactTag t)
    {
        w.WriteStartObject();
        w.WriteString("conversationId", t.ConversationId);
        w.WriteString("name", t.Name);
        w.WriteString("addedAt", Iso(t.AddedAt));
        w.WriteEndObject();
    }

    private static void WriteDeal(Utf8JsonWriter w, DataSubjectExportContactDeal d)
    {
        w.WriteStartObject();
        w.WriteString("dealId", d.DealId);
        w.WriteString("contactId", d.ContactId);
        w.WriteString("step", d.Step);
        if (d.ChannelKind == 0)
        {
            w.WriteNull("channel");
        }
        else
        {
            w.WriteString("channel", ((ChannelKind)d.ChannelKind).ToString());
        }

        w.WriteString("need", d.Need);
        if (d.Amount is { } amount)
        {
            w.WriteNumber("amount", amount);
        }
        else
        {
            w.WriteNull("amount");
        }

        w.WriteString("outcome", ((DealOutcome)d.Outcome).ToString());
        w.WriteString("lostReason", ((DealLostReason)d.LostReason).ToString());
        w.WriteString("openedAt", Iso(d.OpenedAt));
        w.WriteString("changedAt", Iso(d.ChangedAt));
        WriteDate(w, "closedAt", d.ClosedAt);
        w.WriteEndObject();
    }

    private static void WriteFriendRequest(Utf8JsonWriter w, DataSubjectExportContactFriendRequest f)
    {
        w.WriteStartObject();
        w.WriteString("conversationId", f.ConversationId);
        w.WriteString("state", ((ChannelFriendInviteState)f.State).ToString());
        w.WriteString("requestedAt", Iso(f.RequestedAt));
        WriteDate(w, "closedAt", f.ClosedAt);
        w.WriteEndObject();
    }

    private static void WriteFollowUp(Utf8JsonWriter w, DataSubjectExportContactFollowUp f)
    {
        w.WriteStartObject();
        w.WriteString("followUpId", f.FollowUpId);
        w.WriteString("contactId", f.ContactId);
        w.WriteString("conversationId", f.ConversationId);
        w.WriteString("kind", ((FollowUpKind)f.Kind).ToString());
        w.WriteString("note", f.Note);
        w.WriteString("dueAt", Iso(f.DueAt));
        w.WriteString("createdAt", Iso(f.CreatedAt));
        WriteDate(w, "remindedAt", f.RemindedAt);
        WriteDate(w, "doneAt", f.DoneAt);
        WriteDate(w, "cancelledAt", f.CancelledAt);
        w.WriteEndObject();
    }
}
