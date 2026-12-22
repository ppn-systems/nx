// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Composer;

/// <summary>Quick-reply library: load, upsert, delete and the hint-driven relist.</summary>
internal sealed class QuickReplySessionService
{
    private readonly IQuickReplySocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly Lock _lock = new();
    private IReadOnlyList<QuickReplyTemplate> _view = [];
    private Dictionary<Guid, QuickReplySnapshot> _snapshots = [];

    public QuickReplySessionService(IQuickReplySocketClient socket, IWorkspaceSessionState state)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        _socket = socket;
        _state = state;
    }

    /// <summary>Raised when the quick-reply catalog changed on the server and was re-listed.</summary>
    public event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged;

    /// <summary>Loads omnichannel quick replies triggered by <c>/</c>.</summary>
    public async Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        if (!_state.OmnichannelPermissions.CanRead)
        {
            return new LoadQuickRepliesResult(OpStatus.Forbidden, this.CurrentQuickReplies());
        }

        OpStatus status = await this.RefreshQuickRepliesAsync(ct).ConfigureAwait(false);
        return new LoadQuickRepliesResult(status, this.CurrentQuickReplies());
    }

    /// <summary>
    /// Creates (<see cref="Guid.Empty"/> id) or updates a canned omnichannel quick reply. Returns the re-fetched
    /// list on success and the unchanged list otherwise.
    /// </summary>
    public async Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        Guid id,
        QuickReplyScope scope,
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default)
    {
        OmnichannelPermissionSet permissions = _state.OmnichannelPermissions;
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

        QuickReplySnapshot draft;
        lock (_lock)
        {
            if (id != Guid.Empty && _snapshots.TryGetValue(id, out QuickReplySnapshot? loaded))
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
                draft = new QuickReplySnapshot(
                    Guid.Empty,
                    scope,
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

        UpsertQuickReplyTemplateOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.UpsertQuickReplyTemplateAsync(draft, ct),
            new UpsertQuickReplyTemplateOutcome(OpStatus.Fault, Guid.Empty)).ConfigureAwait(false);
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

    /// <summary>Deletes a canned omnichannel quick reply template by id.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        Guid id,
        CancellationToken ct = default)
    {
        QuickReplyScope scope = QuickReplyScope.Personal;
        lock (_lock)
        {
            if (_snapshots.TryGetValue(id, out QuickReplySnapshot? loaded))
            {
                scope = loaded.Scope;
            }
        }

        OmnichannelPermissionSet permissions = _state.OmnichannelPermissions;
        bool allowed = scope == QuickReplyScope.Organization
            ? permissions.CanManageSharedQuickReplies
            : permissions.CanHandle;
        if (id == Guid.Empty || !allowed)
        {
            return (id == Guid.Empty ? OpStatus.Invalid : OpStatus.Forbidden, this.CurrentQuickReplies());
        }

        OpStatus status = await SocketCallGuard.StatusAsync(() => _socket.DeleteQuickReplyTemplateAsync(id, ct)).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, this.CurrentQuickReplies());
        }

        if (await this.RefreshQuickRepliesAsync(ct).ConfigureAwait(false) != OpStatus.Ok)
        {
            lock (_lock)
            {
                _ = _snapshots.Remove(id);
                _view = [.. _view.Where(q => q.Id != id)];
            }
        }

        return (OpStatus.Ok, this.CurrentQuickReplies());
    }

    private void MergeSavedQuickReply(QuickReplySnapshot draft, Guid savedId)
    {
        Guid id = draft.Id != Guid.Empty ? draft.Id : savedId;
        QuickReplySnapshot saved = draft with { Id = id };
        QuickReplyTemplate template = new(id, saved.Scope, saved.Shortcut, saved.Title, saved.Body, true);
        lock (_lock)
        {
            _snapshots[id] = saved;
            List<QuickReplyTemplate> view = [.. _view];
            int index = view.FindIndex(q => q.Id == id);
            if (index >= 0)
            {
                view[index] = template;
            }
            else
            {
                view.Add(template);
            }

            _view = view;
        }
    }

    private IReadOnlyList<QuickReplyTemplate> CurrentQuickReplies()
    {
        lock (_lock)
        {
            return _view;
        }
    }

    private async Task<OpStatus> RefreshQuickRepliesAsync(CancellationToken ct)
    {
        ListQuickRepliesOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.ListQuickRepliesAsync(ct),
            new ListQuickRepliesOutcome(OpStatus.Fault, [])).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return outcome.Status;
        }

        Dictionary<Guid, QuickReplySnapshot> map = new(outcome.QuickReplies.Count);
        List<QuickReplyTemplate> view = new(outcome.QuickReplies.Count);
        for (int i = 0; i < outcome.QuickReplies.Count; i++)
        {
            QuickReplySnapshot s = outcome.QuickReplies[i];
            map[s.Id] = s;
            bool isMine = s.Scope == QuickReplyScope.Personal || s.OwnerMemberId == _state.Account.MemberId;
            view.Add(new QuickReplyTemplate(s.Id, s.Scope, s.Shortcut, s.Title, s.Body, isMine));
        }

        lock (_lock)
        {
            _snapshots = map;
            _view = view;
        }

        return OpStatus.Ok;
    }

    /// <summary>Handles the server hint that a quick-reply catalog changed: relists and raises <see cref="QuickRepliesChanged"/>.</summary>
    internal void OnChangedHint(QuickReplyScope scope)
    {
        _ = scope;
        _ = this.RelistQuickRepliesAsync();
    }

    private async Task RelistQuickRepliesAsync()
    {
        if (_state.IsDisposed || !_state.OmnichannelPermissions.CanRead)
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
