// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Persistence.Storage;

/// <summary>A storage object a send carries, with what the messages of its organization already say about it.</summary>
/// <param name="Record">The object's metadata row.</param>
/// <param name="AlreadySent">
/// Whether the sender already has a message with this client message id (the append dedupe key). A retry of such a send must not
/// clone or otherwise write anything.
/// </param>
/// <param name="ReferencedByMessage">
/// Whether any chat message references the object as its attachment. A referenced object that is sent again (even into its own room)
/// must be cloned so every message owns its own row.
/// </param>
public sealed record AttachmentSendFacts(StorageObjectRecord Record, bool AlreadySent, bool ReferencedByMessage);

/// <summary>
/// Organization-isolated persistence port for tracked S3 storage object metadata.
/// </summary>
public interface IStorageObjectStore
{
    /// <summary>Inserts a pending storage object metadata row inside <paramref name="organizationId"/>.</summary>
    Task CreatePendingObjectAsync(
        OrganizationId organizationId,
        StorageObjectRecord record,
        CancellationToken ct = default);

    /// <summary>Loads a storage object metadata row scoped by <paramref name="organizationId"/>.</summary>
    Task<StorageObjectRecord?> GetObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>Marks a pending storage object as committed inside <paramref name="organizationId"/>.</summary>
    Task<bool> CommitObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId uploaderId,
        System.DateTimeOffset committedAtUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Clones a committed chat attachment row into <paramref name="destinationRoomId"/> under <paramref name="cloneObjectId"/>
    /// (same object key and metadata, uploader <paramref name="uploaderId"/>, status committed). Returns <see langword="false"/> when the source is
    /// missing, in another organization, not committed or not a chat attachment, or when <paramref name="cloneObjectId"/> already exists.
    /// </summary>
    Task<bool> CloneCommittedObjectAsync(
        OrganizationId organizationId,
        StorageObjectId sourceObjectId,
        StorageObjectId cloneObjectId,
        RoomId destinationRoomId,
        MemberId uploaderId,
        System.DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// What a send that carries <paramref name="objectId"/> has to know about it, in one read; <see langword="null"/> when
    /// <paramref name="organizationId"/> has no such object.
    /// </summary>
    Task<AttachmentSendFacts?> GetAttachmentSendFactsAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId senderId,
        System.Guid clientMessageId,
        CancellationToken ct = default);
}
