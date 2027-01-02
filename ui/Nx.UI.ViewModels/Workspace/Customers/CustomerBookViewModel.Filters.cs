// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Workspace.Filters;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>The filters and the order of the book. A choice applies at once; each is another question to the server.</summary>
public sealed partial class CustomerBookViewModel
{
    /// <summary>Most tags one question names.</summary>
    public const int MaxTags = 10;

    /// <summary>Most channel accounts one question names.</summary>
    public const int MaxAccounts = 20;

    // The five orders with their two directions; the order by last message has one.
    private static readonly (CustomerBookOrder Order, bool Ascending, string Key)[] s_orders =
    [
        (CustomerBookOrder.LastMessage, false, nameof(LocalizationService.BookOrderNewestMessage)),
        (CustomerBookOrder.Name, true, nameof(LocalizationService.BookOrderNameAz)),
        (CustomerBookOrder.Name, false, nameof(LocalizationService.BookOrderNameZa)),
        (CustomerBookOrder.TimesBought, false, nameof(LocalizationService.BookOrderBoughtMost)),
        (CustomerBookOrder.TimesBought, true, nameof(LocalizationService.BookOrderBoughtLeast)),
        (CustomerBookOrder.LastPurchase, false, nameof(LocalizationService.BookOrderPurchaseNew)),
        (CustomerBookOrder.LastPurchase, true, nameof(LocalizationService.BookOrderPurchaseOld)),
        (CustomerBookOrder.Added, false, nameof(LocalizationService.BookOrderAddedNew)),
        (CustomerBookOrder.Added, true, nameof(LocalizationService.BookOrderAddedOld)),
    ];

    private readonly HashSet<Guid> _tagIds = [];
    private readonly HashSet<Guid> _accountIds = [];
    private CustomerBookOrder _order;
    private bool _ascending;
    private Guid _stageId;
    private InboxPhoneFilter _phone;
    private CustomerBoughtFilter _bought;

    /// <summary>The orders.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> OrderChoices { get; } = [];

    /// <summary>All steps, then one for each.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> StepChoices { get; } = [];

    /// <summary>The tags.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> TagChoices { get; } = [];

    /// <summary>Either, with a phone, without.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> PhoneChoices { get; } = [];

    /// <summary>Either, bought, never.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> BoughtChoices { get; } = [];

    /// <summary>The channel accounts.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> AccountChoices { get; } = [];

    /// <summary>Who is in charge.</summary>
    public AssigneeFilterViewModel Assignee { get; }

    /// <summary>When the customer was added.</summary>
    public DateRangeFilter Dates { get; }

    /// <summary>Said at the two days when the last is before the first; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRangeNotice))]
    public partial string RangeNotice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="RangeNotice"/> is shown.</summary>
    public bool HasRangeNotice => this.RangeNotice.Length > 0;

    /// <summary>The word said when one tag or account too many was tapped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLimitNotice))]
    public partial string LimitNotice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="LimitNotice"/> is shown.</summary>
    public bool HasLimitNotice => this.LimitNotice.Length > 0;

    /// <summary>True when there are tags to choose.</summary>
    public bool HasTagChoices => this.TagChoices.Count > 0;

    /// <summary>True when there is more than one channel account to choose.</summary>
    public bool HasAccountChoices => this.AccountChoices.Count > 1;

    /// <summary>How many choices are set.</summary>
    public int ChoiceCount
        => (_stageId == Guid.Empty ? 0 : 1)
            + _tagIds.Count
            + (this.Assignee.IsSet ? 1 : 0)
            + (_phone == InboxPhoneFilter.Any ? 0 : 1)
            + _accountIds.Count
            + (_bought == CustomerBoughtFilter.Any ? 0 : 1)
            + (this.Dates.IsSet ? 1 : 0);

    /// <summary>True when a choice is set.</summary>
    public bool HasChoices => this.ChoiceCount > 0;

    /// <summary>The number on the filter button.</summary>
    public string ChoiceCountText => BadgeTextFormatter.FormatUnread(this.ChoiceCount);

    /// <summary>The filter button's name.</summary>
    public string FilterName
        => this.HasChoices ? _loc.Format(nameof(LocalizationService.BookFilterChosenName), this.ChoiceCount) : _loc.BookFilterButton;

