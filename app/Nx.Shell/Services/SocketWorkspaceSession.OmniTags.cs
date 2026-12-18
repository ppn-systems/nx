// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    private const int BulkTagChunkSize = 100;

    private readonly Lock _tagLock = new();
    private Dictionary<Guid, OmniTagSnapshot> _tagCatalog = [];

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
    {
        if (!this.OmnichannelPermissions.CanRead)
        {
            return this.BuildLabels();
        }

        ListOmniTagsOutcome outcome = await GuardAsync(
            () => _socket.ListOmniTagsAsync(false, ct),
            new ListOmniTagsOutcome(OpStatus.Fault, [])).ConfigureAwait(false);
        if (outcome.IsOk)
        {
            Dictionary<Guid, OmniTagSnapshot> map = new(outcome.Tags.Count);
            for (int i = 0; i < outcome.Tags.Count; i++)
            {
                if (!outcome.Tags[i].IsArchived)
                {
                    map[outcome.Tags[i].TagId] = outcome.Tags[i];
                }
            }

            lock (_tagLock)
            {
                _tagCatalog = map;
            }
        }

        return this.BuildLabels();
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);
        _ = sortOrder;

        OmnichannelPermissionSet permissions = this.OmnichannelPermissions;
        if (!permissions.CanAssign)
        {
            return (OpStatus.Forbidden, null);
        }

        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return (OpStatus.Invalid, null);
        }

        HashSet<Guid> current = labelId == Guid.Empty ? [] : this.RoomIdsOfTag(labelId);
        HashSet<Guid> target = [.. roomIds];
        List<Guid> toAdd = [.. target.Where(r => !current.Contains(r))];
        List<Guid> toRemove = [.. current.Where(r => !target.Contains(r))];
        if ((toAdd.Count > 0 || toRemove.Count > 0) && !permissions.CanHandle)
        {
            return (OpStatus.Forbidden, null);
        }

        uint argb = OmnichannelColorMapper.ToArgb(colorIndex);
        UpsertOmniTagOutcome upsert = await GuardAsync(
            () => _socket.UpsertOmniTagAsync(labelId, trimmed, argb, ct),
            new UpsertOmniTagOutcome(OpStatus.Fault, Guid.Empty)).ConfigureAwait(false);
        if (!upsert.IsOk)
        {
            return (upsert.Status, null);
        }

        Guid tagId = upsert.TagId != Guid.Empty ? upsert.TagId : labelId;
        int order = 0;
        lock (_tagLock)
        {
            if (_tagCatalog.TryGetValue(tagId, out OmniTagSnapshot? existing))
            {
                order = existing.SortOrder;
            }

            _tagCatalog[tagId] = new OmniTagSnapshot(tagId, trimmed, argb, order, false);
        }

        OpStatus bulk = await this.BulkTagAsync(toAdd, [tagId], [], ct).ConfigureAwait(false);
        if (bulk == OpStatus.Ok)
        {
            bulk = await this.BulkTagAsync(toRemove, [], [tagId], ct).ConfigureAwait(false);
        }

        if (bulk != OpStatus.Ok)
        {
            // The tag exists on the server: return it with the failure so a retry updates it instead of re-creating.
            IReadOnlyList<ConversationLabelItem> partial = this.BuildLabels();
            this.OmnichannelLabelsChanged?.Invoke(partial);
            return (bulk, partial.FirstOrDefault(l => l.LabelId == tagId));
        }

        foreach (Guid roomId in toAdd)
        {
            this.ApplyRoomTags(roomId, tags => tags.Contains(tagId) ? tags : [.. tags, tagId]);
        }

        foreach (Guid roomId in toRemove)
        {
            this.ApplyRoomTags(roomId, tags => [.. tags.Where(t => t != tagId)]);
        }

        IReadOnlyList<ConversationLabelItem> labels = this.BuildLabels();
        this.OmnichannelLabelsChanged?.Invoke(labels);
        ConversationLabelItem? item = labels.FirstOrDefault(l => l.LabelId == tagId);
        return (OpStatus.Ok, item);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        if (!this.OmnichannelPermissions.CanAssign)
        {
            return OpStatus.Forbidden;
        }

        OpStatus status = await GuardStatusAsync(() => _socket.ArchiveOmniTagAsync(labelId, true, ct)).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return status;
        }

        lock (_tagLock)
        {
            _ = _tagCatalog.Remove(labelId);
        }

        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _omniRooms)
        {
            if (pair.Value.OmniTagIds.Contains(labelId))
            {
                this.ApplyRoomTags(pair.Key, tags => [.. tags.Where(t => t != labelId)]);
            }
        }

        this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        if (!this.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        List<Guid> distinct = [.. labelIds.Distinct()];
        OpStatus status = await GuardStatusAsync(() => _socket.SetOmniConversationTagsAsync(roomId, distinct, ct)).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return status;
        }

        this.ApplyRoomTags(roomId, _ => distinct);
        this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
        return OpStatus.Ok;
    }

    private async Task<OpStatus> BulkTagAsync(
        List<Guid> conversationIds,
        List<Guid> addTagIds,
        List<Guid> removeTagIds,
        CancellationToken ct)
    {
        for (int offset = 0; offset < conversationIds.Count; offset += BulkTagChunkSize)
        {
            List<Guid> chunk = conversationIds.GetRange(offset, Math.Min(BulkTagChunkSize, conversationIds.Count - offset));
            OpStatus status = await GuardStatusAsync(
                () => _socket.BulkTagOmniConversationsAsync(chunk, addTagIds, removeTagIds, ct)).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                return status;
            }
        }

        return OpStatus.Ok;
    }

    private HashSet<Guid> RoomIdsOfTag(Guid tagId)
    {
        HashSet<Guid> ids = [];
        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _omniRooms)
        {
            if (pair.Value.OmniTagIds.Contains(tagId))
            {
                _ = ids.Add(pair.Key);
            }
        }

        return ids;
    }

    private void ApplyRoomTags(Guid roomId, Func<IReadOnlyList<Guid>, IReadOnlyList<Guid>> update)
    {
        if (_omniRooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            _omniRooms[roomId] = room with { OmniTagIds = update(room.OmniTagIds) };
        }
    }

    private IReadOnlyList<ConversationLabelItem> BuildLabels()
    {
        List<OmniTagSnapshot> tags;
        lock (_tagLock)
        {
            tags = [.. _tagCatalog.Values.OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
        }

        List<ConversationLabelItem> labels = new(tags.Count);
        for (int i = 0; i < tags.Count; i++)
        {
            labels.Add(new ConversationLabelItem
            {
                LabelId = tags[i].TagId,
                Name = tags[i].Name,
                ColorIndex = OmnichannelColorMapper.ToIndex(tags[i].ColorArgb),
                SortOrder = tags[i].SortOrder,
                RoomIds = [.. this.RoomIdsOfTag(tags[i].TagId)],
            });
        }

        return labels;
    }

    private void OnOmniTagsPush(IReadOnlyList<OmniTagSnapshot> tags)
    {
        lock (_tagLock)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (tags[i].IsArchived)
                {
                    _ = _tagCatalog.Remove(tags[i].TagId);
                }
                else
                {
                    _tagCatalog[tags[i].TagId] = tags[i];
                }
            }
        }

        this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
    }
}
