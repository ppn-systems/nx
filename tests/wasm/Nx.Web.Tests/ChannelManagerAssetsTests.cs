// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed partial class ChannelManagerAssetsTests
{
    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"@media \(max-width: 600px\)\s*\{[^}]*\.pick\b")]
    private static partial Regex SmallScreenPick();

    [GeneratedRegex(@"HasLoadedMembers\)\s*\{\s*<span[^>]*>@L\[""Channels_Manager_Unknown""\]")]
    private static partial Regex UnknownAfterLoad();

    private static readonly string[] s_keys =
    [
        "Channels_Manager_None", "Channels_Manager_Unknown", "Channels_Manager_Appoint", "Channels_Manager_Change",
        "Channels_Manager_Title", "Channels_Manager_Help", "Channels_Manager_Search", "Channels_Manager_Current",
        "Channels_Manager_Remove", "Channels_Manager_Saved", "Channels_Manager_Removed",
        "Channels_Manager_MembersUnavailable", "Channels_Manager_NoMatch", "Channels_Manager_Assigned",
        "Audit_Name_17", "Audit_Name_18", "Audit_Sentence_17", "Audit_Sentence_18",
        "Audit_Name_19", "Audit_Name_20", "Audit_Name_21", "Audit_Name_22",
        "Audit_Sentence_19", "Audit_Sentence_20", "Audit_Sentence_21", "Audit_Sentence_22",
    ];

    private static string ManagerCss()
    {
        string css = PortalAssets.ReadWwwroot("css/components.css");
        int start = css.IndexOf("/* Channel account manager", StringComparison.Ordinal);
        Assert.True(start >= 0);
        return css[start..];
    }

    [Fact]
    public void ManagerCss_UsesOnlyDesignTokens()
    {
        string css = ManagerCss();

        Assert.DoesNotMatch(HexColor(), css);
        Assert.DoesNotContain("rgb(", css, StringComparison.Ordinal);
        Assert.DoesNotContain("rgba(", css, StringComparison.Ordinal);
        Assert.DoesNotContain("hsl(", css, StringComparison.Ordinal);
    }

    [Fact]
    public void ManagerCss_DefinesFocusWithinSelectedAndSmallScreenRows()
    {
        string css = ManagerCss();

        Assert.Contains(".pick:focus-within", css, StringComparison.Ordinal);
        Assert.Contains(".pick.is-selected", css, StringComparison.Ordinal);
        Assert.Matches(SmallScreenPick(), css);
        Assert.Contains("min(50vh, 320px)", css, StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelsPage_RendersManagerDialogAndBridgesBusyState()
    {
        string page = PortalAssets.ReadSource("Pages/Channels.razor");

        Assert.Contains("ChannelManagerDialog", page, StringComparison.Ordinal);
        Assert.Contains("_picker.IsOpen", page, StringComparison.Ordinal);
        Assert.Contains("_picker.IsBusy", page, StringComparison.Ordinal);
        Assert.Contains("act-manager", page, StringComparison.Ordinal);
        Assert.DoesNotContain("MarkupString", page, StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelsPage_ShowsUnknownOnlyAfterMembersLoaded_AndRestoresFocusAndDisposes()
    {
        string page = PortalAssets.ReadSource("Pages/Channels.razor");
        string dialog = PortalAssets.ReadSource("Components/ChannelManagerDialog.razor");

        Assert.Matches(UnknownAfterLoad(), page);
        Assert.Contains("Channels_Manager_Assigned", page, StringComparison.Ordinal);
        Assert.Contains("opener.FocusAsync()", page, StringComparison.Ordinal);
        Assert.Contains("_picker.Dispose()", page, StringComparison.Ordinal);
        Assert.Contains("_search.FocusAsync()", dialog, StringComparison.Ordinal);
        Assert.Contains("\"Escape\"", dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void ManagerDialog_HasAccessibleRadioRowsAndFixedIds()
    {
        string dialog = PortalAssets.ReadSource("Components/ChannelManagerDialog.razor");

        foreach (string id in new[] { "channel-manager-dialog", "channel-manager-search", "channel-manager-save", "channel-manager-clear" })
        {
            Assert.Contains(id, dialog, StringComparison.Ordinal);
        }

        Assert.Contains("aria-modal=\"true\"", dialog, StringComparison.Ordinal);
        Assert.Contains("type=\"radio\"", dialog, StringComparison.Ordinal);
        Assert.Contains("<fieldset", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("MarkupString", dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void ManagerStrings_ExistInBothLanguagesWithoutBlankValues()
    {
        foreach (string file in new[] { "Resources/Strings.resx", "Resources/Strings.en.resx" })
        {
            Dictionary<string, string> map = XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
                .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
            foreach (string key in s_keys)
            {
                Assert.True(map.TryGetValue(key, out string? value), file + ": " + key);
                Assert.False(string.IsNullOrWhiteSpace(value), file + ": " + key);
            }
        }
    }

    [Fact]
    public void AuditText_KnownActions_IncludeManagerActions()
    {
        Assert.Contains(AuditAction.ChannelAccountManagerSet, AuditText.KnownActions);
        Assert.Contains(AuditAction.ChannelAccountManagerCleared, AuditText.KnownActions);
        Assert.Equal("Audit_Sentence_17", AuditText.SentenceKey(AuditAction.ChannelAccountManagerSet));
        Assert.Equal("Audit_Name_18", AuditText.NameKey(AuditAction.ChannelAccountManagerCleared));
    }

    [Fact]
    public void AuditText_KnownActions_IncludeChannelAccountLifecycleActions()
    {
        AuditAction[] actions =
        [
            AuditAction.ChannelAccountConnected,
            AuditAction.ChannelAccountDisconnected,
            AuditAction.ChannelAccountRelogin,
            AuditAction.ChannelAccountTokenUpdated,
        ];
        foreach (AuditAction action in actions)
        {
            Assert.Contains(action, AuditText.KnownActions);
            Assert.Equal($"Audit_Sentence_{(byte)action}", AuditText.SentenceKey(action));
            Assert.Equal($"Audit_Name_{(byte)action}", AuditText.NameKey(action));
        }
    }
}
