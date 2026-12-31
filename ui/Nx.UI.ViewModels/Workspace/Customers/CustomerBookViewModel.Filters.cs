// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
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
        (CustomerBookOrder.LastMessage, false, "BookOrderNewestMessage"),
        (CustomerBookOrder.Name, true, "BookOrderNameAz"),
        (CustomerBookOrder.Name, false, "BookOrderNameZa"),
        (CustomerBookOrder.TimesBought, false, "BookOrderBoughtMost"),
        (CustomerBookOrder.TimesBought, true, "BookOrderBoughtLeast"),
        (CustomerBookOrder.LastPurchase, false, "BookOrderPurchaseNew"),
        (CustomerBookOrder.LastPurchase, true, "BookOrderPurchaseOld"),
        (CustomerBookOrder.Added, false, "BookOrderAddedNew"),
        (CustomerBookOrder.Added, true, "BookOrderAddedOld"),
    ];

    private readonly HashSet<Guid> _tagIds = [];
    private readonly HashSet<Guid> _accountIds = [];
    private CustomerBookOrder _order;
    private bool _ascending;
    private Guid _stageId;
    private Charge _charge;
    private Guid _colleagueId;
    private string _colleagueName = string.Empty;
    private InboxPhoneFilter _phone;
    private CustomerBoughtFilter _bought;
    private Dates _dates;

    private enum Charge
    {
        Anyone,
        Me,
        Nobody,
        Colleague,
    }

    private enum Dates
    {
        Any,
        Today,
        Week,
        Month,
        Range,
    }

    /// <summary>The orders.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> OrderChoices { get; } = [];

    /// <summary>All steps, then one for each.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> StepChoices { get; } = [];

    /// <summary>The tags.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> TagChoices { get; } = [];

    /// <summary>Anyone, me, nobody and, for who may hand out, a colleague.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> ChargeChoices { get; } = [];

    /// <summary>Either, with a phone, without.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> PhoneChoices { get; } = [];

    /// <summary>Either, bought, never.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> BoughtChoices { get; } = [];

    /// <summary>The channel accounts.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> AccountChoices { get; } = [];

    /// <summary>When the customer was added.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> DateChoices { get; } = [];

    /// <summary>The colleagues to choose from.</summary>
    public ObservableRangeList<CustomerBookChoiceViewModel> Colleagues { get; } = [];

    /// <summary>The colleague search.</summary>
    public MemberSearch Search { get; }

    /// <summary>True while the colleague picker is open.</summary>
    [ObservableProperty]
    public partial bool IsPickingColleague { get; private set; }

    /// <summary>Text of the colleague search.</summary>
    [ObservableProperty]
    public partial string ColleagueQuery { get; set; } = string.Empty;

    /// <summary>First day of the chosen range.</summary>
    [ObservableProperty]
    public partial DateTime? FromDate { get; set; }

    /// <summary>Last day of the chosen range.</summary>
    [ObservableProperty]
    public partial DateTime? ToDate { get; set; }

    // The days the question is asked with: a range that runs backwards is not taken.
    private DateTime? _firstDay;
    private DateTime? _lastDay;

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

    /// <summary>True when the two days of a range are asked for.</summary>
    public bool IsRange => _dates == Dates.Range;

    /// <summary>True when there are tags to choose.</summary>
    public bool HasTagChoices => this.TagChoices.Count > 0;

    /// <summary>True when there is more than one channel account to choose.</summary>
    public bool HasAccountChoices => this.AccountChoices.Count > 1;

    /// <summary>How many choices are set.</summary>
    public int ChoiceCount
        => (_stageId == Guid.Empty ? 0 : 1)
            + _tagIds.Count
            + (_charge == Charge.Anyone ? 0 : 1)
            + (_phone == InboxPhoneFilter.Any ? 0 : 1)
            + _accountIds.Count
            + (_bought == CustomerBoughtFilter.Any ? 0 : 1)
            + (this.HasDates ? 1 : 0);

    /// <summary>True when a choice is set.</summary>
    public bool HasChoices => this.ChoiceCount > 0;

    /// <summary>The number on the filter button.</summary>
    public string ChoiceCountText => BadgeTextFormatter.FormatUnread(this.ChoiceCount);

    /// <summary>The filter button's name.</summary>
    public string FilterName
        => this.HasChoices ? _loc.Format("BookFilterChosenName", this.ChoiceCount) : _loc.Get("BookFilterButton");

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
    public string OrderTitle => _loc.Get("BookOrderTitle");

    /// <summary>Title of the steps.</summary>
    public string StepTitle => _loc.Get("BookColumnStep");

    /// <summary>Title of the tags.</summary>
    public string TagsTitle => _loc.Get("BookColumnTags");

    /// <summary>Title of the people in charge.</summary>
    public string ChargeTitle => _loc.Get("BookColumnPerson");

    /// <summary>Title of the phone filter.</summary>
    public string PhoneTitle => _loc.Get("BookColumnPhone");

    /// <summary>Title of the bought filter.</summary>
    public string BoughtTitle => _loc.Get("BookColumnBought");

    /// <summary>Title of the channel accounts.</summary>
    public string AccountTitle => _loc.Get("BookFilterAccount");

    /// <summary>Title of the dates.</summary>
    public string DateTitle => _loc.Get("BookFilterAdded");

    /// <summary>Label of the first day.</summary>
    public string FromText => _loc.Get("BookFromDate");

    /// <summary>Label of the last day.</summary>
    public string ToText => _loc.Get("BookToDate");

    /// <summary>Text of the button that drops the filters.</summary>
    public string ClearText => _loc.Get("BookClear");

    private bool HasDates => _dates != Dates.Any && (_dates != Dates.Range || _firstDay is not null || _lastDay is not null);

    /// <summary>The question the filters, the order and the search ask.</summary>
    internal CustomerBookRequest BuildRequest()
    {
        (long from, long to) = this.DateBounds();
        return new CustomerBookRequest
        {
            Text = this.SearchText.Trim(),
            StageId = _stageId,
            TagIds = [.. _tagIds],
            AssigneeMemberId = _charge == Charge.Me ? _session.Account.MemberId : _charge == Charge.Colleague ? _colleagueId : Guid.Empty,
            Unassigned = _charge == Charge.Nobody,
            Phone = _phone,
            ChannelAccountIds = [.. _accountIds],
            Bought = _bought,
            AddedFromUnixMs = from,
            AddedToUnixMs = to,
            Order = _order,
            Ascending = _ascending,
        };
    }

    // Whole days of the device's calendar; the server leaves the end itself out.
    private (long From, long To) DateBounds()
    {
        TimeZoneInfo zone = _time.LocalTimeZone;
        DateTime today = LocalDays.Of(_time.GetUtcNow(), zone);
        long Start(DateTime day) => LocalDays.Start(day, zone).ToUnixTimeMilliseconds();
        return _dates switch
        {
            Dates.Today => (Start(today), Start(today.AddDays(1))),
            Dates.Week => (Start(today.AddDays(-6)), Start(today.AddDays(1))),
            Dates.Month => (Start(today.AddDays(-29)), Start(today.AddDays(1))),
            Dates.Range => (_firstDay is { } first ? Start(first) : 0, _lastDay is { } last ? Start(last.AddDays(1)) : 0),
            Dates.Any or _ => (0, 0),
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
        if (!this.HasChoices && _dates == Dates.Any)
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

    private void DisposeFilters() => this.Search.Close();

    private void ResetChoices()
    {
        _stageId = Guid.Empty;
        _tagIds.Clear();
        _charge = Charge.Anyone;
        _colleagueId = Guid.Empty;
        _colleagueName = string.Empty;
        _phone = InboxPhoneFilter.Any;
        _accountIds.Clear();
        _bought = CustomerBoughtFilter.Any;
        _dates = Dates.Any;
        this.FromDate = null;
        this.ToDate = null;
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
        if (this.IsPickingColleague)
        {
            this.IsPickingColleague = false;
            this.Search.Close();
        }

        this.Colleagues.Clear();
        this.ColleagueQuery = string.Empty;
    }

    private void OnChoiceChanged()
    {
        this.ShowFilterChoices();
        this.StartOver(keep: true);
    }

    private void OnFilterRightsChanged()
    {
        if (!_disposed && !_permissions().CanAssign)
        {
            this.CloseFilterPickers();
            if (_charge == Charge.Colleague)
            {
                _charge = Charge.Anyone;
                _colleagueId = Guid.Empty;
                _colleagueName = string.Empty;
                this.OnChoiceChanged();
                return;
            }
        }

        if (!_disposed)
        {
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

    private void ChooseCharge(Charge charge)
    {
        if (charge == Charge.Colleague)
        {
            this.OpenColleagues();
            return;
        }

        this.CloseFilterPickers();
        this.Set(ref _charge, charge);
    }

    private void OpenColleagues()
    {
        if (!_permissions().CanAssign)
        {
            return;
        }

        this.ColleagueQuery = string.Empty;
        this.IsPickingColleague = true;
        _ = this.Search.OpenAsync();
    }

    private void ChooseColleague(Guid memberId, string name)
    {
        this.CloseFilterPickers();
        _charge = Charge.Colleague;
        _colleagueId = memberId;
        _colleagueName = name;
        this.OnChoiceChanged();
    }

    private void ShowColleagues()
    {
        if (this.IsPickingColleague)
        {
            this.Colleagues.ReplaceAll(this.Search.Results
                .Where(m => m.MemberId != _session.Account.MemberId)
                .Select(m => new CustomerBookChoiceViewModel(() => this.ChooseColleague(m.MemberId, m.DisplayName), m.MemberId)
                {
                    Text = m.DisplayName,
                    IsSelected = _charge == Charge.Colleague && _colleagueId == m.MemberId,
                }));
        }
    }

    partial void OnColleagueQueryChanged(string value)
    {
        if (this.IsPickingColleague)
        {
            this.Search.SetQuery(value);
        }
    }

    partial void OnFromDateChanged(DateTime? value) => this.OnRangeChanged();

    partial void OnToDateChanged(DateTime? value) => this.OnRangeChanged();

    private void OnRangeChanged()
    {
        this.ShowRangeNotice();
        if (this.HasRangeNotice)
        {
            return;
        }

        (_firstDay, _lastDay) = (this.FromDate, this.ToDate);
        if (_dates == Dates.Range)
        {
            this.OnChoiceChanged();
        }
    }

    private void ShowRangeNotice()
        => this.RangeNotice = this.FromDate > this.ToDate ? _loc.Get("BookRangeBackwards") : string.Empty;

    private CustomerBookChoiceViewModel Choice(Action choose, string text, bool selected, Guid id = default, uint color = 0)
        => new(choose, id, color) { Text = text, IsSelected = selected };

    // Any step, then those of each pipeline, under its name where there are several. The choice stays one step.
    private IEnumerable<CustomerBookChoiceViewModel> StepChoicesByPipeline()
    {
        yield return this.Choice(() => this.Set(ref _stageId, Guid.Empty), _loc.Get("BookAny"), _stageId == Guid.Empty);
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
            () => this.Toggle(_tagIds, t.Key, MaxTags, "BookTagLimit"), t.Value, _tagIds.Contains(t.Key), t.Key)));

        List<CustomerBookChoiceViewModel> charge =
        [
            this.Choice(() => this.ChooseCharge(Charge.Anyone), _loc.Get("BookAny"), _charge == Charge.Anyone),
            this.Choice(() => this.ChooseCharge(Charge.Me), _loc.Get("BookMe"), _charge == Charge.Me),
            this.Choice(() => this.ChooseCharge(Charge.Nobody), _loc.Get("BookNobody"), _charge == Charge.Nobody),
        ];
        if (_permissions().CanAssign)
        {
            charge.Add(this.Choice(
                () => this.ChooseCharge(Charge.Colleague),
                _charge == Charge.Colleague ? _colleagueName : _loc.Get("BookColleague"),
                _charge == Charge.Colleague));
        }

        Replace(this.ChargeChoices, charge);
        Replace(this.PhoneChoices,
        [
            this.Choice(() => this.Set(ref _phone, InboxPhoneFilter.Any), _loc.Get("BookAny"), _phone == InboxPhoneFilter.Any),
            this.Choice(() => this.Set(ref _phone, InboxPhoneFilter.WithPhone), _loc.Get("BookWithPhone"), _phone == InboxPhoneFilter.WithPhone),
            this.Choice(() => this.Set(ref _phone, InboxPhoneFilter.WithoutPhone), _loc.Get("BookWithoutPhone"), _phone == InboxPhoneFilter.WithoutPhone),
        ]);
        Replace(this.BoughtChoices,
        [
            this.Choice(() => this.Set(ref _bought, CustomerBoughtFilter.Any), _loc.Get("BookAny"), _bought == CustomerBoughtFilter.Any),
            this.Choice(() => this.Set(ref _bought, CustomerBoughtFilter.Bought), _loc.Get("BookBoughtYes"), _bought == CustomerBoughtFilter.Bought),
            this.Choice(() => this.Set(ref _bought, CustomerBoughtFilter.NotBought), _loc.Get("BookBoughtNo"), _bought == CustomerBoughtFilter.NotBought),
        ]);
        Replace(this.AccountChoices, (_book?.ChannelAccounts ?? []).Select(a => this.Choice(
            () => this.Toggle(_accountIds, a.ChannelAccountId, MaxAccounts, "BookAccountLimit"),
            a.Name,
            _accountIds.Contains(a.ChannelAccountId),
            a.ChannelAccountId)));
        Replace(this.DateChoices,
        [
            this.Choice(() => this.Set(ref _dates, Dates.Any), _loc.Get("BookAny"), _dates == Dates.Any),
            this.Choice(() => this.Set(ref _dates, Dates.Today), _loc.Get("BookToday"), _dates == Dates.Today),
            this.Choice(() => this.Set(ref _dates, Dates.Week), _loc.Get("BookWeek"), _dates == Dates.Week),
            this.Choice(() => this.Set(ref _dates, Dates.Month), _loc.Get("BookMonth"), _dates == Dates.Month),
            this.Choice(() => this.Set(ref _dates, Dates.Range), _loc.Get("BookRange"), _dates == Dates.Range),
        ]);

        this.OnPropertyChanged(nameof(this.IsRange));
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
        => _order != order ? head : _loc.Format(_ascending ? "BookHeadAscending" : "BookHeadDescending", head);

    private string Arrow(CustomerBookOrder order) => _order != order ? string.Empty : _ascending ? "↑" : "↓";
}
