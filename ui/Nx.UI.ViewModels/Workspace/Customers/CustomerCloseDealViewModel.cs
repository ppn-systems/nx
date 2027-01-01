// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The question a board asks before a deal counts as won or lost: the amount, or the reason. Nothing is sent before it is
/// answered. After "not now" it offers the reminder of the care card.
/// </summary>
public sealed partial class CustomerCloseDealViewModel : ObservableObject
{
    private readonly ICustomerCareClient? _client;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _canChooseMember;
    private readonly HashSet<Guid> _busy;
    private readonly Action<CustomerDeal> _closed;
    private readonly Action<Guid, CustomerTask?> _reminded;
    private readonly Action<string, string> _tell;
    private readonly CustomerAmountOffers _offers;

    // The deal the dialog was opened on; a colleague's change of it closes the dialog.
    private (Guid ContactId, Guid ConversationId, string Name, CustomerDeal Deal)? _asked;
    private (Guid ContactId, Guid ConversationId, string Name)? _remind;
    private string _filled = string.Empty;
    private string _noticeKey = string.Empty;
    private int _generation;
    private bool _writing;

    internal CustomerCloseDealViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        Func<bool> canChooseMember,
        HashSet<Guid> busy,
        Action<CustomerDeal> closed,
        Action<Guid, CustomerTask?> reminded,
        Action<string, string> tell,
        Func<Guid, DateTimeOffset, bool> isReplyClosedAt)
    {
        _client = session.CustomerCareClient;
        _loc = localization;
        _canChooseMember = canChooseMember;
        _busy = busy;
        _closed = closed;
        _reminded = reminded;
        _tell = tell;
        _offers = new CustomerAmountOffers(localization);
        this.TaskForm = new CustomerTaskFormViewModel(
            session, localization, time, this.SaveReminderAsync, at => _remind is { } held && isReplyClosedAt(held.ConversationId, at));
        this.TaskForm.PropertyChanged += (_, e) =>
        {
            // The form was answered or dismissed: the dialog is done.
            if (e.PropertyName == nameof(CustomerTaskFormViewModel.IsOpen) && !this.TaskForm.IsOpen && this.IsReminding)
            {
                this.Close();
            }
        };
    }

    /// <summary>The reminder after "not now".</summary>
    public CustomerTaskFormViewModel TaskForm { get; }

    /// <summary>True while the dialog is on screen.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>True while the amount is asked.</summary>
    [ObservableProperty]
    public partial bool IsWinning { get; private set; }

    /// <summary>True while the reason is asked.</summary>
    [ObservableProperty]
    public partial bool IsLosing { get; private set; }

    /// <summary>True while the reminder is offered.</summary>
    [ObservableProperty]
    public partial bool IsReminding { get; private set; }

    /// <summary>The outcome and the customer.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The amount being typed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmWonCommand))]
    public partial string AmountInput { get; set; } = string.Empty;

    /// <summary>What the typed digits may mean.</summary>
    public ObservableRangeList<CustomerAmountRow> AmountSuggestions => _offers.Rows;

    /// <summary>The five reasons.</summary>
    public ObservableRangeList<CustomerChoice> Reasons { get; } = [];

    /// <summary>One line about a write that did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Notice"/> is shown.</summary>
    public bool HasNotice => this.Notice.Length > 0;

    /// <summary>A pasted amount that could not be taken as it is left the field alone.</summary>
    public void RefuseAmount() => this.SetNotice("CareAmountRefused");

    internal void Open(DealOutcome outcome, Guid contactId, Guid conversationId, string name, CustomerDeal deal)
    {
        this.Close();
        _asked = (contactId, conversationId, name, deal);
        this.IsWinning = outcome == DealOutcome.Won;
        this.IsLosing = !this.IsWinning;
        _filled = CustomerCareText.Amount(deal.Amount);
        this.AmountInput = _filled;
        this.Reasons.ReplaceAll(_offers.Reasons());
        this.ShowTexts();
        this.IsOpen = true;
    }

    internal void Close()
    {
        _generation++;
        _asked = null;
        _remind = null;
        _writing = false;
        this.CancelCommand.NotifyCanExecuteChanged();
        this.IsReminding = false;
        this.IsWinning = false;
        this.IsLosing = false;
        this.IsOpen = false;
        this.AmountInput = _filled = string.Empty;
        _offers.Forget();
        this.SetNotice(string.Empty);
        this.Title = string.Empty;
        this.TaskForm.Close();
    }

    /// <summary>A colleague changed the deal under the dialog.</summary>
    internal void OnDeal(CustomerDeal deal)
    {
        if (_writing || _asked is not { } asked || deal.DealId != asked.Deal.DealId || deal.Version <= asked.Deal.Version)
        {
            return;
        }

        this.Close();
        _tell(asked.Name, "CareStale");
    }

    internal void OnConversationGone(Guid conversationId)
    {
        if ((_asked?.ConversationId ?? _remind?.ConversationId) == conversationId)
        {
            this.Close();
        }
    }

    internal void ShowTexts()
    {
        string name = _asked?.Name ?? _remind?.Name ?? string.Empty;
        this.Title = name.Length == 0 ? string.Empty : _loc.Format(this.IsLosing || this.IsReminding ? "CustomerCloseLostTitleFormat" : "CustomerCloseWonTitleFormat", name);
        this.Notice = _noticeKey.Length == 0 ? string.Empty : _loc.Get(_noticeKey);
        if (this.Reasons.Count > 0)
        {
            this.Reasons.ReplaceAll(_offers.Reasons());
        }

        if (this.TaskForm.IsOpen)
        {
            this.TaskForm.Refill();
        }
    }

    partial void OnAmountInputChanged(string value) => _offers.Show(value, _filled);

    [RelayCommand]
    private void UseAmount(CustomerAmountRow? row)
    {
        if (row is not null)
        {
            this.AmountInput = _offers.Pick(row);
        }
    }

    private bool CanConfirmWon => CustomerCareText.ParseAmount(this.AmountInput) is not null;

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanConfirmWon))]
    private Task ConfirmWonAsync()
    {
        if (!this.IsWinning || _asked is not { } asked || CustomerCareText.ParseAmount(this.AmountInput) is not { } amount)
        {
            return Task.CompletedTask;
        }

        return this.WriteAsync(client => client.WinDealAsync(asked.Deal.DealId, asked.Deal.Version, amount), reason: null);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task LoseAsync(CustomerChoice? reason)
    {
        if (!this.IsLosing || _asked is not { } asked || reason?.Value is not DealLostReason why)
        {
            return Task.CompletedTask;
        }

        return this.WriteAsync(client => client.LoseDealAsync(asked.Deal.DealId, asked.Deal.Version, why), why);
    }

    // While a write runs the dialog stays: its answer is the only word the writer may get.
    private bool CanCancel => !_writing;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => this.Close();

    private async Task WriteAsync(Func<ICustomerCareClient, Task<CustomerDealWriteOutcome>> write, DealLostReason? reason)
    {
        if (_asked is not { } asked)
        {
            return;
        }

        if (!_busy.Add(asked.ContactId))
        {
            this.SetNotice("CareBusy");
            return;
        }

        _writing = true;
        this.CancelCommand.NotifyCanExecuteChanged();
        int generation = _generation;
        this.SetNotice(string.Empty);
        CustomerDealWriteOutcome answer = await SessionCallGuard
            .RunAsync(() => write(_client!), new CustomerDealWriteOutcome(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        _ = _busy.Remove(asked.ContactId);

        // Closed meanwhile, as when the right to read went: the answer is dropped.
        if (generation != _generation)
        {
            return;
        }

        _writing = false;
        this.CancelCommand.NotifyCanExecuteChanged();
        if (answer.Status == OpStatus.Ok && answer.Deal is { } closed)
        {
            // This answer is the member's own change, not a colleague's.
            _asked = null;
            _closed(closed);
            if (reason != DealLostReason.NotNow)
            {
                this.Close();
                return;
            }

            _remind = (asked.ContactId, asked.ConversationId, asked.Name);
            this.IsLosing = false;
            this.IsReminding = true;
            this.TaskForm.Open(_canChooseMember(), preset: this.TaskForm.MorningIn(CustomerAmountOffers.NotNowFollowUpDays));
            return;
        }

        if (answer.Status is OpStatus.Stale or OpStatus.Conflict or OpStatus.Forbidden or OpStatus.NotFound)
        {
            this.Close();
            _tell(asked.Name, answer.Status is OpStatus.Forbidden ? "CareForbidden" : answer.Status is OpStatus.NotFound ? "CareWriteFailed" : "CareStale");
            if (answer.Deal is { } now)
            {
                _closed(now);
            }

            return;
        }

        this.SetNotice("CareWriteFailed");
    }

    private async Task SaveReminderAsync(CustomerTaskDraft draft)
    {
        if (_remind is not { } held || !_busy.Add(held.ContactId))
        {
            return;
        }

        int generation = _generation;
        CustomerTaskWriteOutcome answer = await SessionCallGuard
            .RunAsync(
                () => held.ConversationId == Guid.Empty
                    ? _client!.SetContactTaskAsync(held.ContactId, draft)
                    : _client!.SetTaskAsync(held.ConversationId, draft),
                new CustomerTaskWriteOutcome(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        _ = _busy.Remove(held.ContactId);
        if (generation != _generation)
        {
            return;
        }

        if (answer.Status != OpStatus.Ok)
        {
            this.SetNotice("CareWriteFailed");
            return;
        }

        _reminded(held.ContactId, answer.Open);
        this.Close();
    }

    private void SetNotice(string key)
    {
        _noticeKey = key;
        this.Notice = key.Length == 0 ? string.Empty : _loc.Get(key);
    }
}
