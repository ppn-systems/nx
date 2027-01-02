// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

/// <summary>Step of the friend request dialog.</summary>
public enum FriendRequestPhase
{
    /// <summary>Waiting for a phone number.</summary>
    Input,

    /// <summary>A lookup is running.</summary>
    Searching,

    /// <summary>A user was found and waits for the send decision.</summary>
    Found,

    /// <summary>A friend request is being sent.</summary>
    Sending,

    /// <summary>The friend request was sent.</summary>
    Sent,

    /// <summary>The lookup found nobody.</summary>
    NotFound,

    /// <summary>The last step failed; <see cref="ChannelFriendRequestDialogViewModel.StatusText"/> says why.</summary>
    Failed,
}

/// <summary>A channel account a friend request can be sent from.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="Name">What the member knows it by; never an id.</param>
public sealed record FriendRequestAccountOption(Guid AccountId, string Name);

/// <summary>
/// Dialog that looks up one user by phone, sends a friend request and withdraws requests sent in this session.
/// The phone number lives only in <see cref="PhoneInput"/> and is cleared as soon as it is no longer needed; nothing
/// here is persisted, logged or formatted into text.
/// </summary>
public sealed partial class ChannelFriendRequestDialogViewModel : ObservableObject, IDisposable
{
    private const int MaxSentRequests = 20;

    private readonly IOmnichannelWorkspaceSession _session;
    private readonly IChannelAccountWorkspaceSession _accounts;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _rooms;
    private readonly Func<bool> _isConversationShown;
    private CancellationTokenSource? _operation;
    private int _numbered;
    private Guid _account;
    private Guid _openedFor;
    private Guid _lookupId;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="ChannelFriendRequestDialogViewModel"/>.</summary>
    /// <param name="session">Workspace session; its friend request client is read at use time.</param>
    /// <param name="accounts">Names the channel account.</param>
    /// <param name="loc">Localized resource accessor.</param>
    /// <param name="time">Clock used by the poll.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="findRoom">Reads a conversation from the list.</param>
    /// <param name="permissions">Reads the granted omnichannel permissions.</param>
    /// <param name="rooms">Reads the conversations the client holds.</param>
    /// <param name="isConversationShown">Reads whether the active room is on screen.</param>
    public ChannelFriendRequestDialogViewModel(
        IOmnichannelWorkspaceSession session,
        IChannelAccountWorkspaceSession accounts,
        LocalizationService loc,
        TimeProvider time,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<OmnichannelPermissionSet> permissions,
        Func<IReadOnlyList<ConversationRoomItem>> rooms,
        Func<bool> isConversationShown)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(isConversationShown);
        _session = session;
        _accounts = accounts;
        _loc = loc;
        _time = time;
        _room = room;
        _findRoom = findRoom;
        _permissions = permissions;
        _rooms = rooms;
        _isConversationShown = isConversationShown;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>The phone number being typed. The only place the phone lives; cleared as soon as it is not needed.</summary>
    [ObservableProperty]
    public partial string PhoneInput { get; set; } = string.Empty;

    /// <summary>Optional greeting; empty means the provider default.</summary>
    [ObservableProperty]
    public partial string GreetingInput { get; set; } = string.Empty;

    /// <summary>Current step.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindCommand), nameof(SendCommand))]
    public partial FriendRequestPhase Phase { get; set; }

    /// <summary>Display name of the found user.</summary>
    [ObservableProperty]
    public partial string FoundName { get; set; } = string.Empty;

    /// <summary>Initials of the found user (the wire carries no avatar).</summary>
    [ObservableProperty]
    public partial string FoundInitials { get; set; } = string.Empty;

    /// <summary>Localized outcome text; empty when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Localized progress text while <see cref="IsBusy"/>.</summary>
    [ObservableProperty]
    public partial string BusyText { get; set; } = string.Empty;

