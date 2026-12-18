// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<ListOmniTagsOutcome> ListOmniTagsAsync(bool includeArchived, CancellationToken ct = default)
        => this.RequestPooledAsync<ListTags, ListTagsReply, ListOmniTagsOutcome>(
            req => PopulateListTags(req, includeArchived),
            static reply => new ListOmniTagsOutcome(reply.Status, CopyOmniTags(reply.Tags)),
            ct);

    /// <inheritdoc />
    public Task<UpsertOmniTagOutcome> UpsertOmniTagAsync(Guid tagId, string name, uint colorArgb, CancellationToken ct = default)
        => this.RequestPooledAsync<UpsertTag, UpsertTagReply, UpsertOmniTagOutcome>(
            req => PopulateUpsertTag(req, tagId, name, colorArgb),
            static reply => new UpsertOmniTagOutcome(reply.Status, reply.TagId),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> ArchiveOmniTagAsync(Guid tagId, bool archived, CancellationToken ct = default)
        => this.SendMutationAsync<ArchiveTag>(req => PopulateArchiveTag(req, tagId, archived), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetOmniConversationTagsAsync(Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tagIds);
        return this.SendMutationAsync<SetConversationTags>(req => PopulateSetConversationTags(req, conversationId, tagIds), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> BulkTagOmniConversationsAsync(
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentNullException.ThrowIfNull(addTagIds);
        ArgumentNullException.ThrowIfNull(removeTagIds);
        return this.RequestPooledAsync<BulkTagConversations, BulkTagConversationsReply, OpStatus>(
            req => PopulateBulkTagConversations(req, conversationIds, addTagIds, removeTagIds),
            static reply => reply.Status,
            ct);
    }

    /// <inheritdoc />
    public IDisposable SubscribeOmniTagsChanged(Action<IReadOnlyList<OmniTagSnapshot>> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<TagsChangedEvent>(pkt => callback(CopyOmniTags(pkt.Tags)));
    }

    internal static void PopulateListTags(ListTags req, bool includeArchived)
        => req.IncludeArchived = includeArchived;

    internal static void PopulateUpsertTag(UpsertTag req, Guid tagId, string? name, uint colorArgb)
    {
        req.TagId = tagId;
        req.Name = name ?? string.Empty;
        req.ColorArgb = colorArgb;
    }

    internal static void PopulateArchiveTag(ArchiveTag req, Guid tagId, bool archived)
    {
        req.TagId = tagId;
        req.Archived = archived;
    }

    internal static void PopulateSetConversationTags(SetConversationTags req, Guid conversationId, IReadOnlyList<Guid> tagIds)
    {
        req.ConversationId = conversationId;
        req.TagIds = [.. tagIds];
    }

    internal static void PopulateBulkTagConversations(
        BulkTagConversations req,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds)
    {
        req.ConversationIds = [.. conversationIds];
        req.AddTagIds = [.. addTagIds];
        req.RemoveTagIds = [.. removeTagIds];
    }

    internal static OmniTagSnapshot[] CopyOmniTags(TagWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        OmniTagSnapshot[] result = new OmniTagSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            TagWire w = wire[i];
            result[i] = new OmniTagSnapshot(w.TagId, w.Name ?? string.Empty, w.ColorArgb, w.SortOrder, w.IsArchived);
        }

        return result;
    }
}
