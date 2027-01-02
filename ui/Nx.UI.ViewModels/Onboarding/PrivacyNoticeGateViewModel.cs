// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>Visible state of the privacy notice gate.</summary>
public enum PrivacyNoticeGateState
{
    /// <summary>No gate is shown.</summary>
    Hidden = 0,

    /// <summary>Asking the server whether the current notice was acknowledged.</summary>
    Checking = 1,

    /// <summary>The member must read and accept the notice.</summary>
    Required = 2,

    /// <summary>The server requires a notice version this app build cannot show.</summary>
    UpdateRequired = 3,

    /// <summary>The status could not be determined and nothing is stored locally; retry is offered.</summary>
    Failed = 4,
}

/// <summary>
/// Blocks the workspace behind a versioned privacy notice acknowledgement. Logs nothing and exposes no e-mail, token,
/// scope key or exception text.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A CancellationTokenSource without a timer or a wait handle holds nothing to release.")]
public sealed partial class PrivacyNoticeGateViewModel : ObservableObject
{
    private static readonly TimeSpan s_statusTimeout = TimeSpan.FromSeconds(10);

    private readonly LocalizationService _loc;
    private readonly IPrivacyAckStore _store;
    private readonly IPrivacyNoticeClientSource _clients;
    private readonly TimeProvider _time;
    private readonly int _noticeVersion;
    private string _scopeKey = string.Empty;
    private int _recheckRunning;

    // Cancelled by Dismiss: what was asked from the screen it took down has no say over the next one.
    private CancellationTokenSource _screen = new();

    /// <summary>Initializes a new <see cref="PrivacyNoticeGateViewModel"/>.</summary>
    public PrivacyNoticeGateViewModel(
        LocalizationService localization,
        IPrivacyAckStore store,
        IPrivacyNoticeClientSource clients,
        TimeProvider time,
        int noticeVersion = PrivacyNoticeContent.CurrentVersion)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(time);

        _loc = localization;
        _store = store;
        _clients = clients;
        _time = time;
        _noticeVersion = noticeVersion;
        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>Raised after the member accepted the notice and the server recorded it.</summary>
    public event Action<string>? Cleared;

