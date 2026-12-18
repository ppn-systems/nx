// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    private readonly Lock _quickReplyLock = new();
    private IReadOnlyList<QuickReplyTemplate> _quickReplyView = [];
    private Dictionary<Guid, OmniQuickReplySnapshot> _quickReplySnapshots = [];

    /// <inheritdoc />
    public event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged;

    /// <inheritdoc />
    public async Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        if (!this.OmnichannelPermissions.CanRead)
        {
            return new LoadQuickRepliesResult(OpStatus.Forbidden, this.CurrentQuickReplies());
        }

        OpStatus status = await this.RefreshQuickRepliesAsync(ct).ConfigureAwait(false);
        return new LoadQuickRepliesResult(status, this.CurrentQuickReplies());
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        Guid id,
        QuickReplyScope scope,
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default)
    {
        OmnichannelPermissionSet permissions = this.OmnichannelPermissions;
        bool allowed = scope == QuickReplyScope.Organization
            ? permissions.CanManageSharedQuickReplies
            : permissions.CanHandle;
        if (!allowed)
        {
            return (OpStatus.Forbidden, this.CurrentQuickReplies());
        }

        string normalizedShortcut = NormalizeQuickReplyShortcut(shortcut);
        string trimmedTitle = (title ?? string.Empty).Trim();
        string trimmedContent = (content ?? string.Empty).Trim();
        if (normalizedShortcut.Length <= 1 || string.IsNullOrEmpty(trimmedTitle) || string.IsNullOrEmpty(trimmedContent))
        {
            return (OpStatus.Invalid, this.CurrentQuickReplies());
        }

        OmniQuickReplySnapshot draft;
        lock (_quickReplyLock)
        {
            if (id != Guid.Empty && _quickReplySnapshots.TryGetValue(id, out OmniQuickReplySnapshot? loaded))
            {
                // Echo the loaded values back so an edit never drops topic, attachments or ordering.
                draft = loaded with
                {
                    Shortcut = normalizedShortcut,
                    Title = trimmedTitle,
                    Body = trimmedContent,
                };
            }
            else
            {
                draft = new OmniQuickReplySnapshot(
                    Guid.Empty,
                    scope,
                    Guid.Empty,
                    Guid.Empty,
                    normalizedShortcut,
                    trimmedTitle,
                    trimmedContent,
                    false,
                    0,
                    0,
                    []);
            }
        }

        UpsertOmniQuickReplyOutcome outcome = await GuardAsync(
            () => _socket.UpsertOmniQuickReplyAsync(draft, ct),
            new UpsertOmniQuickReplyOutcome(OpStatus.Fault, Guid.Empty)).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return (outcome.Status, this.CurrentQuickReplies());
        }

        if (await this.RefreshQuickRepliesAsync(ct).ConfigureAwait(false) != OpStatus.Ok)
        {
            // The server accepted the change but the re-list failed: merge it instead of returning the stale list.
            this.MergeSavedQuickReply(draft, outcome.Id);
        }

        return (OpStatus.Ok, this.CurrentQuickReplies());
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        Guid id,
        CancellationToken ct = default)
    {
        QuickReplyScope scope = QuickReplyScope.Personal;
        lock (_quickReplyLock)
        {
            if (_quickReplySnapshots.TryGetValue(id, out OmniQuickReplySnapshot? loaded))
            {
                scope = loaded.Scope;
            }
        }

        OmnichannelPermissionSet permissions = this.OmnichannelPermissions;
        bool allowed = scope == QuickReplyScope.Organization
            ? permissions.CanManageSharedQuickReplies
            : permissions.CanHandle;
        if (id == Guid.Empty || !allowed)
        {
            return (id == Guid.Empty ? OpStatus.Invalid : OpStatus.Forbidden, this.CurrentQuickReplies());
        }

        OpStatus status = await GuardStatusAsync(() => _socket.DeleteOmniQuickReplyAsync(id, ct)).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, this.CurrentQuickReplies());
        }

        if (await this.RefreshQuickRepliesAsync(ct).ConfigureAwait(false) != OpStatus.Ok)
        {
            lock (_quickReplyLock)
            {
                _ = _quickReplySnapshots.Remove(id);
                _quickReplyView = [.. _quickReplyView.Where(q => q.Id != id)];
            }
        }

        return (OpStatus.Ok, this.CurrentQuickReplies());
    }

    private void MergeSavedQuickReply(OmniQuickReplySnapshot draft, Guid savedId)
    {
        Guid id = draft.Id != Guid.Empty ? draft.Id : savedId;
        OmniQuickReplySnapshot saved = draft with { Id = id };
        QuickReplyTemplate template = new(id, saved.Scope, saved.Shortcut, saved.Title, saved.Body, true);
        lock (_quickReplyLock)
        {
            _quickReplySnapshots[id] = saved;
            List<QuickReplyTemplate> view = [.. _quickReplyView];
            int index = view.FindIndex(q => q.Id == id);
            if (index >= 0)
            {
                view[index] = template;
            }
            else
            {
                view.Add(template);
            }

            _quickReplyView = view;
        }
    }

    private IReadOnlyList<QuickReplyTemplate> CurrentQuickReplies()
    {
        lock (_quickReplyLock)
        {
            return _quickReplyView;
        }
    }

    private async Task<OpStatus> RefreshQuickRepliesAsync(CancellationToken ct)
    {
        ListOmniQuickRepliesOutcome outcome = await GuardAsync(
            () => _socket.ListOmniQuickRepliesAsync(ct),
            new ListOmniQuickRepliesOutcome(OpStatus.Fault, [])).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return outcome.Status;
        }

        Dictionary<Guid, OmniQuickReplySnapshot> map = new(outcome.QuickReplies.Count);
        List<QuickReplyTemplate> view = new(outcome.QuickReplies.Count);
        for (int i = 0; i < outcome.QuickReplies.Count; i++)
        {
            OmniQuickReplySnapshot s = outcome.QuickReplies[i];
            map[s.Id] = s;
            bool isMine = s.Scope == QuickReplyScope.Personal || s.OwnerMemberId == this.Account.MemberId;
            view.Add(new QuickReplyTemplate(s.Id, s.Scope, s.Shortcut, s.Title, s.Body, isMine));
        }

        lock (_quickReplyLock)
        {
            _quickReplySnapshots = map;
            _quickReplyView = view;
        }

        return OpStatus.Ok;
    }

    private void OnQuickRepliesChangedHint(QuickReplyScope scope)
    {
        _ = scope;
        _ = this.RelistQuickRepliesAsync();
    }

    private async Task RelistQuickRepliesAsync()
    {
        if (_disposed || !this.OmnichannelPermissions.CanRead)
        {
            return;
        }

        try
        {
            OpStatus status = await this.RefreshQuickRepliesAsync(CancellationToken.None).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                this.QuickRepliesChanged?.Invoke(this.CurrentQuickReplies());
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Hint-driven refresh is best-effort; the next explicit load converges.
        }
    }
}
