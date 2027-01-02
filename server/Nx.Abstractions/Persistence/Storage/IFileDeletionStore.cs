// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Abstractions.Persistence.Storage;

/// <summary>What a file is to a request to delete it.</summary>
public enum FileDeletionState
{
    /// <summary>No such file of the organization, or it is already gone.</summary>
    NotFound = 0,

    /// <summary>
    /// A file that may not be deleted: not one of a message, held by a room and a customer conversation both, or held by a
    /// quick reply.
    /// </summary>
    NotAllowed = 1,

    /// <summary>A committed file of a message that can still be seen.</summary>
    Deletable = 2,
}

/// <summary>
/// A message that holds a file. <paramref name="SenderId"/> is empty when no member sent it: a customer, a member of a
/// customer group, or somebody who wrote from the platform's own app.
/// </summary>
public sealed record FileHolder(Guid SenderId, bool SenderIsErased);

/// <summary>
/// A file asked to be deleted. <paramref name="RoomId"/> is the room of a file of chat messages, and empty for a file of
/// customer conversations.
/// </summary>
public sealed record FileDeletionCandidate(FileDeletionState State, RoomId RoomId, IReadOnlyList<FileHolder> Holders);

/// <summary>What the removal of one file is allowed by.</summary>
/// <param name="ObjectId">The file.</param>
/// <param name="RoomId">Its room.</param>
/// <param name="AllowedSenders">Senders the caller may act on; a holder of another sender refuses the removal.</param>
/// <param name="ActorId">Who removes it.</param>
/// <param name="NowUtc">Current time.</param>
public sealed record FileRemoval(Guid ObjectId, RoomId RoomId, IReadOnlySet<Guid> AllowedSenders, MemberId ActorId, DateTimeOffset NowUtc);

/// <summary>Outcome of a removal.</summary>
public enum FileRemovalStatus
{
    /// <summary>Every message that showed the file lost it, and the file is retired.</summary>
    Removed = 0,

    /// <summary>The file is gone or no message shows it any more.</summary>
    NotFound = 1,

    /// <summary>A sender of the file is not one the caller may act on.</summary>
    NotAllowed = 2,

    /// <summary>The organization or the room is under legal hold.</summary>
    UnderHold = 3,

    /// <summary>A message with the file is still waiting to be sent to its platform.</summary>
    Pending = 4,
}

/// <summary>A message that lost its file, as it is now, and who must not be sent it.</summary>
public sealed record FileRemovedMessage(MessageRecord Message, MessageHiddenMembers HiddenFrom);

/// <summary>What a removal did.</summary>
public sealed record FileRemovalResult(
    FileRemovalStatus Status,
    string ObjectKey,
    IReadOnlyList<FileRemovedMessage> Messages)
{
    /// <summary>A removal that changed nothing.</summary>
    public static FileRemovalResult Refused(FileRemovalStatus status) => new(status, string.Empty, []);

    /// <summary>The type's name only: the key stays out of logs.</summary>
    public override string ToString() => nameof(FileRemovalResult);
}

/// <summary>What the removal of one file of customer conversations is allowed by.</summary>
/// <param name="ObjectId">The file.</param>
/// <param name="AllowedSenders">Member senders the caller may act on; a holder of another one, recalled too, refuses the removal.</param>
/// <param name="ActorId">Who removes it.</param>
/// <param name="NowUtc">Current time.</param>
public sealed record CustomerFileRemoval(Guid ObjectId, IReadOnlySet<Guid> AllowedSenders, MemberId ActorId, DateTimeOffset NowUtc);

/// <summary>A customer message that lost its file. <paramref name="SenderMemberId"/> is empty when no member sent it.</summary>
public sealed record CustomerFileHolder(Guid MessageId, Guid ConversationId, Guid SenderMemberId);

/// <summary>What the removal of a file of customer conversations did.</summary>
public sealed record CustomerFileRemovalResult(
    FileRemovalStatus Status,
    string ObjectKey,
    IReadOnlyList<CustomerFileHolder> Messages)
{
    /// <summary>A removal that changed nothing.</summary>
    public static CustomerFileRemovalResult Refused(FileRemovalStatus status) => new(status, string.Empty, []);

    /// <summary>The type's name only: the key stays out of logs.</summary>
    public override string ToString() => nameof(CustomerFileRemovalResult);
}

/// <summary>What the removal of files frees.</summary>
/// <param name="FreedBytes">Bytes of the files whose last row is gone.</param>
/// <param name="KeptElsewhere">Another committed row still holds one of the files.</param>
public sealed record FileRemovalSum(long FreedBytes, bool KeptElsewhere);

/// <summary>Organization-isolated persistence port of the deletion of files of messages.</summary>
public interface IFileDeletionStore
{
    /// <summary>Reads what a file is and who sent the messages that show it.</summary>
    Task<FileDeletionCandidate> InspectAsync(
        OrganizationId organizationId,
        Guid objectId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// In one transaction: takes the file from every message that shows it, retires the stored object and writes the audit row
    /// that <paramref name="audit"/> builds for each message from its id, its sender and the file's size. Nothing changes under
    /// a legal hold of the organization or the room. Repeating it changes nothing.
    /// </summary>
    Task<FileRemovalResult> RemoveAsync(
        OrganizationId organizationId,
        FileRemoval removal,
        Func<Guid, Guid, long, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>
    /// In one transaction: takes the file from every customer message that shows it, recalled ones too, retires the stored
    /// object and writes the audit row that <paramref name="audit"/> builds for each message from the message and the file's
    /// size. Nothing changes under a legal hold of the organization, while one of the messages waits to be sent, or when a
    /// quick reply holds the file. Repeating it changes nothing.
    /// </summary>
    Task<CustomerFileRemovalResult> RemoveFromConversationsAsync(
        OrganizationId organizationId,
        CustomerFileRemoval removal,
        Func<CustomerFileHolder, long, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>
    /// The other committed files of rooms with the same stored bytes as <paramref name="objectKeys"/> that a message shows,
    /// without those of <paramref name="excluded"/>.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListCopiesAsync(
        OrganizationId organizationId,
        IReadOnlyList<string> objectKeys,
        IReadOnlyList<Guid> excluded,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>What the removal of the files of <paramref name="objectKeys"/> frees.</summary>
    Task<FileRemovalSum> SumFreedAsync(
        OrganizationId organizationId,
        IReadOnlyList<string> objectKeys,
        CancellationToken ct = default);
}
