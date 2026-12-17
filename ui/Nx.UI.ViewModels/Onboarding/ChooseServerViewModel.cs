// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>
/// ViewModel for the Choose Server &amp; Tenant Registry verification flow before OIDC sign-in.
/// </summary>
public sealed partial class ChooseServerViewModel : ObservableObject
{
    private readonly IServerDiscoveryGateway _discoveryGateway;
    private readonly NxLocalizationService _loc;
    private readonly Func<VerifiedServerProfile, string, Task> _onOidcSignInRequested;
    private readonly Action _onShowcaseRequested;
    private readonly Action _onCancelRequested;

    /// <summary>Initializes a new <see cref="ChooseServerViewModel"/>.</summary>
    public ChooseServerViewModel(
        IServerDiscoveryGateway discoveryGateway,
        NxLocalizationService localization,
        Func<VerifiedServerProfile, string, Task> onOidcSignInRequested,
        Action onShowcaseRequested,
        Action onCancelRequested)
    {
        ArgumentNullException.ThrowIfNull(discoveryGateway);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onOidcSignInRequested);
        ArgumentNullException.ThrowIfNull(onShowcaseRequested);
        ArgumentNullException.ThrowIfNull(onCancelRequested);

        _discoveryGateway = discoveryGateway;
        _loc = localization;
        _onOidcSignInRequested = onOidcSignInRequested;
        _onShowcaseRequested = onShowcaseRequested;
        _onCancelRequested = onCancelRequested;

        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>Server URL or hostname input entered by the user.</summary>
    [ObservableProperty]
    public partial string ServerUrlInput { get; set; } = string.Empty;

    /// <summary>Whether discovery or sign-in is in flight.</summary>
    [ObservableProperty]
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

    /// <summary>Verified server profile ready for OIDC sign-in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerifiedServer))]
    [NotifyPropertyChangedFor(nameof(VerifiedServerName))]
    [NotifyPropertyChangedFor(nameof(VerifiedServerHost))]
    [NotifyPropertyChangedFor(nameof(VerifiedServerId))]
    [NotifyPropertyChangedFor(nameof(VerifiedKeyFingerprint))]
    [NotifyPropertyChangedFor(nameof(VerifiedDeploymentBadge))]
    public partial VerifiedServerProfile? VerifiedServer { get; set; }

    /// <summary>Whether a user already has at least one active server scope and can cancel.</summary>
    [ObservableProperty]
    public partial bool CanCancel { get; set; }

    /// <summary>True when <see cref="VerifiedServer"/> has passed activation and key-pin checks.</summary>
    public bool HasVerifiedServer => this.VerifiedServer is not null;

    /// <summary>Display name of the verified server.</summary>
    public string VerifiedServerName => this.VerifiedServer?.DisplayName ?? string.Empty;

    /// <summary>Origin host of the verified server.</summary>
    public string VerifiedServerHost => this.VerifiedServer?.OriginUrl ?? string.Empty;

    /// <summary>Tenant Registry server identifier.</summary>
    public string VerifiedServerId => this.VerifiedServer?.ServerId ?? string.Empty;