    /// <summary>Supplied by the shell; invoked by <see cref="SignOutCommand"/>.</summary>
    public Action? SignOutRequested { get; set; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Current gate state.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlocking))]
    [NotifyPropertyChangedFor(nameof(IsRequired))]
    [NotifyPropertyChangedFor(nameof(IsChecking))]
    [NotifyPropertyChangedFor(nameof(IsUpdateRequired))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial PrivacyNoticeGateState State { get; set; }

    /// <summary>True while the gate covers the window.</summary>
    public bool IsBlocking => this.State != PrivacyNoticeGateState.Hidden;

    /// <summary>True when the notice and the accept controls are shown.</summary>
    public bool IsRequired => this.State == PrivacyNoticeGateState.Required;

    /// <summary>True while the server is being asked.</summary>
    public bool IsChecking => this.State == PrivacyNoticeGateState.Checking;

    /// <summary>True when the app is too old to show the current notice.</summary>
    public bool IsUpdateRequired => this.State == PrivacyNoticeGateState.UpdateRequired;

    /// <summary>True when the status could not be checked.</summary>
    public bool IsFailed => this.State == PrivacyNoticeGateState.Failed;

    /// <summary>True when the member ticked "I have read and accept".</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial bool IsAcceptChecked { get; set; }

    /// <summary>True while a server call is running.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Localized error text, empty when none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    /// <summary>Notice version shown on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionText))]
    public partial int Version { get; set; }

    /// <summary>True when <see cref="ErrorMessage"/> is not empty.</summary>
    public bool HasError => this.ErrorMessage.Length > 0;

    /// <summary>Localized "Version N" line.</summary>
    public string VersionText => _loc.Format(nameof(LocalizationService.PrivacyNoticeVersion), this.Version);

    /// <summary>True when <paramref name="scopeKey"/> has a live privacy notice client (otherwise the gate does not apply).</summary>
    public bool HasClient(string scopeKey) => _clients.Find(scopeKey) is not null;

    /// <summary>True when the local record covers the notice version this app build carries.</summary>
    public async Task<bool> IsLocallyAcknowledgedAsync(string scopeKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scopeKey);
        if (_clients.Find(scopeKey) is null)
        {
            // Fail closed: without a client nothing can confirm an acknowledgement.
            return false;
        }

        PrivacyAckRecord? record = await _store.GetAsync(scopeKey, ct).ConfigureAwait(true);
        return record is not null && record.Version >= _noticeVersion;
    }

    /// <summary>Evaluates whether the workspace of <paramref name="scopeKey"/> may be shown; <see langword="true"/> = may show.</summary>
    public async Task<bool> EvaluateAsync(string scopeKey, bool mayBlockOnTransportFailure, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scopeKey);

        IPrivacyNoticeClient? client = _clients.Find(scopeKey);
        if (client is null)
        {
            return true;
        }

        if (!await this.WaitForOwnGateAsync(scopeKey, mayBlockOnTransportFailure, ct).ConfigureAwait(true))
        {
            return true;
        }

        PrivacyAckRecord? record = await _store.GetAsync(scopeKey, ct).ConfigureAwait(true);
        ct.ThrowIfCancellationRequested();
        bool locallyAcknowledged = record is not null && record.Version >= _noticeVersion;

        if (mayBlockOnTransportFailure && !locallyAcknowledged)
        {
            this.ErrorMessage = string.Empty;
            this.Show(scopeKey, PrivacyNoticeGateState.Checking);
        }

        PrivacyNoticeStatus? status;
        using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(s_statusTimeout);
            try
            {
                status = await client.GetStatusAsync(timeout.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                status = null;
            }
        }

        if (!await this.WaitForOwnGateAsync(scopeKey, mayBlockOnTransportFailure, ct).ConfigureAwait(true))
        {
            return true;
        }

        // A client may answer after its session was given up.
        ct.ThrowIfCancellationRequested();

        if (status is null)
        {
            if (locallyAcknowledged)
            {
                this.Hide(scopeKey);
                return true;
            }

            if (mayBlockOnTransportFailure)
            {
                this.Show(scopeKey, PrivacyNoticeGateState.Failed);
                return false;
            }

            return true;
        }

        if (status.AcknowledgedVersion >= status.CurrentVersion)
        {
            if (record is null || record.Version < status.CurrentVersion)
            {
                await _store.SaveAsync(scopeKey, new PrivacyAckRecord(status.CurrentVersion, _time.GetUtcNow().ToUnixTimeMilliseconds()), ct).ConfigureAwait(true);
                ct.ThrowIfCancellationRequested();
            }

            this.Hide(scopeKey);
            return true;
        }

        if (status.CurrentVersion != _noticeVersion)
        {
            // Never show text that does not match the version being acknowledged.
            this.Show(scopeKey, PrivacyNoticeGateState.UpdateRequired);
            return false;
        }

        this.Version = status.CurrentVersion;
        this.IsAcceptChecked = false;
        this.ErrorMessage = string.Empty;
        this.Show(scopeKey, PrivacyNoticeGateState.Required);
        return false;
    }

    // The gate shows one scope at a time. A blocking evaluation for another scope waits until the gate is hidden;
    // a background re-check for another scope is ignored (it runs again on that scope's next Connected event).
    private async Task<bool> WaitForOwnGateAsync(string scopeKey, bool mayBlockOnTransportFailure, CancellationToken ct)
    {
        while (this.State != PrivacyNoticeGateState.Hidden && !string.Equals(_scopeKey, scopeKey, StringComparison.Ordinal))
        {
            if (!mayBlockOnTransportFailure)
            {
                return false;
            }

            TaskCompletionSource hidden = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(this.State) && this.State == PrivacyNoticeGateState.Hidden)
                {
                    _ = hidden.TrySetResult();
                }
            }

            this.PropertyChanged += OnChanged;
            try
            {
                if (this.State != PrivacyNoticeGateState.Hidden)
                {
                    await hidden.Task.WaitAsync(ct).ConfigureAwait(true);
                }
            }
            finally
            {
                this.PropertyChanged -= OnChanged;
            }
        }

        return true;
    }

    private void Show(string scopeKey, PrivacyNoticeGateState state)
    {
        _scopeKey = scopeKey;
        this.State = state;
    }

    private void Hide(string scopeKey)
    {
        if (this.State != PrivacyNoticeGateState.Hidden && string.Equals(_scopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.State = PrivacyNoticeGateState.Hidden;
        }
    }

    /// <summary>Background re-check for an already attached workspace; never blocks on a transport failure.</summary>
    public async Task<bool> RecheckAsync(string scopeKey, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _recheckRunning, 1) == 1)
        {
            return true;
        }

        try
        {
            return await this.EvaluateAsync(scopeKey, mayBlockOnTransportFailure: false, ct).ConfigureAwait(true);
        }
        finally
        {
            _ = Interlocked.Exchange(ref _recheckRunning, 0);
        }
    }

    /// <summary>Records the acknowledgement with the server, then locally.</summary>
    [RelayCommand(CanExecute = nameof(CanAccept), AllowConcurrentExecutions = true)]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An acknowledgement failure only shows the localized error.")]
    private async Task AcceptAsync()
    {
        string scopeKey = _scopeKey;
        IPrivacyNoticeClient? client = _clients.Find(scopeKey);
        if (client is null || !this.CanAccept())
        {
            return;
        }

        CancellationToken screen = _screen.Token;
        int version = this.Version;
        this.IsBusy = true;
        this.ErrorMessage = string.Empty;
        try
        {
            OpStatus status;
            try
            {
                status = await client.AcknowledgeAsync(version).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                status = OpStatus.Unavailable;
            }

            if (status != OpStatus.Ok)
            {
                if (!screen.IsCancellationRequested)
                {
                    this.ErrorMessage = _loc.PrivacyNoticeError;
                }

                return;
            }

            // The server holds the acknowledgement, so it is stored even when its screen is gone.
            await _store.SaveAsync(scopeKey, new PrivacyAckRecord(version, _time.GetUtcNow().ToUnixTimeMilliseconds())).ConfigureAwait(true);
            if (screen.IsCancellationRequested)
            {
                return;
            }

            this.State = PrivacyNoticeGateState.Hidden;
            this.Cleared?.Invoke(scopeKey);
        }
        finally
        {
            if (!screen.IsCancellationRequested)
            {
                this.IsBusy = false;
            }
        }
    }

    private bool CanAccept() => this.State == PrivacyNoticeGateState.Required && this.IsAcceptChecked && !this.IsBusy;

    /// <summary>Re-asks the server after a failed check.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RetryAsync()
    {
        if (this.IsBusy)
        {
            return;
        }

        string scopeKey = _scopeKey;
        CancellationToken screen = _screen.Token;
        this.IsBusy = true;
        try
        {
            if (await this.EvaluateAsync(scopeKey, mayBlockOnTransportFailure: true, screen).ConfigureAwait(true))
            {
                this.Cleared?.Invoke(scopeKey);
            }
        }
        catch (OperationCanceledException) when (screen.IsCancellationRequested)
        {
            // Its screen was dismissed.
        }
        finally
        {
            if (!screen.IsCancellationRequested)
            {
                this.IsBusy = false;
            }
        }
    }

    /// <summary>Asks the shell to sign out; the gate touches no session or file itself.</summary>
    [RelayCommand]
    private void SignOut() => this.SignOutRequested?.Invoke();

    /// <summary>
    /// Shows the neutral checking screen as the gate of <paramref name="scopeKey"/>, unless the gate is blocking another
    /// scope whose session is still there.
    /// </summary>
    public void ShowChecking(string scopeKey)
    {
        ArgumentNullException.ThrowIfNull(scopeKey);
        if (this.State != PrivacyNoticeGateState.Hidden
            && !string.Equals(_scopeKey, scopeKey, StringComparison.Ordinal)
            && _clients.Find(_scopeKey) is not null)
        {
            return;
        }

        this.ErrorMessage = string.Empty;
        this.Show(scopeKey, PrivacyNoticeGateState.Checking);
    }

    /// <summary>
    /// Takes down the gate of <paramref name="scopeKey"/> when its session is given up; the gate of another scope stays.
    /// A call still running for the screen taken down changes nothing on the screen afterwards.
    /// </summary>
    public void Dismiss(string scopeKey)
    {
        ArgumentNullException.ThrowIfNull(scopeKey);
        if (this.State == PrivacyNoticeGateState.Hidden || !string.Equals(_scopeKey, scopeKey, StringComparison.Ordinal))
        {
            return;
        }

        _screen.Cancel();
        _screen.Dispose();
        _screen = new CancellationTokenSource();
        this.IsBusy = false;
        this.Reset();
    }

    /// <summary>Hides the gate without any server or file effect (used after sign-out).</summary>
    public void Reset()
    {
        this.State = PrivacyNoticeGateState.Hidden;
        this.IsAcceptChecked = false;
        this.ErrorMessage = string.Empty;
    }

    private void OnLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.L));
        this.OnPropertyChanged(nameof(this.VersionText));
    }
}
