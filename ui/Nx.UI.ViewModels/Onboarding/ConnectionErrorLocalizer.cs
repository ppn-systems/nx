// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Services;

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
                localization.Get("ErrorInvalidEndpointTitle"),
                localization.Get("ErrorInvalidEndpointMessage")),
            ServerProbeStatus.TlsRequired => (
                localization.Get("ErrorTlsRequiredTitle"),
                localization.Get("ErrorTlsRequiredMessage")),
            ServerProbeStatus.HostKeyMismatch => (
                localization.Get("ErrorHostKeyChangedTitle"),
                localization.Format("ErrorHostKeyChangedMessageFormat", serverUrlInput.Trim())),
            ServerProbeStatus.ProtocolVersionMismatch => (
                localization.Get("ErrorUpgradeRequiredTitle"),
                localization.Format("ErrorUpgradeRequiredMessageFormat", outcome.RequiredProtocolVersion)),
            ServerProbeStatus.TofuConfirmationRequired => (string.Empty, string.Empty),
            ServerProbeStatus.NetworkError or _ => (
                localization.Get("ErrorNetworkTitle"),
                localization.Get("ErrorNetworkDefaultMessage")),
        };

    public static string DescribeSignInFailure(
        LocalizationService localization,
        IdentityAuthFailure failure)
        => failure switch
        {
            IdentityAuthFailure.NotProvisioned => localization.Get("ErrorNotProvisionedMessage"),
            IdentityAuthFailure.InvalidCredentials => localization.Get("ErrorInvalidCredentialsMessage"),
            IdentityAuthFailure.AccountDisabled => localization.Get("ErrorAccountDisabledMessage"),
            IdentityAuthFailure.OrganizationSuspended => localization.Get("ErrorOrganizationSuspendedMessage"),
            IdentityAuthFailure.None
                or IdentityAuthFailure.InvalidRequest
                or IdentityAuthFailure.SessionExpired
                or IdentityAuthFailure.SessionRevoked
                or IdentityAuthFailure.RateLimited
                or IdentityAuthFailure.PasswordChangeRequired
                or IdentityAuthFailure.InsufficientRolePriority
                or _ => localization.Get("ErrorNetworkDefaultMessage"),
        };
}
