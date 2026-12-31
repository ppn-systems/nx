// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>Resource keys of the QR login dialog texts that name a platform.</summary>
/// <param name="AddTitle">Dialog title when a new account is added.</param>
/// <param name="Warning1">First paragraph of the terms-of-service warning.</param>
/// <param name="Warning2">Second paragraph of the terms-of-service warning.</param>
/// <param name="QrAlt">Alternative text of the QR image.</param>
/// <param name="Step1">First scanning step.</param>
/// <param name="NoResponse">Text shown when the connector did not answer.</param>
/// <param name="AccountMismatch">Text shown when another account than the targeted one scanned the code.</param>
/// <param name="ConnectedToast">Toast shown once the account is connected.</param>
public sealed record QrLoginTextKeys(
    string AddTitle,
    string Warning1,
    string Warning2,
    string QrAlt,
    string Step1,
    string NoResponse,
    string AccountMismatch,
    string ConnectedToast);
