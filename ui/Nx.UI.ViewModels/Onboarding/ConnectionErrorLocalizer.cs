// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;

namespace Nx.UI.ViewModels.Onboarding;

internal static class ConnectionErrorLocalizer
{
    public static (string Title, string Message) DescribeConnectionFailure(
        LocalizationService localization,
        ServerConnectionOutcome outcome,
        string serverUrlInput)
        => outcome.Status switch
        {
            ServerProbeStatus.TrustedPinned => (string.Empty, string.Empty),
            ServerProbeStatus.InvalidEndpoint => (
                localization.ErrorInvalidEndpointTitle,
                localization.ErrorInvalidEndpointMessage),
            ServerProbeStatus.TlsRequired => (
                localization.ErrorTlsRequiredTitle,
                localization.ErrorTlsRequiredMessage),
            ServerProbeStatus.HostKeyMismatch => (
                localization.ErrorHostKeyChangedTitle,
                localization.Format(nameof(LocalizationService.ErrorHostKeyChangedMessageFormat), serverUrlInput.Trim())),
            ServerProbeStatus.ProtocolVersionMismatch => (
                localization.ErrorUpgradeRequiredTitle,
                localization.Format(nameof(LocalizationService.ErrorUpgradeRequiredMessageFormat), outcome.RequiredProtocolVersion)),
            ServerProbeStatus.TofuConfirmationRequired => (string.Empty, string.Empty),
            ServerProbeStatus.NetworkError or _ => (
                localization.ErrorNetworkTitle,
                localization.ErrorNetworkDefaultMessage),
        };

    public static string DescribeSignInFailure(
        LocalizationService localization,
        PasswordSignInOutcome outcome)
        => localization.Get(outcome switch
        {
            { Connection: ServerProbeStatus.NetworkError } => nameof(LocalizationService.ErrorNetworkDefaultMessage),
            { Connection: ServerProbeStatus.ProtocolVersionMismatch } => nameof(LocalizationService.ErrorSignInUpdateRequiredMessage),
            { Failure: IdentityAuthFailure.RateLimited } => nameof(LocalizationService.ErrorSignInRateLimitedMessage),
            { ServerBusy: true } => nameof(LocalizationService.ErrorSignInServerBusyMessage),
            { Failure: IdentityAuthFailure.NotProvisioned } => nameof(LocalizationService.ErrorNotProvisionedMessage),
            { Failure: IdentityAuthFailure.InvalidCredentials } => nameof(LocalizationService.ErrorInvalidCredentialsMessage),
            { Failure: IdentityAuthFailure.AccountDisabled } => nameof(LocalizationService.ErrorAccountDisabledMessage),
            { Failure: IdentityAuthFailure.OrganizationSuspended } => nameof(LocalizationService.ErrorOrganizationSuspendedMessage),
            _ => nameof(LocalizationService.ErrorSignInFailedMessage),
        });
}
