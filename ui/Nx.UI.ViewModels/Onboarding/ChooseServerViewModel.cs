// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common.Server;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>
/// ViewModel for direct Nalix WebSocket probing, SSH-style TOFU key-pin confirmation,
/// and standalone Email+Password sign-in for pre-provisioned organizations and members.
/// </summary>
public sealed partial class ChooseServerViewModel : ObservableObject
{
    private readonly IServerConnectionGateway _gateway;
    private readonly LocalizationService _loc;
    private readonly Func<IWorkspaceSession, Task> _onSessionSignedIn;
    private readonly Func<Task>? _onShowcaseRequested;
    private readonly Action _onCancelRequested;
    private readonly Action? _onProtocolVersionMismatch;
    private readonly string _brandWorkspaceTitle = ClientBrand.WorkspaceTitle;

    // Counts the times the form was cleared: what still runs for an earlier form changes nothing on the screen.
    private int _form;

    /// <summary>Initializes a new <see cref="ChooseServerViewModel"/>.</summary>
    public ChooseServerViewModel(
        IServerConnectionGateway gateway,
        LocalizationService localization,
        Func<IWorkspaceSession, Task> onSessionSignedIn,
        Func<Task>? onShowcaseRequested,
        Action onCancelRequested,
        Action? onProtocolVersionMismatch = null)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onSessionSignedIn);
        ArgumentNullException.ThrowIfNull(onCancelRequested);

        _gateway = gateway;
        _loc = localization;
        _onSessionSignedIn = onSessionSignedIn;
        _onShowcaseRequested = onShowcaseRequested;
        _onCancelRequested = onCancelRequested;
        _onProtocolVersionMismatch = onProtocolVersionMismatch;

        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Branded workspace title shown beside the logo on the choose-server screen.</summary>
    public string BrandWorkspaceTitle => _brandWorkspaceTitle;

    /// <summary>True when the host provided an offline demo workspace, so the choose-server screen may offer it.</summary>
    public bool IsShowcaseAvailable => _onShowcaseRequested is not null;

    /// <summary>Server WebSocket address or host input entered by the user.</summary>
    [ObservableProperty]
    public partial string ServerUrlInput { get; set; } = ClientBrand.DefaultServerHost;

    /// <summary>Target organization slug for pre-provisioned account sign-in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial string OrganizationSlugInput { get; set; } = ClientBrand.DefaultOrganizationSlug;

    /// <summary>Member email address.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial string EmailInput { get; set; } = string.Empty;

    /// <summary>Member password.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial string PasswordInput { get; set; } = string.Empty;

    /// <summary>Whether probing or sign-in is currently in flight.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial bool IsBusy { get; set; }

    /// <summary>Whether an error banner should be shown.</summary>
    [ObservableProperty]
    public partial bool HasError { get; set; }

    /// <summary>Localized error title.</summary>
    [ObservableProperty]
    public partial string ErrorTitle { get; set; } = string.Empty;

    /// <summary>Localized error message.</summary>
    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    /// <summary>Pinned server endpoint ready for authentication.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPinnedServer))]
    [NotifyPropertyChangedFor(nameof(PinnedHostKey))]
    [NotifyPropertyChangedFor(nameof(PinnedDisplayHost))]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial PinnedServerEndpoint? PinnedServer { get; set; }

    /// <summary>Pending unknown server awaiting SSH-style TOFU user confirmation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTofuPromptOpen))]
    [NotifyPropertyChangedFor(nameof(TofuPromptHostKey))]
    [NotifyPropertyChangedFor(nameof(TofuPromptDisplayHost))]
    [NotifyPropertyChangedFor(nameof(TofuPromptPublicKeyHex))]
    [NotifyPropertyChangedFor(nameof(TofuPromptVerificationCode))]
    [NotifyPropertyChangedFor(nameof(TofuModalDescription))]
    public partial PinnedServerEndpoint? PendingTofuServer { get; set; }

    /// <summary>Whether a user already has at least one active workspace scope and can cancel.</summary>
    [ObservableProperty]
    public partial bool CanCancel { get; set; }

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>True when <see cref="PinnedServer"/> is trusted and pinned in <c>IKnownHostStore</c>.</summary>
    public bool HasPinnedServer => this.PinnedServer is not null;

    /// <summary>True when the SSH TOFU fingerprint confirmation modal should be visible.</summary>
    public bool IsTofuPromptOpen => this.PendingTofuServer is not null;

    /// <summary>Pinned host key (<c>host:port</c>).</summary>
    public string PinnedHostKey => this.PinnedServer?.HostKey ?? string.Empty;

    /// <summary>Clean pinned hostname for UI display.</summary>
    public string PinnedDisplayHost => this.PinnedServer?.DisplayHost ?? string.Empty;

    /// <summary>Pending TOFU host key.</summary>
    public string TofuPromptHostKey => this.PendingTofuServer?.HostKey ?? string.Empty;

    /// <summary>Clean pending hostname for UI display.</summary>
    public string TofuPromptDisplayHost => this.PendingTofuServer?.DisplayHost ?? string.Empty;

    /// <summary>Full 64-character hex X25519 public key of the pending TOFU server.</summary>
    public string TofuPromptPublicKeyHex
        => this.PendingTofuServer?.ServerPublicKeyHex ?? string.Empty;

    /// <summary>Formatted security verification code for the pending server confirmation modal.</summary>
    public string TofuPromptVerificationCode
        => this.PendingTofuServer?.VerificationCode ?? string.Empty;

    /// <summary>Localized first-time server confirmation description formatted with the clean hostname.</summary>
    public string TofuModalDescription
        => this.PendingTofuServer is null
            ? string.Empty
            : _loc.Format("TofuModalDescriptionFormat", this.PendingTofuServer.DisplayHost);

    /// <summary>True when the server is pinned and Email+Password credentials are non-empty.</summary>
    public bool CanSignInWithPassword
        => !this.IsBusy
           && this.PinnedServer is not null
           && !string.IsNullOrWhiteSpace(this.OrganizationSlugInput)
           && !string.IsNullOrWhiteSpace(this.EmailInput)
           && !string.IsNullOrEmpty(this.PasswordInput);

    /// <summary>
    /// Probes the Nalix WebSocket endpoint. Opens the SSH TOFU modal for unknown hosts,
    /// or loads the pinned server for sign-in, or blocks with a security warning on key mismatch.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ProbeServerAsync(CancellationToken ct)
    {
        this.ClearError();
        this.PinnedServer = null;
        this.PendingTofuServer = null;

        int form = _form;
        this.IsBusy = true;
        try
        {
            ServerConnectionOutcome outcome = await _gateway
                .ProbeServerAsync(this.ServerUrlInput, ct)
                .ConfigureAwait(true);

            if (form != _form)
            {
                return;
            }

            if (outcome.Succeeded && outcome.PinnedServer is not null)
            {
                this.PinnedServer = outcome.PinnedServer;
                return;
            }

            if (outcome.Status == ServerProbeStatus.TofuConfirmationRequired
                && outcome.PendingTofuServer is not null)
            {
                this.PendingTofuServer = outcome.PendingTofuServer;
                return;
            }

            if (outcome.Status == ServerProbeStatus.ProtocolVersionMismatch)
            {
                _onProtocolVersionMismatch?.Invoke();
            }

            this.HasError = true;
            (this.ErrorTitle, this.ErrorMessage) =
                ConnectionErrorLocalizer.DescribeConnectionFailure(_loc, outcome, this.ServerUrlInput);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.ShowStorageFailure(form);
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>User confirmed the SSH TOFU fingerprint: pins the host key and reveals the sign-in form.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AcceptTofuAsync(CancellationToken ct)
    {
        if (this.PendingTofuServer is null)
        {
            return;
        }

        PinnedServerEndpoint pending = this.PendingTofuServer;
        int form = _form;
        this.IsBusy = true;
        try
        {
            PinnedServerEndpoint pinned = await _gateway
                .TrustAndPinHostAsync(pending, ct)
                .ConfigureAwait(true);

            if (form == _form)
            {
                this.PendingTofuServer = null;
                this.PinnedServer = pinned;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.ShowStorageFailure(form);
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>User rejected the SSH TOFU fingerprint: closes modal without pinning.</summary>
    [RelayCommand]
    private void RejectTofu()
    {
        this.PendingTofuServer = null;
        this.PinnedServer = null;
    }

    /// <summary>Signs in with pre-provisioned organization slug, email, and password over pinned Nalix WebSocket.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SignInPasswordAsync(CancellationToken ct)
    {
        if (this.PinnedServer is null)
        {
            return;
        }

        this.ClearError();
        int form = _form;
        this.IsBusy = true;
        try
        {
            PasswordSignInOutcome outcome = await _gateway
                .SignInWithPasswordAsync(
                    this.PinnedServer,
                    this.OrganizationSlugInput,
                    this.EmailInput,
                    this.PasswordInput,
                    ct)
                .ConfigureAwait(true);

            if (outcome.Succeeded && outcome.Session is not null)
            {
                // A late success still signs in; a password typed since belongs to another form.
                if (form == _form)
                {
                    this.PasswordInput = string.Empty;
                }

                await _onSessionSignedIn(outcome.Session).ConfigureAwait(true);
                return;
            }

            if (form != _form)
            {
                return;
            }

            if (outcome.Connection == ServerProbeStatus.ProtocolVersionMismatch)
            {
                _onProtocolVersionMismatch?.Invoke();
            }

            this.HasError = true;
            // A changed server key reads as it does after the probe.
            (this.ErrorTitle, this.ErrorMessage) = outcome.Connection == ServerProbeStatus.HostKeyMismatch
                ? ConnectionErrorLocalizer.DescribeConnectionFailure(_loc, new ServerConnectionOutcome(false, ServerProbeStatus.HostKeyMismatch, null, null), this.ServerUrlInput)
                : (_loc.Get("ErrorSignInTitle"), ConnectionErrorLocalizer.DescribeSignInFailure(_loc, outcome));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.ShowStorageFailure(form);
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Clears the currently selected server so the user can enter a different hostname.</summary>
    [RelayCommand]
    private void ChangeServer()
    {
        this.PinnedServer = null;
        this.PendingTofuServer = null;
        this.ClearError();
    }

    /// <summary>Toggles between Vietnamese and English on the onboarding screen.</summary>
    [RelayCommand]
    private void ToggleLocale() => _loc.ToggleLocale();

    /// <summary>Opens the rich offline Vietnamese + Omnichannel showcase workspace.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task EnterShowcaseAsync() => _onShowcaseRequested?.Invoke() ?? Task.CompletedTask;

    /// <summary>Cancels adding a server when at least one workspace scope is active.</summary>
    [RelayCommand]
    private void Cancel() => _onCancelRequested();

    /// <summary>Pre-fills server, organization, and email from remembered sign-in preferences.</summary>
    public void ApplyRememberedAccount(string serverHost, string organizationSlug, string email)
    {
        this.ServerUrlInput = serverHost ?? string.Empty;
        this.OrganizationSlugInput = organizationSlug ?? string.Empty;
        this.EmailInput = email ?? string.Empty;
    }

    /// <summary>Clears remembered onboarding inputs and pending credentials.</summary>
    public void ClearRememberedAccount()
    {
        _form++;
        this.ServerUrlInput = ClientBrand.DefaultServerHost;
        this.OrganizationSlugInput = ClientBrand.DefaultOrganizationSlug;
        this.EmailInput = string.Empty;
        this.PasswordInput = string.Empty;
        this.PinnedServer = null;
        this.PendingTofuServer = null;
    }

    /// <summary>Shows the neutral notice that the previous session ended and the user must sign in again.</summary>
    public void ShowSessionEndedNotice()
    {
        this.HasError = true;
        this.ErrorTitle = _loc.Get("SessionEndedTitle");
        this.ErrorMessage = _loc.Get("SessionEndedMessage");
    }

    private void ShowStorageFailure(int form)
    {
        if (form != _form)
        {
            return;
        }

        this.HasError = true;
        this.ErrorTitle = _loc.Get("ErrorDeviceStorageTitle");
        this.ErrorMessage = _loc.Get("ErrorDeviceStorageMessage");
    }

    private void ClearError()
    {
        this.HasError = false;
        this.ErrorTitle = string.Empty;
        this.ErrorMessage = string.Empty;
    }

    internal void Detach() => _loc.LocaleChanged -= this.OnLocaleChanged;

    private void OnLocaleChanged()
        => this.OnPropertyChanged(nameof(this.TofuModalDescription));
}
