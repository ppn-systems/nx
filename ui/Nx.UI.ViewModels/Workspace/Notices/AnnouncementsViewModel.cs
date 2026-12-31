// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Notices;

/// <summary>
/// The announcements of the shown account: the one standing above the workspace and the list in settings.
/// Nothing is stored on the device; the server says what runs and what this account has closed.
/// </summary>
public sealed partial class AnnouncementsViewModel : ObservableObject, IDisposable
{
    // The end of an announcement can be months away; a timer is not armed that far.
    private static readonly TimeSpan s_maxWait = TimeSpan.FromHours(1);

    // Every client of the organization hears of a change at once; each asks at its own moment within this.
    private static readonly TimeSpan s_maxSpread = TimeSpan.FromSeconds(10);

    private readonly IAnnouncementWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly DeadlineTimer _ends;
    private readonly Random _random;
    private readonly CancellationTokenSource _stop = new();
    private IReadOnlyList<AnnouncementItem> _all = [];
    private long _loads;
    private bool _listed;
    private bool _waiting;
    private bool _disposed;

    /// <summary>Initializes the view model and asks for the list.</summary>
    /// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
    public AnnouncementsViewModel(
        IAnnouncementWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);

        _random = random ?? Random.Shared;
        _session = session;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time;
        _ends = new DeadlineTimer(time, dispatcher.Post, this.NextEnd, this.Show, s_maxWait);
        _session.AnnouncementsChanged += this.OnChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;
        _ = this.LoadAsync();
    }

    /// <summary>Gets the texts of the app.</summary>
    public LocalizationService L => _loc;

    /// <summary>Gets every running announcement, important ones first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AnnouncementItemViewModel> Items { get; private set; } = [];

    /// <summary>Gets the announcement standing above the workspace, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Spans))]
    [NotifyPropertyChangedFor(nameof(HasBody))]
    [NotifyPropertyChangedFor(nameof(AsksForRead))]
    [NotifyPropertyChangedFor(nameof(CanClose))]
    [NotifyCanExecuteChangedFor(nameof(DismissCommand))]
    public partial AnnouncementItemViewModel? Current { get; private set; }

    /// <summary>Gets a value indicating whether an announcement waits to be closed.</summary>
    public bool HasBanner => this.Current is not null;

    // The banner binds these, not Current.*: a binding through a null Current is an error.

    /// <summary>Gets the title of the shown announcement.</summary>
    public string Title => this.Current?.Title ?? string.Empty;

    /// <summary>Gets the text of the shown announcement, its links marked.</summary>
    public IReadOnlyList<MessageTextSpan> Spans => this.Current?.Spans ?? [];

    /// <summary>Gets a value indicating whether the shown announcement has a text.</summary>
    public bool HasBody => this.Current?.HasBody == true;

    /// <summary>Gets a value indicating whether the shown announcement asks to be confirmed as read.</summary>
    public bool AsksForRead => this.Current?.IsImportant == true;

    /// <summary>Gets a value indicating whether the shown announcement has a plain close button.</summary>
    public bool CanClose => this.Current is { IsImportant: false };

    /// <summary>Gets the text that counts the ones waiting behind the shown one; empty when there is none.</summary>
    [ObservableProperty]
    public partial string WaitingText { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether nothing runs now.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    /// <summary>Gets a value indicating whether the list could not be asked for.</summary>
    [ObservableProperty]
    public partial bool HasLoadError { get; private set; }

    /// <summary>Gets a value indicating whether closing was not recorded.</summary>
    [ObservableProperty]
    public partial bool HasDismissError { get; private set; }

    /// <summary>Asks the server again.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        long ticket = ++_loads;
        (OpStatus status, IReadOnlyList<AnnouncementItem> rows) = await _session.ListAnnouncementsAsync().ConfigureAwait(false);
        _dispatcher.Post(() =>
        {
            if (_disposed || ticket != _loads)
            {
                return;
            }

            // A failure keeps what is shown; the next connection asks again.
            this.HasLoadError = status != OpStatus.Ok;
            if (status == OpStatus.Ok)
            {
                _listed = true;
                _all = rows ?? [];
                // Armed before shown: an end that passes in between still fires.
                _ends.Rearm();
                this.Show();
            }
            else
            {
                // Not knowing is not the same as there being none.
                this.IsEmpty = false;
            }
        });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        _stop.Dispose();
        _session.AnnouncementsChanged -= this.OnChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        _ends.Dispose();
    }

    private bool CanDismiss() => this.Current is not null;

    [RelayCommand(CanExecute = nameof(CanDismiss))]
    private async Task DismissAsync()
    {
        if (this.Current is not { } current)
        {
            return;
        }

        Guid id = current.Item.AnnouncementId;
        this.HasDismissError = false;
        OpStatus status = await _session.DismissAnnouncementAsync(id).ConfigureAwait(false);
        _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (status == OpStatus.Ok)
            {
                _all = [.. _all.Select(a => a.AnnouncementId == id ? a with { Dismissed = true } : a)];
                this.Show();
            }
            else if (status == OpStatus.NotFound)
            {
                // It ended or was withdrawn in the meantime.
                _ = this.LoadAsync();
            }
            else
            {
                this.HasDismissError = true;
            }
        });
    }

    // Until a list has been read, ask at once: the app's start raises this when sign-in completes, after the
    // first load was refused. From then on one wait at a time, whose request reads every change heard during it.
    private void OnChanged() => _dispatcher.Post(() =>
    {
        if (_disposed || _waiting)
        {
            return;
        }

        if (!_listed)
        {
            _ = this.LoadAsync();
            return;
        }

        _waiting = true;
        _ = this.LoadLaterAsync(TimeSpan.FromTicks(_random.NextInt64(s_maxSpread.Ticks + 1)), _stop.Token);
    });

    private async Task LoadLaterAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, _time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _waiting = false;
            _ = this.LoadAsync();
        });
    }

    private void OnLocaleChanged() => this.Show();

    private DateTimeOffset? NextEnd()
    {
        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset[] ends = [.. _all.Where(a => a.EndsAt > now).Select(static a => a.EndsAt)];
        return ends.Length == 0 ? null : ends.Min();
    }

    private void Show()
    {
        DateTimeOffset now = _time.GetUtcNow();
        this.Items =
        [
            .. _all.Where(a => a.EndsAt > now)
                .OrderByDescending(static a => a.IsImportant)
                .ThenBy(static a => a.StartsAt)
                .Select(a => new AnnouncementItemViewModel(a, _loc.AnnouncementEndsFormat)),
        ];
        AnnouncementItemViewModel[] waiting = [.. this.Items.Where(static a => !a.Item.Dismissed)];
        this.Current = waiting.Length == 0 ? null : waiting[0];
        this.WaitingText = waiting.Length < 2
            ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, _loc.AnnouncementMoreFormat, waiting.Length - 1);
        this.IsEmpty = this.Items.Count == 0 && !this.HasLoadError;
        this.HasDismissError = false;
    }
}
