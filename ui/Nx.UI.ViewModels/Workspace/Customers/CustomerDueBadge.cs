// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>How many tasks of the member are past their time, shown on the tab of the customers section.</summary>
public sealed partial class CustomerDueBadge : ObservableObject, IDisposable
{
    private const int Most = 99;

    private static readonly TimeSpan s_gap = TimeSpan.FromSeconds(2);

    private readonly IWorkspaceSession _session;
    private readonly ICustomerCareClient? _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly IDisposable? _changed;
    private readonly IDisposable? _due;
    private readonly CancellationTokenSource _end = new();
    private int _generation;
    private bool _waiting;
    private int _count;
    private bool _disposed;

    internal CustomerDueBadge(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        Func<OmnichannelPermissionSet> permissions)
    {
        _session = session;
        _client = session.CustomerCareClient;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time;
        _permissions = permissions;
        _changed = _client?.SubscribeTaskChanged((_, _) => _dispatcher.Post(this.Ask));
        _due = _client?.SubscribeTaskDue(_ => _dispatcher.Post(this.Ask));
        _loc.LocaleChanged += this.ShowTexts;
    }

    /// <summary>The number, at most "99+"; empty when nothing is past its time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAny))]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Text"/> is shown.</summary>
    public bool HasAny => this.Text.Length > 0;

    /// <summary>What a screen reader says for the tab.</summary>
    public string AccessibleName => this.HasAny
        ? _loc.Format("CustomerTabDueFormat", this.Text)
        : _loc.Get("CustomerSectionTitle");

    /// <summary>Counts again; without the right to read, there is nothing to count.</summary>
    internal void Reload()
    {
        if (_client is null || !_permissions().CanRead)
        {
            _generation++;
            this.Show(0);
            return;
        }

        _ = this.ReadAsync(++_generation);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _generation++;
        _changed?.Dispose();
        _due?.Dispose();
        _loc.LocaleChanged -= this.ShowTexts;
        _end.Cancel();
        _end.Dispose();
    }

    // Many pushes in a row are one read.
    private void Ask()
    {
        if (_disposed || _waiting)
        {
            return;
        }

        _waiting = true;
        _ = this.WaitAsync(_end.Token);
    }

    private async Task WaitAsync(CancellationToken end)
    {
        try
        {
            await Task.Delay(s_gap, _time, end).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            _waiting = false;
            if (!_disposed)
            {
                this.Reload();
            }
        });
    }

    // The server's "mine" also holds the customers assigned to the member, so only the member's own tasks are counted.
    private async Task ReadAsync(int generation)
    {
        CustomerListRequest request = new(CustomerListText.NextMidnight(_time).AddMilliseconds(-1), CustomerListFilter.Overdue, Guid.Empty, Mine: true);
        Guid me = _session.Account.MemberId;
        int count = 0;
        CustomerListKey? after = null;
        do
        {
            CustomerListKey? from = after;
            CustomerListPage page = await SessionCallGuard
                .RunAsync(() => _client!.LoadCustomersAsync(request, from), new CustomerListPage(OpStatus.Unavailable, [], null))
                .ConfigureAwait(true);

            // A read that fails leaves the number of before.
            if (generation != _generation || page.Status != OpStatus.Ok)
            {
                return;
            }

            count += page.Customers.Count(c => c.Task?.MemberId == me);
            after = page.Next;
        }
        while (after is not null && count <= Most);

        this.Show(count);
    }

    private void Show(int count)
    {
        _count = count;
        this.ShowTexts();
    }

    private void ShowTexts()
    {
        this.Text = _count switch
        {
            0 => string.Empty,
            > Most => Most.ToString(CultureInfo.CurrentCulture) + "+",
            _ => _count.ToString(CultureInfo.CurrentCulture),
        };
        this.OnPropertyChanged(nameof(this.AccessibleName));
    }
}