    /// <summary>True after the server answered that the feature is switched off; until the dialog closes.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindCommand), nameof(SendCommand))]
    public partial bool IsUnavailable { get; set; }

    /// <summary>True while a call or poll is running.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindCommand), nameof(SendCommand), nameof(WithdrawCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>True while the dialog was opened from the list, so that it belongs to no conversation.</summary>
    [ObservableProperty]
    public partial bool IsFromList { get; set; }

    /// <summary>The account the request goes from when the dialog belongs to no conversation; null until picked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountName))]
    public partial FriendRequestAccountOption? SelectedAccount { get; set; }

    /// <summary>Name of the picked account; empty until one is picked.</summary>
    public string AccountName => this.SelectedAccount?.Name ?? string.Empty;

    /// <summary>The accounts to pick from when the dialog was opened from the list.</summary>
    public ObservableCollection<FriendRequestAccountOption> Accounts { get; } = [];

    /// <summary>Gets a value indicating whether the member has more than one account to pick from.</summary>
    public bool IsAccountChoiceVisible => this.Accounts.Count > 1;

    /// <summary>Gets a value indicating whether the only account is named instead of offered.</summary>
    public bool IsAccountNameVisible => this.Accounts.Count == 1;

    /// <summary>Friend requests sent in this session (newest first, at most 20, in memory only).</summary>
    public ObservableCollection<SentFriendRequest> SentRequests { get; } = [];

    /// <summary>Gets a value indicating whether <see cref="StatusText"/> has text.</summary>
    public bool HasStatusText => this.StatusText.Length > 0;

    /// <summary>Gets a value indicating whether any request was sent in this session.</summary>
    public bool HasSentRequests => this.SentRequests.Count > 0;

    /// <summary>Gets a value indicating whether the phone box is shown.</summary>
    public bool IsPhoneEntryVisible => this.Phase is FriendRequestPhase.Input or FriendRequestPhase.NotFound or FriendRequestPhase.Failed or FriendRequestPhase.Sent;

    /// <summary>Gets a value indicating whether the found-user card is shown.</summary>
    public bool IsFoundVisible => this.Phase is FriendRequestPhase.Found;

    /// <summary>Gets a value indicating whether the entry may be offered for the active room.</summary>
    public bool CanOpen => FriendRequestAvailability.CanOffer(_room.ActiveRoom, _permissions())
        && !(this.HasWaitingInvite?.Invoke(_room.ActiveRoom!.RoomId) ?? false);

    // A person whose own request waits for an answer is not asked in turn.
    internal Func<Guid, bool>? HasWaitingInvite { get; init; }

    /// <summary>Raises the entry of the open conversation again: a card there was shown or answered.</summary>
    internal void NotifyCardChanged() => this.OnPropertyChanged(nameof(this.CanOpen));

    /// <summary>Gets a value indicating whether the list may offer the entry: some account can send a request.</summary>
    public bool CanOpenFromList => this.ReachableAccounts().Count > 0;

    /// <summary>
    /// Re-evaluates <see cref="CanOpen"/> and <see cref="CanOpenFromList"/> after the room, the conversations or the
    /// permissions changed, and closes a dialog opened from the list whose account can no longer be reached.
    /// </summary>
    public void NotifyAvailabilityChanged()
    {
        this.OnPropertyChanged(nameof(this.CanOpen));
        this.OnPropertyChanged(nameof(this.CanOpenFromList));
        if (!this.IsOpen || !this.IsFromList)
        {
            return;
        }

        IReadOnlyList<Guid> reachable = this.ReachableAccounts();
        if (reachable.Count == 0 || (_account != Guid.Empty && !reachable.Contains(_account)))
        {
            this.Close();
            return;
        }

        this.ShowAccounts(reachable);
    }

