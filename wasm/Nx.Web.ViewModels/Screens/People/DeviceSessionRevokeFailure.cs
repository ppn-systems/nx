// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>One device session that "end all" could not end.</summary>
/// <param name="DeviceName">Name of the device.</param>
/// <param name="ErrorKey">Localization key of the reason.</param>
public sealed record DeviceSessionRevokeFailure(string DeviceName, string ErrorKey);