    /// <summary>Head of the name column, with its direction for a screen reader.</summary>
    public string CustomerHeadName => this.HeadName(this.CustomerHead, CustomerBookOrder.Name);

    /// <summary>Head of the times-bought column.</summary>
    public string BoughtHeadName => this.HeadName(this.BoughtHead, CustomerBookOrder.TimesBought);

    /// <summary>Head of the last-purchase column.</summary>
    public string LastPurchaseHeadName => this.HeadName(this.LastPurchaseHead, CustomerBookOrder.LastPurchase);

    /// <summary>Head of the last-message column.</summary>
    public string LastMessageHeadName => this.HeadName(this.LastMessageHead, CustomerBookOrder.LastMessage);

    /// <summary>The mark of the direction beside the name head.</summary>
    public string NameArrow => this.Arrow(CustomerBookOrder.Name);

    /// <summary>The mark beside the times-bought head.</summary>
    public string BoughtArrow => this.Arrow(CustomerBookOrder.TimesBought);

    /// <summary>The mark beside the last-purchase head.</summary>
    public string LastPurchaseArrow => this.Arrow(CustomerBookOrder.LastPurchase);

    /// <summary>The mark beside the last-message head.</summary>
    public string LastMessageArrow => this.Arrow(CustomerBookOrder.LastMessage);

    /// <summary>Titles of the parts of the panel.</summary>
    public string OrderTitle => _loc.BookOrderTitle;

    /// <summary>Title of the steps.</summary>
    public string StepTitle => _loc.BookColumnStep;

    /// <summary>Title of the tags.</summary>
    public string TagsTitle => _loc.BookColumnTags;

    /// <summary>Title of the phone filter.</summary>
    public string PhoneTitle => _loc.BookColumnPhone;

    /// <summary>Title of the bought filter.</summary>
    public string BoughtTitle => _loc.BookColumnBought;

    /// <summary>Title of the channel accounts.</summary>
    public string AccountTitle => _loc.BookFilterAccount;

    /// <summary>Title of the dates.</summary>
    public string DateTitle => _loc.BookFilterAdded;

    /// <summary>Label of the first day.</summary>
    public string FromText => _loc.BookFromDate;

    /// <summary>Label of the last day.</summary>
    public string ToText => _loc.BookToDate;

    /// <summary>Text of the button that drops the filters.</summary>
    public string ClearText => _loc.BookClear;

    /// <summary>The question the filters, the order and the search ask.</summary>
    internal CustomerBookRequest BuildRequest()
    {
        (long from, long to) = this.Dates.Bounds();
        return new CustomerBookRequest
        {
            Text = this.SearchText.Trim(),
            StageId = _stageId,
            TagIds = [.. _tagIds],
            AssigneeMemberId = this.Assignee.AssigneeMemberId,
            Unassigned = this.Assignee.Unassigned,
            Phone = _phone,
            ChannelAccountIds = [.. _accountIds],
            Bought = _bought,
            AddedFromUnixMs = from,
            AddedToUnixMs = to,
            Order = _order,
            Ascending = _ascending,
        };
    }

    /// <summary>A head of the table was pressed: its order, or the other direction of it.</summary>
    [RelayCommand]
    private void OrderBy(CustomerBookOrder order)
    {
        // The order by last message is newest first only; a name starts at A, the rest at the most and the newest.
        bool ascending = order != CustomerBookOrder.LastMessage
            && (order == _order ? !_ascending : order == CustomerBookOrder.Name);
        this.ChangeOrder(order, ascending);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        if (!this.HasChoices && !this.Dates.IsChosen)
        {
            return;
        }

        this.ResetChoices();
        this.OnChoiceChanged();
    }

    private void ChangeOrder(CustomerBookOrder order, bool ascending)
    {
        if (order == _order && ascending == _ascending)
        {
            return;
        }

        _order = order;
        _ascending = ascending;
        this.ShowFilterChoices();
        this.ShowOrder();
        this.StartOver(keep: true);
    }

    private void DisposeFilters() => this.Assignee.StopPicking();