    /// <summary>Shortened pinned X25519 key fingerprint shown for verification.</summary>
    public string VerifiedKeyFingerprint
    {
        get
        {
            string? key = this.VerifiedServer?.ServerPublicKeyHex;
            if (string.IsNullOrEmpty(key) || key.Length < 16)
            {
                return string.Empty;
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{key[..8]}…{key[^8..]}");
        }
    }

    /// <summary>Deployment badge (<c>SaaS</c> or <c>Self-host</c>).</summary>
    public string VerifiedDeploymentBadge
        => string.Equals(this.VerifiedServer?.Deployment, "selfhost", StringComparison.OrdinalIgnoreCase)
            ? "Self-host"
            : "SaaS Cloud";

    /// <summary>Localized hero headline.</summary>
    public string HeroTitle => _loc.Pick(
        "Kết nối máy chủ tổ chức của bạn",
        "Connect to your organization server");

    /// <summary>Localized hero subtitle.</summary>
    public string HeroSubtitle => _loc.Pick(
        "Chat nội bộ chuẩn doanh nghiệp & hộp thư đa kênh Zalo / Facebook trên cùng một giao diện bảo mật.",
        "Internal team messaging & Zalo / Facebook omnichannel inbox in one pinned workspace.");

    /// <summary>Localized input label.</summary>
    public string ServerInputLabel => _loc.Pick("Địa chỉ máy chủ (HTTPS)", "Server address (HTTPS)");

    /// <summary>Localized verify button label.</summary>
    public string VerifyButtonLabel => _loc.Pick("Xác minh máy chủ", "Verify server");

    /// <summary>Localized Google sign-in button label.</summary>
    public string GoogleButtonLabel => _loc.Pick("Đăng nhập với Google", "Continue with Google");

    /// <summary>Localized Entra sign-in button label.</summary>
    public string EntraButtonLabel => _loc.Pick("Đăng nhập với Microsoft Entra", "Continue with Microsoft Entra");

    /// <summary>Localized showcase button label.</summary>
    public string ShowcaseButtonLabel => _loc.Pick("Trải nghiệm Giao diện Mẫu (Showcase)", "Explore Interactive Showcase");

    /// <summary>Verifies discovery and activation proof without allowing any key-pin bypass.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task VerifyServerAsync(CancellationToken ct)
    {
        this.HasError = false;
        this.ErrorTitle = string.Empty;
        this.ErrorMessage = string.Empty;
        this.VerifiedServer = null;

        this.IsBusy = true;
        try
        {
            ServerVerificationOutcome outcome = await _discoveryGateway
                .VerifyServerAsync(this.ServerUrlInput, ct)
                .ConfigureAwait(true);

            if (outcome.Succeeded && outcome.Profile is not null)
            {
                this.VerifiedServer = outcome.Profile;
                return;
            }

            this.HasError = true;
            (this.ErrorTitle, this.ErrorMessage) = this.DescribeFailure(outcome.Failure, outcome.Detail);
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Starts Google OIDC + PKCE sign-in for the verified server.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task SignInGoogleAsync()
        => this.VerifiedServer is null ? Task.CompletedTask : _onOidcSignInRequested(this.VerifiedServer, "google");

    /// <summary>Starts Microsoft Entra OIDC + PKCE sign-in for the verified server.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task SignInEntraAsync()
        => this.VerifiedServer is null ? Task.CompletedTask : _onOidcSignInRequested(this.VerifiedServer, "entra");

    /// <summary>Opens the rich offline Vietnamese + Omnichannel showcase workspace.</summary>
    [RelayCommand]
    private void EnterShowcase() => _onShowcaseRequested();

    /// <summary>Cancels adding a server when at least one workspace scope is active.</summary>
    [RelayCommand]
    private void Cancel() => _onCancelRequested();

    private void OnLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.HeroTitle));
        this.OnPropertyChanged(nameof(this.HeroSubtitle));
        this.OnPropertyChanged(nameof(this.ServerInputLabel));
        this.OnPropertyChanged(nameof(this.VerifyButtonLabel));
        this.OnPropertyChanged(nameof(this.GoogleButtonLabel));
        this.OnPropertyChanged(nameof(this.EntraButtonLabel));
        this.OnPropertyChanged(nameof(this.ShowcaseButtonLabel));
    }

    private (string Title, string Message) DescribeFailure(ServerVerificationFailure failure, string detail)
        => failure switch
        {
            ServerVerificationFailure.None => (string.Empty, string.Empty),
            ServerVerificationFailure.InvalidUrl => (
                _loc.Pick("Địa chỉ không hợp lệ", "Invalid server address"),
                _loc.Pick("Vui lòng nhập tên miền hợp lệ, ví dụ chat.congty.vn", "Please enter a valid hostname such as chat.company.com.")),
            ServerVerificationFailure.HttpsRequired => (
                _loc.Pick("Yêu cầu kết nối HTTPS", "HTTPS required"),
                _loc.Pick("Máy chủ sản phẩm bắt buộc sử dụng HTTPS để bảo vệ thông tin định danh.", "Production servers must use HTTPS.")),
            ServerVerificationFailure.UnactivatedOrInvalidSignature => (
                _loc.Pick("Máy chủ chưa được kích hoạt", "Server not activated"),
                _loc.Pick("Chứng thực kích hoạt Tenant Registry không hợp lệ hoặc đã hết hạn. Kết nối bị từ chối.", "Tenant Registry activation proof is invalid or expired. Connection rejected.")),
            ServerVerificationFailure.InvalidPublicKey => (
                _loc.Pick("Khóa công khai X25519 không khớp", "Invalid server public key"),
                _loc.Pick("Khóa định danh máy chủ không hợp lệ. Không thể bỏ qua bước ghim khóa.", "Server X25519 key is invalid. Key pinning cannot be bypassed.")),
            ServerVerificationFailure.ClientUpgradeRequired => (
                _loc.Pick("Cần cập nhật ứng dụng", "Client update required"),
                _loc.Pick("Phiên bản ứng dụng hiện tại không khớp giao thức máy chủ.", "Please update Nx to match the server wire protocol.")),
            ServerVerificationFailure.NetworkError or _ => (
                _loc.Pick("Không thể kết nối máy chủ", "Could not reach server"),
                string.IsNullOrWhiteSpace(detail)
                    ? _loc.Pick("Không tải được tài liệu khám phá /.well-known/nx-chat.", "Failed to fetch /.well-known/nx-chat.")
                    : detail),
        };
}
