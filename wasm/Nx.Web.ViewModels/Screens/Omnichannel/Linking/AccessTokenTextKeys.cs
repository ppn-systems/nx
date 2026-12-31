// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>Resource keys of the access-token connect texts of one platform (no capability facts).</summary>
public sealed record AccessTokenTextKeys(
    string AddTitle,
    string UpdateTitle,
    string Help,
    string StepGet,
    string StepPage,
    string StepCode,
    string ExternalId,
    string ExternalIdHelp,
    string Name,
    string NameHelp,
    string Token,
    string TokenHelp,
    string Submit,
    string RetypeHint,
    string ConnectedToast,
    string UpdatedToast,
    string UpdateTokenAction,
    string TokenRejectedHint,
    string DisconnectNote,
    string ExternalIdError,
    string NameError,
    string TokenError,
    string InvalidError,
    string ConflictError,
    string NotConfiguredError,
    string NoPermissionError,
    string NotFoundError);
