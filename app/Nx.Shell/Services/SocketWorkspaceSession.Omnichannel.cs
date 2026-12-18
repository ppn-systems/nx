// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly List<ConversationLabelItem> _omnichannelLabels = [];
    private readonly Dictionary<Guid, List<Guid>> _omnichannelAssignees = [];
    private readonly Dictionary<Guid, (string Name, string Handle)> _omnichannelCustomerInfo = [];

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <inheritdoc />
    public Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<QuickReplyTemplate>>([.. _quickReplies]);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        IReadOnlyList<ConversationMemberItem> directory = await this.LoadOrganizationDirectoryAsync(ct).ConfigureAwait(false);
        List<Guid> resolvedIds = [];
        List<string> resolvedNames = [];
        HashSet<Guid> seen = [];

        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            Guid memberId = assigneeMemberIds[i];
            if (memberId == Guid.Empty || !seen.Add(memberId))
            {
                continue;
            }

            if (memberId == this.Account.MemberId)
            {
                resolvedIds.Add(memberId);
                resolvedNames.Add(this.Account.DisplayName);
                continue;
            }

            for (int d = 0; d < directory.Count; d++)
            {
                if (directory[d].MemberId == memberId)
                {
                    resolvedIds.Add(directory[d].MemberId);
                    resolvedNames.Add(directory[d].DisplayName);
                    break;
                }
            }
        }

        _omnichannelAssignees[roomId] = resolvedIds;
        return (OpStatus.Ok, resolvedIds, string.Join(", ", resolvedNames));
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerHandle,
        CancellationToken ct = default)
    {
        _ = ct;
        string trimmedName = (customerName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return Task.FromResult(OpStatus.Invalid);
        }

        _omnichannelCustomerInfo[roomId] = (trimmedName, (customerHandle ?? string.Empty).Trim());
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default)
    {
        _ = ct;
        string normalizedShortcut = NormalizeQuickReplyShortcut(shortcut);
        string trimmedTitle = (title ?? string.Empty).Trim();
        string trimmedContent = (content ?? string.Empty).Trim();

        if (normalizedShortcut.Length <= 1 || string.IsNullOrEmpty(trimmedTitle) || string.IsNullOrEmpty(trimmedContent))
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Invalid, [.. _quickReplies]));
        }

        QuickReplyTemplate updated = new(normalizedShortcut, trimmedTitle, trimmedContent);
        int existingIndex = _quickReplies.FindIndex(q => string.Equals(q.Shortcut, normalizedShortcut, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            _quickReplies[existingIndex] = updated;
        }
        else
        {
            _quickReplies.Add(updated);
        }

        return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        string shortcut,
        CancellationToken ct = default)
    {
        _ = ct;
        string normalizedShortcut = NormalizeQuickReplyShortcut(shortcut);
        if (normalizedShortcut.Length <= 1)
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Invalid, [.. _quickReplies]));
        }

        _ = _quickReplies.RemoveAll(q => string.Equals(q.Shortcut, normalizedShortcut, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<ConversationLabelItem>>([.. _omnichannelLabels]);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        _ = ct;
        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 40)
        {
            return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Invalid, null));
        }

        Guid targetId = labelId == Guid.Empty ? Guid.CreateVersion7() : labelId;
        for (int i = 0; i < _omnichannelLabels.Count; i++)
        {
            if (_omnichannelLabels[i].LabelId != targetId
                && string.Equals(_omnichannelLabels[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Conflict, null));
            }
        }

        ConversationLabelItem item = new()
        {
            LabelId = targetId,
            Name = trimmed,
            ColorIndex = Math.Min(colorIndex, (byte)7),
            SortOrder = Math.Max(0, sortOrder),
            RoomIds = [.. roomIds],
        };

        int existingIndex = _omnichannelLabels.FindIndex(l => l.LabelId == targetId);
        if (existingIndex >= 0)
        {
            _omnichannelLabels[existingIndex] = item;
        }
        else
        {
            _omnichannelLabels.Add(item);
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Ok, item));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        _ = ct;
        int removed = _omnichannelLabels.RemoveAll(l => l.LabelId == labelId);
        if (removed == 0)
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        _ = ct;

        HashSet<Guid> targetSet = [.. labelIds];
        for (int i = 0; i < _omnichannelLabels.Count; i++)
        {
            ConversationLabelItem current = _omnichannelLabels[i];
            bool shouldHave = targetSet.Contains(current.LabelId);
            List<Guid> updated = [.. current.RoomIds];
            if (shouldHave && !updated.Contains(roomId))
            {
                updated.Add(roomId);
                _omnichannelLabels[i] = current with { RoomIds = updated };
            }
            else if (!shouldHave && updated.Remove(roomId))
            {
                _omnichannelLabels[i] = current with { RoomIds = updated };
            }
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult(OpStatus.Ok);
    }

    private static string NormalizeQuickReplyShortcut(string? shortcut)
    {
        string trimmed = (shortcut ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed.ToLowerInvariant();
    }
}
