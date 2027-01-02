// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using static Nx.Application.Identity.DataSubjects.ExportArchive;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Writes <c>customer-export-&lt;requestId&gt;.zip</c> for one customer contact and those merged into it: <c>contacts.json</c>,
/// <c>identities.json</c>, <c>conversations.json</c>, <c>messages-NNNN.json</c>, <c>internal-notes-NNNN.json</c>,
/// <c>attachments.json</c>, <c>tags.json</c>, <c>deals.json</c>, <c>follow-ups.json</c>, <c>friend-requests.json</c>,
/// <c>deal-steps.json</c>, <c>merges.json</c>, <c>requests.json</c> and <c>manifest.json</c>.
/// Members are never named: who wrote for the organization is "agent". Never writes file bytes.
/// </summary>
internal sealed class ContactExportWriter
{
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

        long messages;
        ExportArchive archive = new(destination, maxBytes, countsSingleFiles: true);
        await using (archive.ConfigureAwait(false))
        {
            await archive.WriteListAsync("contacts.json", "contacts", contacts, WriteContact, note: null, ct).ConfigureAwait(false);
            IReadOnlyList<DataSubjectExportContactIdentity> identities = await _reader
                .ListExportContactIdentitiesAsync(organization, contactIds, ct).ConfigureAwait(false);
            await archive.WriteListAsync("identities.json", "identities", identities, WriteIdentity, note: null, ct).ConfigureAwait(false);
            await archive.WriteListAsync("conversations.json", "conversations", conversations, WriteConversation, note: null, ct).ConfigureAwait(false);

            messages = await archive.WriteMessageFilesAsync(
                "messages",
                (Conversation: Guid.Empty, Seq: 0L),
                after => _reader.ListExportContactMessagesAsync(organization, conversationIds, internalNotes: false, after.Conversation, after.Seq, ReadBatch, ct),
                static m => (m.ConversationId, m.Seq),
                WriteMessage,
                ct).ConfigureAwait(false);
            _ = await archive.WriteMessageFilesAsync(
                "internal-notes",
                (Conversation: Guid.Empty, Seq: 0L),
                after => _reader.ListExportContactMessagesAsync(organization, conversationIds, internalNotes: true, after.Conversation, after.Seq, ReadBatch, ct),
                static m => (m.ConversationId, m.Seq),
                WriteMessage,
                ct).ConfigureAwait(false);

            await archive.WritePagedAsync(
                "attachments.json",
                "attachments",
                (Conversation: Guid.Empty, Seq: 0L),
                after => _reader.ListExportContactAttachmentsAsync(organization, conversationIds, after.Conversation, after.Seq, ReadBatch, ct),
                static a => (a.ConversationId, a.Seq),
                include: null,
                WriteAttachment,
                ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportContactTag> tags = await _reader
                .ListExportContactTagsAsync(organization, conversationIds, ct).ConfigureAwait(false);
            await archive.WriteListAsync("tags.json", "tags", tags, WriteTag, note: null, ct).ConfigureAwait(false);

            await archive.WritePagedAsync(
                "deals.json",
                "deals",
                Guid.Empty,
                after => _reader.ListExportContactDealsAsync(organization, contactIds, after, ReadBatch, ct),
                static d => d.DealId,
                include: null,
                WriteDeal,
                ct).ConfigureAwait(false);
            await archive.WritePagedAsync(
                "follow-ups.json",
                "follow-ups",
                Guid.Empty,
                after => _reader.ListExportContactFollowUpsAsync(organization, contactIds, after, ReadBatch, ct),
                static f => f.FollowUpId,
                include: null,
                WriteFollowUp,
                ct).ConfigureAwait(false);
            await archive.WritePagedAsync(
                "friend-requests.json",
                "friend-requests",
                (Conversation: Guid.Empty, Seq: 0L),
                after => _reader.ListExportContactFriendRequestsAsync(organization, conversationIds, after.Conversation, after.Seq, ReadBatch, ct),
                static f => (f.ConversationId, f.Seq),
                include: null,
                WriteFriendRequest,
                ct).ConfigureAwait(false);

            await archive.WritePagedAsync(
                "deal-steps.json",
                "deal-steps",
                (Deal: Guid.Empty, Step: Guid.Empty),
                after => _reader.ListExportContactDealStepsAsync(organization, contactIds, after.Deal, after.Step, ReadBatch, ct),
                static s => (s.DealId, s.StepId),
                include: null,
                WriteDealStep,
                ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportContactMerge> merges = await _reader
                .ListExportContactMergesAsync(organization, contactIds, ct).ConfigureAwait(false);
            await archive.WriteListAsync("merges.json", "merges", merges, WriteMerge, note: null, ct).ConfigureAwait(false);
            IReadOnlyList<DataSubjectExportContactRequest> requests = await _reader
                .ListExportContactRequestsAsync(organization, contactIds, request.Id, ct).ConfigureAwait(false);
            await archive.WriteListAsync("requests.json", "requests", requests, WriteRequest, note: null, ct).ConfigureAwait(false);

            await archive.WriteManifestAsync(
                request.Id,
                w => w.WriteString("contactId", contacts.Count > 0 ? contacts[0].ContactId : subject),
                _timeProvider.GetUtcNow(),
                LeftOutNote,
                ct).ConfigureAwait(false);
        }

        return messages;
    }

    private static void WriteContact(Utf8JsonWriter w, DataSubjectExportContact c)
    {
        w.WriteStartObject();
        w.WriteString("contactId", c.ContactId);
        WriteNullableGuid(w, "mergedInto", c.MergedIntoId);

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
        WriteNullableDate(w, "lastMessageAt", c.LastMessageAt);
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
        WriteNullableDate(w, "recalledAt", m.RecalledAt);
        w.WriteString("body", m.Body);
        w.WriteString("customerReaction", ((Reaction)m.CustomerReaction).ToString());
        w.WriteEndObject();
    }

    private static void WriteAttachment(Utf8JsonWriter w, DataSubjectExportContactAttachment a)
    {
        w.WriteStartObject();
        w.WriteString("messageId", a.MessageId);
        w.WriteString("conversationId", a.ConversationId);
        WriteNullableGuid(w, "objectId", a.ObjectId);

        w.WriteString("fileName", a.FileName);
        w.WriteString("contentType", a.ContentType);
        w.WriteNumber("sizeBytes", a.SizeBytes);
        WriteNullableDate(w, "attachmentRemovedByAdministratorAt", a.AttachmentRemovedAt);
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
        WriteNullableDate(w, "closedAt", d.ClosedAt);
        w.WriteEndObject();
    }

    private static void WriteFriendRequest(Utf8JsonWriter w, DataSubjectExportContactFriendRequest f)
    {
        w.WriteStartObject();
        w.WriteString("conversationId", f.ConversationId);
        w.WriteString("state", ((ChannelFriendInviteState)f.State).ToString());
        w.WriteString("requestedAt", Iso(f.RequestedAt));
        WriteNullableDate(w, "closedAt", f.ClosedAt);
        w.WriteEndObject();
    }

    private static void WriteDealStep(Utf8JsonWriter w, DataSubjectExportContactDealStep s)
    {
        w.WriteStartObject();
        w.WriteString("dealId", s.DealId);
        w.WriteString("step", s.Step);
        w.WriteString("changedAt", Iso(s.ChangedAt));
        w.WriteEndObject();
    }

    private static void WriteMerge(Utf8JsonWriter w, DataSubjectExportContactMerge m)
    {
        w.WriteStartObject();
        w.WriteString("contactId", m.SurvivorContactId);
        w.WriteString("mergedContactId", m.MergedContactId);
        w.WriteString("mergedAt", Iso(m.MergedAt));
        w.WriteEndObject();
    }

    private static void WriteRequest(Utf8JsonWriter w, DataSubjectExportContactRequest r)
    {
        w.WriteStartObject();
        w.WriteString("kind", ((DataSubjectRequestKind)r.Kind).ToString());
        w.WriteString("state", ((DataSubjectRequestStatus)r.Status).ToString());
        w.WriteString("requestedAt", Iso(r.RequestedAt));
        WriteNullableDate(w, "completedAt", r.CompletedAt);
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
        WriteNullableDate(w, "remindedAt", f.RemindedAt);
        WriteNullableDate(w, "doneAt", f.DoneAt);
        WriteNullableDate(w, "cancelledAt", f.CancelledAt);
        w.WriteEndObject();
    }
}
