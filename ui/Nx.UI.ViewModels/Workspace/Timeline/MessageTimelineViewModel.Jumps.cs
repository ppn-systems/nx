// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Jumps to a message: which one is newest, what it highlights and the way back to the newest message.</summary>
public sealed partial class MessageTimelineViewModel
{
    private Guid _highlightedMessageId;
    private bool _jumped;
    private bool _far;
    private int _jumps;
    private int _leaves;

    /// <summary>Raised before a jump moves the view: what is laid out until then says nothing about the reader.</summary>
    public event Action? JumpStarted;

    /// <summary>
    /// True when the button back to the newest shows: messages arrived below the reader, a jump left them away from the
    /// end, or they are more than one screen above it.
    /// </summary>
    public bool ShowsFloatingPill => this.HasFloatingNewMessages || ((_jumped || _far) && !this.IsAtBottom);

    /// <summary>Updates scroll bottom state from the View's <c>ScrollChanged</c> handler.</summary>
    /// <param name="isAtBottom">True when the newest message is in view.</param>
    /// <param name="isFar">True when more than one screen of messages lies below the reader.</param>
    public void UpdateScrollAtBottom(bool isAtBottom, bool isFar = false)
    {
        if (isAtBottom)
        {
            this.SetJumped(false);
        }

        this.SetFar(isFar && !isAtBottom);
        _arrivals.UpdateScroll(isAtBottom);
    }

    // The room is left when another one is opened or none is, and when a phone goes back to the list.
    private void WatchForLeaving()
    {
        _room.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
            {
                _leaves++;
                this.Unhighlight();
                this.SetJumped(false);
                this.SetFar(false);
            }
        };
        _navigation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection)
                || (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen) && !_navigation.IsMobileConversationOpen))
            {
                _leaves++;
            }
        };
    }

    /// <summary>Makes a jump the newest one and ends the highlight; the result answers whether it still is.</summary>
    internal Func<bool> BeginJump()
    {
        int jump = ++_jumps;
        this.Unhighlight();
        return () => jump == _jumps;
    }

    /// <summary>The result answers whether no newer jump started and the room was not left since this call.</summary>
    internal Func<bool> WatchJump()
    {
        int jump = _jumps;
        int leaves = _leaves;
        return () => jump == _jumps && leaves == _leaves;
    }

    /// <summary>Jumps to a message the timeline holds; one it does not hold changes nothing.</summary>
    internal void JumpToMessage(Guid targetMessageId)
    {
        _ = this.BeginJump();
        _ = this.TryJumpToMessage(targetMessageId);
    }

    internal bool TryJumpToMessage(Guid targetMessageId)
    {
        this.ShowStaleRows();
        ITimelineMessageRow? msg = targetMessageId == Guid.Empty
            ? null
            : this.TimelineEntries.OfType<ITimelineMessageRow>().FirstOrDefault(m => m.MessageId == targetMessageId);
        if (msg is null)
        {
            return false;
        }

        if (_navigation.IsCompactLayout)
        {
            _navigation.IsMobileDetailsOpen = false;
        }

        this.Unhighlight();
        _highlightedMessageId = targetMessageId;
        msg.IsHighlighted = true;
        this.SetJumped(true);
        this.JumpStarted?.Invoke();
        this.ScrollToEntryRequested?.Invoke((TimelineEntryViewModel)msg);
        return true;
    }

    /// <summary>Jumps to a quoted or pinned message, asking for the page around it when it is not on screen.</summary>
    internal void JumpToReferencedMessage(Guid targetMessageId) => _ = this.JumpToReferencedMessageAsync(targetMessageId);

    private async Task JumpToReferencedMessageAsync(Guid messageId)
    {
        if (messageId == Guid.Empty)
        {
            return;
        }

        _ = this.BeginJump();
        Guid roomId = _room.ActiveRoomId;
        // A customer conversation has no history to ask around, and an overseen room keeps its own audited read.
        if (this.TryJumpToMessage(messageId)
            || _cache.FindRoom(roomId) is not { IsOverseeReadOnly: false, ExternalChannel: null, Section: not WorkspaceSection.Omnichannel })
        {
            return;
        }

        Func<bool> stays = this.WatchJump();
        bool gone = false;
        _ = await _actionBanner.RunAsync(
            async () =>
            {
                try
                {
                    (OpStatus status, gone) = await this.Intake.LoadAroundAsync(roomId, messageId, stays, () => this.TryJumpToMessage(messageId)).ConfigureAwait(true);
                    return status;
                }
                catch (Exception ex) when (SessionCallGuard.IsFailure(ex) && !stays())
                {
                    SessionCallGuard.Record(ex);
                    return OpStatus.Ok;
                }
            },
            _ => gone ? _loc.SearchMessageUnavailable : null).ConfigureAwait(true);
    }

    // The rows of a loaded window go in above the newest ones, so the reader is no longer at the end.
    private void LeaveEndForJump()
    {
        this.SetJumped(true);
        this.JumpStarted?.Invoke();
        _arrivals.IsAtBottom = false;
    }

    private void Unhighlight()
    {
        _highlightedMessageId = Guid.Empty;
        foreach (ITimelineMessageRow row in this.TimelineEntries.OfType<ITimelineMessageRow>())
        {
            row.IsHighlighted = false;
        }
    }

    private void SetFar(bool far)
    {
        if (_far != far)
        {
            _far = far;
            this.OnPropertyChanged(nameof(this.ShowsFloatingPill));
        }
    }

    private void SetJumped(bool jumped)
    {
        if (_jumped != jumped)
        {
            _jumped = jumped;
            this.OnPropertyChanged(nameof(this.ShowsFloatingPill));
        }
    }
}
