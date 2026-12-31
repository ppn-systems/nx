// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Contacts;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Contacts;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Application.Chat;

/// <summary>
/// Application service managing per-member personal conversation labels and real-time multi-device sync.
/// </summary>
public sealed class ConversationLabelService : IConversationLabelService
{
    private readonly IConversationLabelStore _labelStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IChatRealtimeNotifier _realtime;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ConversationLabelService"/>.</summary>
    public ConversationLabelService(
        IConversationLabelStore labelStore,
        IMemberDirectoryReader memberDirectory,
        IChatRealtimeNotifier realtime,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(labelStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);

        _labelStore = labelStore;
        _memberDirectory = memberDirectory;
        _realtime = realtime;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<SyncConversationLabelsResult> SyncLabelsAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new SyncConversationLabelsResult(OpStatus.Unauthorized, []);
        }

        IReadOnlyList<ConversationLabelRecord> labels = await _labelStore
            .ListMemberLabelsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        return new SyncConversationLabelsResult(OpStatus.Ok, labels);
    }

    /// <inheritdoc />
    public async Task<UpsertConversationLabelResult> UpsertLabelAsync(
        RequestContext context,
        UpsertConversationLabelCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new UpsertConversationLabelResult(OpStatus.Unauthorized, null);
        }

        if (!ChatDomainPolicy.TryNormalizeLabelName(command.Name, out string normalizedName))
        {
            return new UpsertConversationLabelResult(OpStatus.Invalid, null);
        }

        if (command.RoomIds.Count > ChatDomainPolicy.MaxRoomsPerLabel)
        {
            return new UpsertConversationLabelResult(OpStatus.Invalid, null);
        }

        bool isCreate = command.LabelId.IsEmpty;
        LabelId labelId = isCreate ? LabelId.NewVersion7() : command.LabelId;
        List<RoomId> distinctRooms = DeduplicateIds(command.RoomIds, static id => id.IsEmpty);

        ConversationLabelRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            MemberId = context.MemberId,
            Id = labelId,
            Name = normalizedName,
            ColorIndex = ChatDomainPolicy.ClampLabelColorIndex(command.ColorIndex),
            SortOrder = Math.Max(0, command.SortOrder),
            RoomIds = distinctRooms,
            UpdatedAt = _time.GetUtcNow(),
        };

        (OpStatus status, ConversationLabelRecord? saved) = await _labelStore
            .UpsertMemberLabelAsync(record, isCreate, ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok || saved is null)
        {
            return new UpsertConversationLabelResult(status, null);
        }

        await this.BroadcastLabelsAsync(context, ct).ConfigureAwait(false);

        return new UpsertConversationLabelResult(OpStatus.Ok, saved);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteLabelAsync(
        RequestContext context,
        LabelId labelId,
        CancellationToken ct = default)
    {
        if (labelId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        OpStatus status = await _labelStore
            .DeleteMemberLabelAsync(context.OrganizationId, context.MemberId, labelId, ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return status;
        }

        await this.BroadcastLabelsAsync(context, ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomLabelsAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);

        if (roomId.IsEmpty || labelIds.Count > ChatDomainPolicy.MaxLabelsPerMember)
        {
            return OpStatus.Invalid;
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        List<LabelId> distinctLabels = DeduplicateIds(labelIds, static id => id.IsEmpty);
        OpStatus status = await _labelStore
            .SetRoomMemberLabelsAsync(context.OrganizationId, context.MemberId, roomId, distinctLabels, ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return status;
        }

        await this.BroadcastLabelsAsync(context, ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    private async Task BroadcastLabelsAsync(RequestContext context, CancellationToken ct)
    {
        IReadOnlyList<ConversationLabelRecord> allLabels = await _labelStore
            .ListMemberLabelsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        await _realtime
            .PublishConversationLabelsChangedAsync(
                context.OrganizationId,
                context.MemberId,
                allLabels,
                context.ConnectionKey,
                ct)
            .ConfigureAwait(false);
    }

    private static List<T> DeduplicateIds<T>(IReadOnlyList<T> ids, Func<T, bool> isEmpty)
        where T : struct
    {
        List<T> result = new(ids.Count);
        HashSet<T> seen = [];
        for (int i = 0; i < ids.Count; i++)
        {
            T id = ids[i];
            if (!isEmpty(id) && seen.Add(id))
            {
                result.Add(id);
            }
        }

        return result;
    }
}
