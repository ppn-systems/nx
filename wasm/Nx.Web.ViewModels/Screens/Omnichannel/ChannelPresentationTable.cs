// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>Display data of one channel platform in the admin portal (resource keys only, never capability facts).</summary>
/// <param name="Kind">The platform.</param>
/// <param name="KindLabelKey">The resource key of the human-readable platform label.</param>
/// <param name="AddLabelKey">The resource key of the "add account" button; empty for a platform without one.</param>
/// <param name="QrLogin">The QR login dialog texts of a platform linked by QR code, else null.</param>
/// <param name="AccessToken">The connect dialog texts of a platform linked by access token, else null.</param>
public sealed record ChannelPresentation(
    ChannelKind Kind,
    string KindLabelKey,
    string AddLabelKey = "",
    QrLoginTextKeys? QrLogin = null,
    AccessTokenTextKeys? AccessToken = null);

/// <summary>
/// The one explicit table of portal display data per platform. This table and nothing else in <c>wasm/</c> names a
/// <see cref="ChannelKind"/> member; behaviour differences come from <see cref="ChannelCapabilitiesTable"/>.
/// </summary>
public static class ChannelPresentationTable
{
    private static readonly ChannelPresentation s_zalo = new(
        ChannelKind.ZaloPersonal,
        "Channels_Kind_Zalo",
        "Channels_AddZalo",
        new QrLoginTextKeys(
            AddTitle: "Channels_Login_TitleAdd",
            Warning1: "Channels_Login_Warning_1",
            Warning2: "Channels_Login_Warning_2",
            QrAlt: "Channels_Login_QrAlt",
            Step1: "Channels_Login_Step_1",
            NoResponse: "Channels_Login_NoResponse",
            AccountMismatch: "Channels_Login_AccountMismatch",
            ConnectedToast: "Toast_ChannelConnected"));

    private static readonly ChannelPresentation s_facebook = new(
        ChannelKind.FacebookPage,
        "Channels_Kind_Messenger",
        "Channels_AddFacebook",
        AccessToken: new AccessTokenTextKeys(
            AddTitle: "Channels_Fb_TitleAdd",
            UpdateTitle: "Channels_Fb_TitleUpdate",
            Help: "Channels_Fb_Help",
            StepGet: "Channels_Fb_Step_Get",
            StepPage: "Channels_Fb_Step_Page",
            StepCode: "Channels_Fb_Step_Code",
            ExternalId: "Channels_Fb_PageId",
            ExternalIdHelp: "Channels_Fb_PageId_Help",
            Name: "Channels_Fb_Name",
            NameHelp: "Channels_Fb_Name_Help",
            Token: "Channels_Fb_Token",
            TokenHelp: "Channels_Fb_Token_Help",
            Submit: "Channels_Fb_Submit",
            RetypeHint: "Channels_Fb_RetypeHint",
            ConnectedToast: "Channels_Fb_Connected",
            UpdatedToast: "Channels_Fb_Updated",
            UpdateTokenAction: "Channels_Fb_UpdateToken",
            TokenRejectedHint: "Channels_Fb_TokenRejectedHint",
            DisconnectNote: "Channels_Fb_Disconnect_Note",
            ExternalIdError: "Channels_Fb_Err_PageId",
            NameError: "Channels_Fb_Err_Name",
            TokenError: "Channels_Fb_Err_Token",
            InvalidError: "Channels_Fb_Err_Invalid",
            ConflictError: "Channels_Fb_Err_Conflict",
            NotConfiguredError: "Channels_Fb_Err_NotConfigured",
            NoPermissionError: "Channels_Fb_Err_NoPermission",
            NotFoundError: "Channels_Fb_Err_NotFound"));
    private static readonly ChannelPresentation[] s_all = [s_zalo, s_facebook];

    /// <summary>Gets every registered platform row.</summary>
    public static IReadOnlyList<ChannelPresentation> All => s_all;

    /// <summary>Gets the neutral row returned for a kind with no registered row.</summary>
    public static ChannelPresentation Unknown { get; } = new(default, "Channels_Kind_Unknown");

    /// <summary>Returns the row of <paramref name="kind"/>, or <see cref="Unknown"/> when none is registered.</summary>
    /// <param name="kind">The platform.</param>
    public static ChannelPresentation For(ChannelKind kind)
    {
        for (int i = 0; i < s_all.Length; i++)
        {
            if (s_all[i].Kind == kind)
            {
                return s_all[i];
            }
        }

        return Unknown;
    }
}