    /// <summary>Clears the phone and every other in-memory trace, and cancels the running operation.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        this.ResetSession();
    }

    [RelayCommand]
    private void Open()
    {
        if (_disposed || !this.CanOpen || _room.ActiveRoom is not { } room)
        {
            return;
        }

        this.ResetSession();
        this.IsFromList = false;
        _account = room.ChannelAccountId;
        _openedFor = room.RoomId;
        this.IsOpen = true;
    }

    [RelayCommand]
    private void OpenFromList()
    {
        IReadOnlyList<Guid> reachable = this.ReachableAccounts();
        if (_disposed || reachable.Count == 0)
        {
            return;
        }

        this.ResetSession();
        this.IsFromList = true;
        _openedFor = Guid.Empty;
        this.ShowAccounts(reachable);

        // With several accounts, only the conversation on screen says which one is meant.
        if (this.SelectedAccount is null && _isConversationShown())
        {
            this.SelectedAccount = this.Accounts.FirstOrDefault(option => option.AccountId == _room.ActiveRoom?.ChannelAccountId);
        }

        this.IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        this.ResetSession();
        this.IsOpen = false;
    }

    [RelayCommand(CanExecute = nameof(CanFind), AllowConcurrentExecutions = false)]
    private async Task FindAsync()
    {
        IChannelFriendRequestClient client = _session.FriendRequestClient;
        if (this.IsBusy || this.IsUnavailable || _disposed)
        {
            return;
        }

        string typed = this.PhoneInput.Trim();
        if (typed.Length == 0)
        {
            this.SetStatus(FriendRequestOutcomeText.KeyForStart(OpStatus.Invalid, ChannelFriendRequestRefusal.InvalidPhone));
            return;
        }

        if (this.RefuseWhenNoLongerOffered())
        {
            return;
        }

        CancellationToken ct = this.BeginOperation(_loc.FriendRequestSearching);
        this.SetStatus(string.Empty);
        this.ClearFound();
        this.Phase = FriendRequestPhase.Searching;
        try
        {
            ChannelFriendRequestStart start = await client.FindByPhoneAsync(_account, typed, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (start.Status != OpStatus.Ok)
            {
                this.ApplyStartRefusal(start, FriendRequestPhase.Failed);
                return;
            }

            ChannelFriendRequestPoll? poll = await ChannelFriendRequestPoller.WaitAsync(client, start.RequestId, _time, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            this.ApplyLookupPoll(poll, start.RequestId);
        }
        catch (OperationCanceledException)
        {
            // Closed or disposed: nothing is written afterwards.
        }
        finally
        {
            this.EndOperation(ct);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSend), AllowConcurrentExecutions = false)]
    private async Task SendAsync()
    {
        IChannelFriendRequestClient client = _session.FriendRequestClient;
        if (this.IsBusy || this.IsUnavailable || _disposed || this.Phase != FriendRequestPhase.Found || _lookupId == Guid.Empty)
        {
            return;
        }

        if (this.RefuseWhenNoLongerOffered())
        {
            return;
        }

        string greeting = this.GreetingInput.Trim();
        if (greeting.Length > FriendRequestAvailability.MaxGreetingChars)
        {
            greeting = greeting[..FriendRequestAvailability.MaxGreetingChars];
        }

        Guid lookupId = _lookupId;
        this.PhoneInput = string.Empty;
        CancellationToken ct = this.BeginOperation(_loc.FriendRequestSending);
        this.SetStatus(string.Empty);
        this.Phase = FriendRequestPhase.Sending;
        try
        {
            ChannelFriendRequestStart start = await StartChangeAsync(client.SendAsync(_account, lookupId, greeting, ct)).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (start.Status != OpStatus.Ok)
            {
                if (start is { Status: OpStatus.Fault, Refusal: ChannelFriendRequestRefusal.None })
                {
                    // It may have arrived: no Send button stays behind to send it a second time.
                    this.EndSendWithout(FriendRequestOutcomeText.KeyForChangeStart(start.Status, start.Refusal, withdrawal: false));
                }
                else if (start.Refusal == ChannelFriendRequestRefusal.LookupMissing)
                {
                    this.ApplyStartRefusal(start, FriendRequestPhase.Input);
                    this.ClearFound();
                }
                else
                {
                    this.ApplyStartRefusal(start, FriendRequestPhase.Found);
                }

                return;
            }

            ChannelFriendRequestPoll? poll = await ChannelFriendRequestPoller.WaitAsync(client, start.RequestId, _time, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            this.ApplySendPoll(poll, start.RequestId);
        }
        catch (OperationCanceledException)
        {
            // Closed or disposed: nothing is written afterwards.
        }
        finally
        {
            this.EndOperation(ct);
        }
    }

    [RelayCommand(CanExecute = nameof(CanWithdraw), AllowConcurrentExecutions = false)]
    private async Task WithdrawAsync(SentFriendRequest? item)
    {
        IChannelFriendRequestClient client = _session.FriendRequestClient;
        if (item is null || this.IsBusy || _disposed)
        {
            return;
        }

        CancellationToken ct = this.BeginOperation(_loc.FriendRequestWithdrawing);
        this.SetStatus(string.Empty);
        try
        {
            ChannelFriendRequestStart start = await StartChangeAsync(client.UndoAsync(item.ChannelAccountId, item.RequestId, ct)).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (start.Status != OpStatus.Ok)
            {
                this.SetStatus(FriendRequestOutcomeText.KeyForChangeStart(start.Status, start.Refusal, withdrawal: true));
                this.MarkUnavailableIfSwitchedOff(start);
                if (start.Refusal == ChannelFriendRequestRefusal.UndoTargetMissing)
                {
                    this.RemoveSent(item);
                }

                return;
            }

            ChannelFriendRequestPoll? poll = await ChannelFriendRequestPoller.WaitAsync(client, start.RequestId, _time, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (poll is { Status: OpStatus.Ok, RequestStatus: ChannelFriendRequestStatus.Withdrawn })
            {
                this.RemoveSent(item);
                this.StatusText = _loc.FriendRequestWithdrawnNotice;
            }
            else
            {
                this.SetStatus(FriendRequestOutcomeText.KeyForChangePoll(poll, withdrawal: true));
            }
        }
        catch (OperationCanceledException)
        {
            // Closed or disposed: nothing is written afterwards.
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                this.PhoneInput = string.Empty;
            }

            this.EndOperation(ct);
        }
    }

    private IReadOnlyList<Guid> ReachableAccounts()
        => FriendRequestAvailability.Accounts(_rooms(), _permissions());

    // Only what changed is touched: a list that is filled again would drop the picked account.
    private void ShowAccounts(IReadOnlyList<Guid> reachable)
    {
        for (int i = this.Accounts.Count - 1; i >= 0; i--)
        {
            if (!reachable.Contains(this.Accounts[i].AccountId))
            {
                this.Accounts.RemoveAt(i);
            }
        }

        foreach (Guid accountId in reachable)
        {
            if (this.Accounts.All(option => option.AccountId != accountId))
            {
                _numbered++;
                string? name = _accounts.FindChannelAccountName(accountId);
                this.Accounts.Add(new FriendRequestAccountOption(
                    accountId,
                    string.IsNullOrWhiteSpace(name) ? _loc.Format(nameof(LocalizationService.FriendRequestAccountNumbered), _numbered) : name));
            }
        }

        this.OnPropertyChanged(nameof(this.IsAccountChoiceVisible));
        this.OnPropertyChanged(nameof(this.IsAccountNameVisible));

        // One account needs no choice, also when it is what is left of several.
        if (this.Accounts.Count == 1)
        {
            this.SelectedAccount = this.Accounts[0];
        }
    }

    // True when the conversation or the account the dialog was opened for no longer offers a request: nothing is sent.
    private bool RefuseWhenNoLongerOffered()
    {
        bool offered = this.IsFromList
            ? this.ReachableAccounts().Contains(_account)
            : FriendRequestAvailability.CanOffer(_findRoom(_openedFor), _permissions());
        if (offered)
        {
            return false;
        }

        this.PhoneInput = string.Empty;
        this.ClearFound();
        this.SetStatus(FriendRequestOutcomeText.KeyForStart(OpStatus.Forbidden, ChannelFriendRequestRefusal.None));
        this.Phase = FriendRequestPhase.Failed;
        return true;
    }

    private bool CanFind() => _account != Guid.Empty && !this.IsBusy && !this.IsUnavailable && this.Phase != FriendRequestPhase.Found;

    // What one account found is never sent from another. The choice is disabled while a call runs.
    partial void OnSelectedAccountChanged(FriendRequestAccountOption? value)
    {
        Guid picked = value?.AccountId ?? Guid.Empty;
        if (!this.IsFromList || picked == _account)
        {
            return;
        }

        _account = picked;
        this.ClearFound();
        this.GreetingInput = string.Empty;

        // The switch is off for every account: the text that says so stays with the disabled button.
        if (!this.IsUnavailable)
        {
            this.StatusText = string.Empty;
        }

        this.Phase = FriendRequestPhase.Input;
        this.FindCommand.NotifyCanExecuteChanged();
    }

    private bool CanSend() => !this.IsBusy && !this.IsUnavailable && this.Phase == FriendRequestPhase.Found;

    private bool CanWithdraw(SentFriendRequest? item) => item is not null && !this.IsBusy;

    partial void OnStatusTextChanged(string value) => this.OnPropertyChanged(nameof(this.HasStatusText));

    partial void OnPhaseChanged(FriendRequestPhase value)
    {
        this.OnPropertyChanged(nameof(this.IsPhoneEntryVisible));
        this.OnPropertyChanged(nameof(this.IsFoundVisible));
    }

    partial void OnPhoneInputChanged(string value)
    {
        if (value.Length > FriendRequestAvailability.MaxPhoneChars)
        {
            this.PhoneInput = value[..FriendRequestAvailability.MaxPhoneChars];
        }
    }

    partial void OnGreetingInputChanged(string value)
    {
        if (value.Length > FriendRequestAvailability.MaxGreetingChars)
        {
            this.GreetingInput = value[..FriendRequestAvailability.MaxGreetingChars];
        }
    }

    private CancellationToken BeginOperation(string busyText)
    {
        this.CancelOperation();
        _operation = new CancellationTokenSource();
        this.BusyText = busyText;
        this.IsBusy = true;
        return _operation.Token;
    }

    private void EndOperation(CancellationToken ct)
    {
        if (!ct.IsCancellationRequested)
        {
            this.IsBusy = false;
            this.BusyText = string.Empty;
        }
    }

    private void CancelOperation()
    {
        CancellationTokenSource? operation = _operation;
        _operation = null;
        if (operation is not null)
        {
            try
            {
                operation.Cancel();
            }
            finally
            {
                operation.Dispose();
            }
        }
    }

    private void ResetSession()
    {
        this.CancelOperation();
        this.PhoneInput = string.Empty;
        this.GreetingInput = string.Empty;
        this.ClearFound();
        this.StatusText = string.Empty;
        this.BusyText = string.Empty;
        this.IsBusy = false;
        this.IsUnavailable = false;
        this.Phase = FriendRequestPhase.Input;
        _account = Guid.Empty;
        _numbered = 0;
        this.SelectedAccount = null;
        this.Accounts.Clear();
    }

    private void ClearFound()
    {
        _lookupId = Guid.Empty;
        this.FoundName = string.Empty;
        this.FoundInitials = string.Empty;
    }

    private void SetStatus(string key) => this.StatusText = key.Length == 0 ? string.Empty : _loc.Get(key);

    // A send or a withdrawal that got no answer may have arrived, like one that faulted.
    private static async Task<ChannelFriendRequestStart> StartChangeAsync(Task<ChannelFriendRequestStart> call)
    {
        try
        {
            return await call.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return new ChannelFriendRequestStart(OpStatus.Fault, ChannelFriendRequestRefusal.None, Guid.Empty);
        }
    }

    private static string PollKey(ChannelFriendRequestPoll? poll)
        => poll is null
            ? nameof(LocalizationService.FriendRequestExpired)
            : poll.Status != OpStatus.Ok
                ? FriendRequestOutcomeText.KeyForStart(poll.Status, ChannelFriendRequestRefusal.None)
                : FriendRequestOutcomeText.KeyForPoll(poll.RequestStatus, poll.ErrorCode);

    private void MarkUnavailableIfSwitchedOff(ChannelFriendRequestStart start)
    {
        if (start.Status == OpStatus.Unavailable || start.Refusal == ChannelFriendRequestRefusal.KillSwitchOff)
        {
            this.IsUnavailable = true;
            this.SetStatus(nameof(LocalizationService.FriendRequestUnavailable));
        }
    }

    private void ApplyStartRefusal(ChannelFriendRequestStart start, FriendRequestPhase phase)
    {
        this.SetStatus(FriendRequestOutcomeText.KeyForStart(start.Status, start.Refusal));
        this.MarkUnavailableIfSwitchedOff(start);
        if (start.Refusal != ChannelFriendRequestRefusal.InvalidPhone && phase != FriendRequestPhase.Found)
        {
            this.PhoneInput = string.Empty;
        }

        this.Phase = start.Refusal == ChannelFriendRequestRefusal.InvalidPhone ? FriendRequestPhase.Input : phase;
    }

    private void ApplyLookupPoll(ChannelFriendRequestPoll? poll, Guid lookupRequestId)
    {
        if (poll is { Status: OpStatus.Ok, RequestStatus: ChannelFriendRequestStatus.Found })
        {
            _lookupId = lookupRequestId;
            this.FoundName = poll.DisplayName;
            this.FoundInitials = VietnameseTextFolder.ExtractInitials(poll.DisplayName);
            this.PhoneInput = string.Empty;
            this.Phase = FriendRequestPhase.Found;
            return;
        }

        bool keepPhone = poll is { Status: OpStatus.Ok, RequestStatus: ChannelFriendRequestStatus.NotFound };
        if (!keepPhone)
        {
            this.PhoneInput = string.Empty;
        }

        this.SetStatus(PollKey(poll));
        this.Phase = keepPhone ? FriendRequestPhase.NotFound : FriendRequestPhase.Failed;
    }

    private void ApplySendPoll(ChannelFriendRequestPoll? poll, Guid sendRequestId)
    {
        if (poll is { Status: OpStatus.Ok, RequestStatus: ChannelFriendRequestStatus.Sent })
        {
            this.SentRequests.Insert(0, new SentFriendRequest(sendRequestId, _account, this.FoundName));
            while (this.SentRequests.Count > MaxSentRequests)
            {
                this.SentRequests.RemoveAt(this.SentRequests.Count - 1);
            }

            this.OnPropertyChanged(nameof(this.HasSentRequests));
            this.ClearFound();
            this.GreetingInput = string.Empty;
            this.StatusText = _loc.FriendRequestSentNotice;
            this.Phase = FriendRequestPhase.Sent;
            return;
        }

        this.EndSendWithout(FriendRequestOutcomeText.KeyForChangePoll(poll, withdrawal: false));
    }

    private void EndSendWithout(string key)
    {
        this.SetStatus(key);
        this.ClearFound();
        this.GreetingInput = string.Empty;
        this.Phase = FriendRequestPhase.Failed;
    }

    private void RemoveSent(SentFriendRequest item)
    {
        _ = this.SentRequests.Remove(item);
        this.OnPropertyChanged(nameof(this.HasSentRequests));
    }
}
