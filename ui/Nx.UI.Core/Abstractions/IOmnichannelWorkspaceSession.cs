// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for omnichannel agent inbox capabilities.
/// </summary>
public interface IOmnichannelWorkspaceSession
{
    /// <summary>Raised when organization-shared omnichannel labels are updated.</summary>
    event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <summary>Raised when an omnichannel conversation is created or changed by the server.</summary>
    event Action<ConversationRoomItem>? OmnichannelConversationChanged;

    /// <summary>Sets the open/pending/resolved state of an omnichannel conversation.</summary>
    Task<OpStatus> SetOmnichannelStateAsync(
        Guid roomId,
        OmniConversationState state,
        CancellationToken ct = default);

    /// <summary>Loads omnichannel quick replies triggered by <c>/</c>.</summary>
    Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>Replaces the list of organization agents assigned to an omnichannel customer conversation.</summary>
    Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Updates the display name and contact handle of an omnichannel customer conversation.</summary>
    Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerHandle,
        CancellationToken ct = default);

    /// <summary>Creates or updates a canned omnichannel quick reply template.</summary>
    Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default);

    /// <summary>Deletes a canned omnichannel quick reply template by shortcut.</summary>
    Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        string shortcut,
        CancellationToken ct = default);

    /// <summary>Loads organization-shared omnichannel labels.</summary>
    Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default);

    /// <summary>Creates or updates an organization-shared omnichannel label and its assigned conversation IDs.</summary>
    Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default);

    /// <summary>Deletes an organization-shared omnichannel label.</summary>
    Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default);

    /// <summary>Replaces the organization-shared omnichannel labels assigned to <paramref name="roomId"/>.</summary>
    Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default);
}
