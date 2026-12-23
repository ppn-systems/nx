// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// The small sets of one scope: starred messages, loaded attachments, saved attachment paths, the members of the open
/// room and the quick replies.
/// </summary>
internal sealed class RoomSideSets
{
    private readonly List<ConversationMemberItem> _activeMembers = [];
    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly HashSet<Guid> _manuallyLoadedAttachments = [];
    private readonly HashSet<Guid> _starredMessages = [];
    private readonly Dictionary<Guid, string> _savedAttachmentPaths = [];

    /// <summary>The files of the messages that ended while the workspace was open.</summary>
    public HashSet<Guid> EndedObjects { get; } = [];

    public IReadOnlyList<ConversationMemberItem> ActiveMembers => _activeMembers;

    public IReadOnlyList<QuickReplyTemplate> QuickReplies => _quickReplies;

    public IReadOnlySet<Guid> ManuallyLoadedAttachments => _manuallyLoadedAttachments;

    public IReadOnlySet<Guid> StarredMessages => _starredMessages;

    public bool TryGetSavedAttachmentPath(Guid messageId, out string? localPath)
        => _savedAttachmentPaths.TryGetValue(messageId, out localPath);

    public void SetSavedAttachmentPath(Guid messageId, string localPath)
    {
        if (messageId != Guid.Empty && !string.IsNullOrWhiteSpace(localPath))
        {
            _savedAttachmentPaths[messageId] = localPath;
        }
    }

    public void LoadSavedAttachmentPaths(IReadOnlyDictionary<Guid, string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (KeyValuePair<Guid, string> pair in paths)
        {
            this.SetSavedAttachmentPath(pair.Key, pair.Value);
        }
    }

    public void ReplaceQuickReplies(IReadOnlyList<QuickReplyTemplate> quickReplies)
    {
        if (!ReferenceEquals(quickReplies, _quickReplies))
        {
            _quickReplies.Clear();
            _quickReplies.AddRange(quickReplies);
        }
    }

    public void SetActiveMembers(IReadOnlyList<ConversationMemberItem> members)
    {
        _activeMembers.Clear();
        _activeMembers.AddRange(members);
    }

    public void MarkAttachmentLoaded(Guid messageId) => _ = _manuallyLoadedAttachments.Add(messageId);

    public bool ToggleMessageStarred(Guid messageId)
    {
        if (!_starredMessages.Add(messageId))
        {
            _ = _starredMessages.Remove(messageId);
            return false;
        }

        return true;
    }
}
