// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>The omnichannel tag catalog and the tags of the rooms: load, upsert, delete, assign and apply pushes.</summary>
internal sealed class TagSessionService
{
    private const int BulkTagChunkSize = ComposerLimits.MaxBulkConversations;

    private readonly ITagSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly ChannelRoomStore _rooms;
    private readonly Lock _lock = new();
    private Dictionary<Guid, TagSnapshot> _catalog = [];
    // The server keeps an archived tag on a conversation when its tags are replaced; these ids mirror that rule.
    private readonly HashSet<Guid> _archived = [];

    public TagSessionService(ITagSocketClient socket, IWorkspaceSessionState state, ChannelRoomStore rooms)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rooms);
        _socket = socket;
        _state = state;
        _rooms = rooms;
    }

    /// <summary>Raised with the rebuilt label list whenever the tag catalog or a room's tags changed.</summary>
    internal event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <summary>Raises <see cref="OmnichannelLabelsChanged"/>; the labels are built only when somebody subscribed.</summary>
    internal void RaiseLabelsChanged() => this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());

    /// <summary>Loads organization-shared omnichannel labels.</summary>
    public async Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
    {
        if (!_state.OmnichannelPermissions.CanRead)
        {
            return this.BuildLabels();
        }

        ListTagsOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.ListTagsAsync(true, ct),
            new ListTagsOutcome(OpStatus.Fault, [])).ConfigureAwait(false);
        if (outcome.IsOk)
        {
            Dictionary<Guid, TagSnapshot> map = new(outcome.Tags.Count);
            for (int i = 0; i < outcome.Tags.Count; i++)
            {
                if (!outcome.Tags[i].IsArchived)
                {
                    map[outcome.Tags[i].TagId] = outcome.Tags[i];
                }
            }

            lock (_lock)
            {
                _catalog = map;
                _archived.Clear();
                _archived.UnionWith(outcome.Tags.Where(static t => t.IsArchived).Select(static t => t.TagId));
            }
        }

        return this.BuildLabels();
    }

    /// <summary>Creates or updates an organization-shared omnichannel label and its assigned conversation IDs.</summary>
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

        OmnichannelPermissionSet permissions = _state.OmnichannelPermissions;
        if (!permissions.CanAssign)
        {
            return (OpStatus.Forbidden, null);
        }

        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return (OpStatus.Invalid, null);
        }

        HashSet<Guid> current = labelId == Guid.Empty ? [] : _rooms.RoomIdsOfTag(labelId);
        HashSet<Guid> target = [.. roomIds];
        List<Guid> toAdd = [.. target.Where(r => !current.Contains(r))];
        List<Guid> toRemove = [.. current.Where(r => !target.Contains(r))];
        if ((toAdd.Count > 0 || toRemove.Count > 0) && !permissions.CanHandle)
        {
            return (OpStatus.Forbidden, null);
        }

        uint argb = OmnichannelColorMapper.ToArgb(colorIndex);
        UpsertTagOutcome upsert = await SocketCallGuard.OutcomeAsync(
            () => _socket.UpsertTagAsync(labelId, trimmed, argb, ct),
            new UpsertTagOutcome(OpStatus.Fault, Guid.Empty)).ConfigureAwait(false);
        if (!upsert.IsOk)
        {
            return (upsert.Status, null);
        }

        Guid tagId = upsert.TagId != Guid.Empty ? upsert.TagId : labelId;
        int order = 0;
        lock (_lock)
        {
            if (_catalog.TryGetValue(tagId, out TagSnapshot? existing))
            {
                order = existing.SortOrder;
            }

            _catalog[tagId] = new TagSnapshot(tagId, trimmed, argb, order, false);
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
            _rooms.ApplyTags(roomId, tags => tags.Contains(tagId) ? tags : [.. tags, tagId]);
        }

        foreach (Guid roomId in toRemove)
        {
            _rooms.ApplyTags(roomId, tags => [.. tags.Where(t => t != tagId)]);
        }

        IReadOnlyList<ConversationLabelItem> labels = this.BuildLabels();
        this.OmnichannelLabelsChanged?.Invoke(labels);
        ConversationLabelItem? item = labels.FirstOrDefault(l => l.LabelId == tagId);
        return (OpStatus.Ok, item);
    }

    /// <summary>Archives an omnichannel label. Rooms keep its id, as the server does; an archived tag is not listed.</summary>
    public async Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        if (!_state.OmnichannelPermissions.CanAssign)
        {
            return OpStatus.Forbidden;
        }

        OpStatus status = await SocketCallGuard.StatusAsync(() => _socket.ArchiveTagAsync(labelId, true, ct)).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return status;
        }

        lock (_lock)
        {
            _ = _catalog.Remove(labelId);
            _ = _archived.Add(labelId);
        }

        this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
        return OpStatus.Ok;
    }

    /// <summary>Replaces the labels of one omnichannel conversation.</summary>
    public async Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        if (!_state.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        List<Guid> distinct = [.. labelIds.Distinct()];
        OpStatus status = distinct.Count > ComposerLimits.MaxTagsPerConversation ? OpStatus.Invalid : await SocketCallGuard.RefusableAsync(() => _socket.SetConversationTagsAsync(roomId, distinct, ct), static refused => refused).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return status;
        }

        _rooms.ApplyTags(roomId, tags => this.WithKeptArchived(tags, distinct));
        this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
        return OpStatus.Ok;
    }

    private List<Guid> WithKeptArchived(IReadOnlyList<Guid> before, List<Guid> requested)
    {
        lock (_lock)
        {
            return [.. requested, .. before.Where(t => _archived.Contains(t) && !requested.Contains(t))];
        }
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
            OpStatus status = await SocketCallGuard.StatusAsync(
                () => _socket.BulkTagConversationsAsync(chunk, addTagIds, removeTagIds, ct)).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                return status;
            }
        }

        return OpStatus.Ok;
    }

    private IReadOnlyList<ConversationLabelItem> BuildLabels()
    {
        List<TagSnapshot> tags;
        lock (_lock)
        {
            tags = [.. _catalog.Values.OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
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
                RoomIds = [.. _rooms.RoomIdsOfTag(tags[i].TagId)],
            });
        }

        return labels;
    }

    /// <summary>Applies a tag push to the catalog and raises the labels event.</summary>
    internal void OnPush(IReadOnlyList<TagSnapshot> tags)
    {
        lock (_lock)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (tags[i].IsArchived)
                {
                    _ = _catalog.Remove(tags[i].TagId);
                    _ = _archived.Add(tags[i].TagId);
                }
                else
                {
                    _ = _archived.Remove(tags[i].TagId);
                    _catalog[tags[i].TagId] = tags[i];
                }
            }
        }

        this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
    }
}
