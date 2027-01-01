// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Tags;
using Nx.Contracts.Omnichannel.Tags.C2S;
using Nx.Contracts.Omnichannel.Tags.S2C;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>Conversation tags.</summary>
internal sealed class TagSocketClient : ITagSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public TagSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<ListTagsOutcome> ListTagsAsync(bool includeArchived, CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListTags, ListTagsReply, ListTagsOutcome>(
            req => PopulateListTags(req, includeArchived),
            static reply => new ListTagsOutcome(reply.Status, CopyTags(reply.Tags)),
            ct);

    /// <inheritdoc />
    public Task<UpsertTagOutcome> UpsertTagAsync(Guid tagId, string name, uint colorArgb, CancellationToken ct = default)
        => _channel.RequestPooledAsync<UpsertTag, UpsertTagReply, UpsertTagOutcome>(
            req => PopulateUpsertTag(req, tagId, name, colorArgb),
            static reply => new UpsertTagOutcome(reply.Status, reply.TagId),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> ArchiveTagAsync(Guid tagId, bool archived, CancellationToken ct = default)
        => _channel.SendMutationAsync<ArchiveTag>(req => PopulateArchiveTag(req, tagId, archived), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetConversationTagsAsync(Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tagIds);
        return _channel.SendMutationAsync<SetConversationTags>(req => PopulateSetConversationTags(req, conversationId, tagIds), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> BulkTagConversationsAsync(
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentNullException.ThrowIfNull(addTagIds);
        ArgumentNullException.ThrowIfNull(removeTagIds);
        return _channel.SendMutationAsync<BulkTagConversations>(
            req => PopulateBulkTagConversations(req, conversationIds, addTagIds, removeTagIds),
            ct);
    }

    /// <inheritdoc />
    public IDisposable SubscribeTagsChanged(Action<IReadOnlyList<TagSnapshot>> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<TagsChangedEvent>(pkt => callback(CopyTags(pkt.Tags)));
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

    internal static TagSnapshot[] CopyTags(TagWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        TagSnapshot[] result = new TagSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            TagWire w = wire[i];
            result[i] = new TagSnapshot(w.TagId, w.Name ?? string.Empty, w.ColorArgb, w.SortOrder, w.IsArchived);
        }

        return result;
    }
}