    private void ResetChoices()
    {
        _stageId = Guid.Empty;
        _tagIds.Clear();
        this.Assignee.Reset();
        _phone = InboxPhoneFilter.Any;
        _accountIds.Clear();
        _bought = CustomerBoughtFilter.Any;
        this.Dates.Reset();
        this.CloseFilterPickers();
    }

    // What was typed and chosen goes with the rows: a search can be a name or a number.
    private void ResetQuestion()
    {
        this.ResetChoices();
        this.SearchText = string.Empty;
        _order = CustomerBookOrder.LastMessage;
        _ascending = false;
        this.ShowFilterChoices();
        this.ShowOrder();
    }

    private void CloseFilterPickers()
    {
        this.LimitNotice = string.Empty;
        this.Assignee.StopPicking();
    }

    private void OnChoiceChanged()
    {
        this.ShowFilterChoices();
        this.StartOver(keep: true);
    }

    private void OnFilterRightsChanged()
    {
        if (!_disposed)
        {
            if (!_permissions().CanAssign)
            {
                this.LimitNotice = string.Empty;
            }

            if (this.Assignee.ApplyRights())
            {
                this.OnChoiceChanged();
                return;
            }

            this.ShowFilterChoices();
        }
    }

    // A tag that is gone cannot narrow any more.
    private void OnTagsListed()
    {
        if (_tagIds.RemoveWhere(id => !_tagNames.ContainsKey(id)) > 0)
        {
            this.OnChoiceChanged();
        }
        else
        {
            this.ShowFilterChoices();
        }
    }

    private void Toggle(HashSet<Guid> chosen, Guid id, int most, string limitKey)
    {
        this.LimitNotice = string.Empty;
        if (!chosen.Remove(id))
        {
            if (chosen.Count >= most)
            {
                this.LimitNotice = _loc.Format(limitKey, most);
                return;
            }

            _ = chosen.Add(id);
        }

        this.OnChoiceChanged();
    }

