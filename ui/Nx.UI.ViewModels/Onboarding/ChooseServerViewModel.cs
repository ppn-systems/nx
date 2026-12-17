// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Identity;
using Nx.Socket.Trust;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>
/// ViewModel for direct Nalix WebSocket probing, SSH-style TOFU key-pin confirmation,
/// and standalone Email+Password / OIDC sign-in for pre-provisioned organizations and members.
/// </summary>
public sealed partial class ChooseServerViewModel : ObservableObject
{
    private readonly IServerConnectionGateway _gateway;
    private readonly LocalizationService _loc;
    private readonly Func<IWorkspaceSession, Task> _onSessionSignedIn;
    private readonly Func<PinnedServerEndpoint, string, Task> _onOidcSignInRequested;
    private readonly Action _onShowcaseRequested;
    private readonly Action _onCancelRequested;

    /// <summary>Initializes a new <see cref="ChooseServerViewModel"/>.</summary>
    public ChooseServerViewModel(
        IServerConnectionGateway gateway,
        LocalizationService localization,
        Func<IWorkspaceSession, Task> onSessionSignedIn,
        Func<PinnedServerEndpoint, string, Task> onOidcSignInRequested,
        Action onShowcaseRequested,
        Action onCancelRequested)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onSessionSignedIn);
        ArgumentNullException.ThrowIfNull(onOidcSignInRequested);
        ArgumentNullException.ThrowIfNull(onShowcaseRequested);
        ArgumentNullException.ThrowIfNull(onCancelRequested);

        _gateway = gateway;
        _loc = localization;
        _onSessionSignedIn = onSessionSignedIn;
        _onOidcSignInRequested = onOidcSignInRequested;
        _onShowcaseRequested = onShowcaseRequested;
        _onCancelRequested = onCancelRequested;

        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Server WebSocket address or host input entered by the user.</summary>
    [ObservableProperty]
    public partial string ServerUrlInput { get; set; } = string.Empty;

    /// <summary>Target organization slug for pre-provisioned account sign-in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial string OrganizationSlugInput { get; set; } = string.Empty;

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
    [NotifyPropertyChangedFor(nameof(PinnedWebSocketUrl))]
    [NotifyPropertyChangedFor(nameof(PinnedSshFingerprint))]
    [NotifyPropertyChangedFor(nameof(CanSignInWithPassword))]
    public partial PinnedServerEndpoint? PinnedServer { get; set; }

    /// <summary>Pending unknown server awaiting SSH-style TOFU user confirmation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTofuPromptOpen))]
    [NotifyPropertyChangedFor(nameof(TofuPromptHostKey))]
    [NotifyPropertyChangedFor(nameof(TofuPromptWebSocketUrl))]
    [NotifyPropertyChangedFor(nameof(TofuPromptFingerprint))]
    [NotifyPropertyChangedFor(nameof(TofuPromptPublicKeyHex))]
    [NotifyPropertyChangedFor(nameof(TofuModalDescription))]
    public partial PinnedServerEndpoint? PendingTofuServer { get; set; }

    /// <summary>Whether a user already has at least one active workspace scope and can cancel.</summary>
    [ObservableProperty]
    public partial bool CanCancel { get; set; }

    /// <summary>True when <see cref="PinnedServer"/> is trusted and pinned in <c>IKnownHostStore</c>.</summary>
    public bool HasPinnedServer => this.PinnedServer is not null;

    /// <summary>True when the SSH TOFU fingerprint confirmation modal should be visible.</summary>
    public bool IsTofuPromptOpen => this.PendingTofuServer is not null;

    /// <summary>Pinned host key (<c>host:port</c>).</summary>
    public string PinnedHostKey => this.PinnedServer?.HostKey ?? string.Empty;

    /// <summary>Pinned WebSocket URL.</summary>
    public string PinnedWebSocketUrl => this.PinnedServer?.WebSocketUrl ?? string.Empty;

    /// <summary>Pinned SSH SHA-256 fingerprint.</summary>
    public string PinnedSshFingerprint => this.PinnedServer?.SshFingerprint ?? string.Empty;

    /// <summary>Pending TOFU host key.</summary>
    public string TofuPromptHostKey => this.PendingTofuServer?.HostKey ?? string.Empty;

    /// <summary>Pending TOFU WebSocket URL.</summary>
    public string TofuPromptWebSocketUrl => this.PendingTofuServer?.WebSocketUrl ?? string.Empty;

    /// <summary>Pending TOFU SSH SHA-256 fingerprint.</summary>
    public string TofuPromptFingerprint => this.PendingTofuServer?.SshFingerprint ?? string.Empty;

    /// <summary>Shortened hex preview of the pending TOFU X25519 key.</summary>
    public string TofuPromptPublicKeyHex
        => ServerKeyFingerprint.FormatShortHex(this.PendingTofuServer?.ServerPublicKeyHex);

    /// <summary>Localized SSH TOFU warning description formatted with the pending host key.</summary>
    public string TofuModalDescription
        => this.PendingTofuServer is null
            ? string.Empty
            : _loc.Format("TofuModalDescriptionFormat", this.PendingTofuServer.HostKey);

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

        this.IsBusy = true;
        try
        {
            ServerConnectionOutcome outcome = await _gateway
                .ProbeServerAsync(this.ServerUrlInput, ct)
                .ConfigureAwait(true);

            if (outcome.Succeeded && outcome.PinnedServer is not null)
            {
                this.PinnedServer = outcome.PinnedServer;
                return;
            }

            if (outcome.Failure == ServerConnectionFailure.TofuConfirmationRequired
                && outcome.PendingTofuServer is not null)
            {
                this.PendingTofuServer = outcome.PendingTofuServer;
                return;
            }

            this.HasError = true;
            (this.ErrorTitle, this.ErrorMessage) = this.DescribeConnectionFailure(outcome);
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
        this.IsBusy = true;
        try
        {
            PinnedServerEndpoint pinned = await _gateway
                .TrustAndPinHostAsync(pending, ct)
                .ConfigureAwait(true);

            this.PendingTofuServer = null;
            this.PinnedServer = pinned;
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
                this.PasswordInput = string.Empty;
                await _onSessionSignedIn(outcome.Session).ConfigureAwait(true);
                return;
            }

            this.HasError = true;
            this.ErrorTitle = _loc.Get("ErrorSignInTitle");
            this.ErrorMessage = this.DescribeSignInFailure(outcome.Failure);
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Starts Google OIDC + PKCE sign-in for the pinned server.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task SignInGoogleAsync()
        => this.PinnedServer is null ? Task.CompletedTask : _onOidcSignInRequested(this.PinnedServer, "google");

    /// <summary>Starts Microsoft Entra OIDC + PKCE sign-in for the pinned server.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task SignInEntraAsync()
        => this.PinnedServer is null ? Task.CompletedTask : _onOidcSignInRequested(this.PinnedServer, "entra");

    /// <summary>Opens the rich offline Vietnamese + Omnichannel showcase workspace.</summary>
    [RelayCommand]
    private void EnterShowcase() => _onShowcaseRequested();

    /// <summary>Cancels adding a server when at least one workspace scope is active.</summary>
    [RelayCommand]
    private void Cancel() => _onCancelRequested();

    private void ClearError()
    {
        this.HasError = false;
        this.ErrorTitle = string.Empty;
        this.ErrorMessage = string.Empty;
    }

    private void OnLocaleChanged()
        => this.OnPropertyChanged(nameof(this.TofuModalDescription));

    private (string Title, string Message) DescribeConnectionFailure(ServerConnectionOutcome outcome)
        => outcome.Failure switch
        {
            ServerConnectionFailure.None => (string.Empty, string.Empty),
            ServerConnectionFailure.InvalidEndpoint => (
                _loc.Get("ErrorInvalidEndpointTitle"),
                _loc.Get("ErrorInvalidEndpointMessage")),
            ServerConnectionFailure.TlsRequired => (
                _loc.Get("ErrorTlsRequiredTitle"),
                _loc.Get("ErrorTlsRequiredMessage")),
            ServerConnectionFailure.HostKeyMismatch => (
                _loc.Get("ErrorHostKeyChangedTitle"),
                _loc.Format("ErrorHostKeyChangedMessageFormat", this.ServerUrlInput.Trim())),
            ServerConnectionFailure.ClientUpgradeRequired => (
                _loc.Get("ErrorUpgradeRequiredTitle"),
                _loc.Format("ErrorUpgradeRequiredMessageFormat", outcome.RequiredProtocolVersion)),
            ServerConnectionFailure.TofuConfirmationRequired => (string.Empty, string.Empty),
            ServerConnectionFailure.NetworkError or _ => (
                _loc.Get("ErrorNetworkTitle"),
                string.IsNullOrWhiteSpace(outcome.Detail)
                    ? _loc.Get("ErrorNetworkDefaultMessage")
                    : outcome.Detail),
        };

    private string DescribeSignInFailure(IdentityAuthFailure failure)
        => failure switch
        {
            IdentityAuthFailure.NotProvisioned => _loc.Get("ErrorNotProvisionedMessage"),
            IdentityAuthFailure.InvalidCredentials => _loc.Get("ErrorInvalidCredentialsMessage"),
            IdentityAuthFailure.AccountDisabled => _loc.Get("ErrorAccountDisabledMessage"),
            IdentityAuthFailure.OrganizationSuspended => _loc.Get("ErrorOrganizationSuspendedMessage"),
            IdentityAuthFailure.None
                or IdentityAuthFailure.InvalidRequest
                or IdentityAuthFailure.InvalidToken
                or IdentityAuthFailure.NonceMismatch
                or IdentityAuthFailure.TenantNotAllowed
                or IdentityAuthFailure.ServerUnactivated
                or IdentityAuthFailure.RegistryUnavailable
                or IdentityAuthFailure.SessionExpired
                or IdentityAuthFailure.SessionRevoked
                or IdentityAuthFailure.RateLimited
                or IdentityAuthFailure.PasswordChangeRequired
                or IdentityAuthFailure.InsufficientRolePriority
                or _ => _loc.Get("ErrorNetworkDefaultMessage"),
        };
}