    private void Set<T>(ref T field, T value)
    {
        this.LimitNotice = string.Empty;
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            this.OnChoiceChanged();
        }
    }

    // A member picked again asks again; every other choice only when it is another one.
    private void OnAssigneeChosen(bool differs)
    {
        this.LimitNotice = string.Empty;
        if (differs || this.Assignee.IsMember)
        {
            this.OnChoiceChanged();
        }
    }

    private void OnPeriodChosen(bool differs)
    {
        this.LimitNotice = string.Empty;
        if (differs)
        {
            this.OnChoiceChanged();
        }
    }

    // A range that runs backwards is said and not taken: the question keeps the days of before.
    private void OnDaysPicked()
    {
        this.ShowRangeNotice();
        if (!this.HasRangeNotice && this.Dates.Take(this.Dates.FromDate, this.Dates.ToDate))
        {
            this.OnChoiceChanged();
        }
    }

    private void ShowRangeNotice()
        => this.RangeNotice = this.Dates.IsBackwards ? _loc.BookRangeBackwards : string.Empty;

    private CustomerBookChoiceViewModel Choice(Action choose, string text, bool selected, Guid id = default, uint color = 0)
        => new(choose, id, color) { Text = text, IsSelected = selected };

    // Any step, then those of each pipeline, under its name where there are several. The choice stays one step.
    private IEnumerable<CustomerBookChoiceViewModel> StepChoicesByPipeline()
    {
        yield return this.Choice(() => this.Set(ref _stageId, Guid.Empty), _loc.BookAny, _stageId == Guid.Empty);
        bool several = _stages.Active.Count > 1;
        foreach (CustomerPipeline pipeline in _stages.Active)
        {
            string group = several ? pipeline.Name : string.Empty;
            foreach (CustomerDealStage s in CustomerStageCatalog.StagesOf(pipeline))
            {
                CustomerBookChoiceViewModel choice = this.Choice(
                    () => this.Set(ref _stageId, s.StageId), s.Name, _stageId == s.StageId, s.StageId, s.ColorArgb);
                choice.GroupText = group;
                group = string.Empty;
                yield return choice;
            }
        }
    }

    private void ShowFilterChoices()
    {
        Replace(this.OrderChoices, s_orders.Select(o => this.Choice(
            () => this.ChangeOrder(o.Order, o.Ascending), _loc.Get(o.Key), o.Order == _order && o.Ascending == _ascending)));
        Replace(this.StepChoices, this.StepChoicesByPipeline());
        Replace(this.TagChoices, _tagNames.Select(t => this.Choice(
            () => this.Toggle(_tagIds, t.Key, MaxTags, nameof(LocalizationService.BookTagLimit)), t.Value, _tagIds.Contains(t.Key), t.Key)));

        this.Assignee.Show();
        this.Dates.Show();
        Replace(this.PhoneChoices,
        [
            this.Choice(() => this.Set(ref _phone, InboxPhoneFilter.Any), _loc.BookAny, _phone == InboxPhoneFilter.Any),
            this.Choice(() => this.Set(ref _phone, InboxPhoneFilter.WithPhone), _loc.BookWithPhone, _phone == InboxPhoneFilter.WithPhone),
            this.Choice(() => this.Set(ref _phone, InboxPhoneFilter.WithoutPhone), _loc.BookWithoutPhone, _phone == InboxPhoneFilter.WithoutPhone),
        ]);
        Replace(this.BoughtChoices,
        [
            this.Choice(() => this.Set(ref _bought, CustomerBoughtFilter.Any), _loc.BookAny, _bought == CustomerBoughtFilter.Any),
            this.Choice(() => this.Set(ref _bought, CustomerBoughtFilter.Bought), _loc.BookBoughtYes, _bought == CustomerBoughtFilter.Bought),
            this.Choice(() => this.Set(ref _bought, CustomerBoughtFilter.NotBought), _loc.BookBoughtNo, _bought == CustomerBoughtFilter.NotBought),
        ]);
        Replace(this.AccountChoices, _book.ChannelAccounts.Select(a => this.Choice(
            () => this.Toggle(_accountIds, a.ChannelAccountId, MaxAccounts, nameof(LocalizationService.BookAccountLimit)),
            a.Name,
            _accountIds.Contains(a.ChannelAccountId),
            a.ChannelAccountId)));

        this.OnPropertyChanged(nameof(this.HasTagChoices));
        this.OnPropertyChanged(nameof(this.HasAccountChoices));
        this.OnPropertyChanged(nameof(this.ChoiceCount));
        this.OnPropertyChanged(nameof(this.HasChoices));
        this.OnPropertyChanged(nameof(this.ChoiceCountText));
        this.OnPropertyChanged(nameof(this.FilterName));
    }

    // The same choices stay the same objects, so that the focus of a keyboard stays on the one pressed.
    private static void Replace(ObservableRangeList<CustomerBookChoiceViewModel> held, IEnumerable<CustomerBookChoiceViewModel> wanted)
    {
        List<CustomerBookChoiceViewModel> next = [.. wanted];
        if (next.Count == held.Count && next.Zip(held).All(static p => p.First.Id == p.Second.Id && p.First.ColorArgb == p.Second.ColorArgb))
        {
            foreach ((CustomerBookChoiceViewModel from, CustomerBookChoiceViewModel to) in next.Zip(held))
            {
                to.Text = from.Text;
                to.IsSelected = from.IsSelected;
                to.GroupText = from.GroupText;
            }

            return;
        }

        held.ReplaceAll(next);
    }

    private void ShowOrder()
    {
        this.OnPropertyChanged(nameof(this.CustomerHeadName));
        this.OnPropertyChanged(nameof(this.BoughtHeadName));
        this.OnPropertyChanged(nameof(this.LastPurchaseHeadName));
        this.OnPropertyChanged(nameof(this.LastMessageHeadName));
        this.OnPropertyChanged(nameof(this.NameArrow));
        this.OnPropertyChanged(nameof(this.BoughtArrow));
        this.OnPropertyChanged(nameof(this.LastPurchaseArrow));
        this.OnPropertyChanged(nameof(this.LastMessageArrow));
    }

    private string HeadName(string head, CustomerBookOrder order)
        => _order != order ? head : _loc.Format(_ascending ? nameof(LocalizationService.BookHeadAscending) : nameof(LocalizationService.BookHeadDescending), head);

    private string Arrow(CustomerBookOrder order) => _order != order ? string.Empty : _ascending ? "↑" : "↓";
}
