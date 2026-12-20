// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural locks for the shared-media item context menu: routing-only types, host wiring, identical markup, strings.</summary>
public sealed class SharedMediaItemMenuStructureTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static string Workspace(string name) => Read("ui", "Nx.UI.ViewModels", "Workspace", name);

    [Fact]
    public void ItemRoutingTypes_HaveNoLogicOrPlatformReferences()
    {
        string[] banned =
        [
            "IFilePickerService", "IClipboardService", "IWorkspaceSession", "RoomStateCache", "RemoveMessageLocal",
            "SaveToDownloads", "SetTextAsync", "SetImageAsync", "Avalonia", "Nx.Socket", "Nx.Contracts",
        ];

        foreach (string file in new[] { "SharedMediaItemActions.cs", "SharedMediaEntryViewModel.cs", "RoomSharedMediaViewModel.cs" })
        {
            string text = Workspace(file);
            foreach (string needle in banned)
            {
                Assert.DoesNotContain(needle, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void HostWiring_RoutesThroughTheExistingCommands()
    {
        string host = Workspace("WorkspaceViewModel.cs");
        int start = host.IndexOf("new SharedMediaItemActions(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = host.IndexOf(");", host.IndexOf("deleteForMe:", start, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(end > start);
        string call = host[start..end];
        foreach (string needle in new[] { "CopyMessageTextCoreAsync", "CopyPhotoAsync", "ShareMessage", "OpenAttachmentFolderAsync", "DeleteMessageForMeCore" })
        {
            Assert.Contains(needle, call, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("SharePhoto", Workspace("RoomPhotoViewerAdapter.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void DetailsView_TabRows_HaveTheIdenticalContextMenu()
    {
        XDocument doc = XDocument.Parse(Read("ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml"));
        List<XElement> menus = [.. doc.Descendants().Where(e => e.Name.LocalName == "ContextMenu")];
        Assert.Equal(3, menus.Count);

        string first = menus[0].ToString(SaveOptions.DisableFormatting);
        foreach (XElement menu in menus)
        {
            Assert.Equal(first, menu.ToString(SaveOptions.DisableFormatting));
            foreach (XElement item in menu.Descendants().Where(e => e.Name.LocalName == "MenuItem"))
            {
                Assert.Null(item.Attribute("Click"));
            }
        }

        (string Command, string Flag)[] gated =
        [
            ("CopyCommand", "CanCopy"),
            ("ForwardCommand", "CanForward"),
            ("SaveToDeviceCommand", "CanSaveToDevice"),
            ("DownloadCommand", "CanDownloadAttachment"),
        ];

        foreach ((string command, string flag) in gated)
        {
            XElement item = menus[0].Descendants().Single(e => e.Name.LocalName == "MenuItem" && (string?)e.Attribute("Command") == "{Binding " + command + "}");
            Assert.Equal("{Binding " + flag + "}", (string?)item.Attribute("IsVisible"));
        }

        Assert.Equal(3, doc.Descendants().Count(e => e.Name.LocalName == "Border" && (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "SharedMediaItemRow"));
    }

    [Fact]
    public void ItemMenuStrings_ExistInBothResxFiles_AndAreExposedByTheLocalizationService()
    {
        string[] keys = ["MediaItemMenuCopy", "MediaItemMenuForward", "MediaItemMenuSaveToDevice", "MediaItemMenuJumpToMessage", "MediaItemMenuDownload"];
        string vi = Read("ui", "Nx.UI.Core", "Resources", "Strings.resx");
        string en = Read("ui", "Nx.UI.Core", "Resources", "Strings.en.resx");
        string service = Read("ui", "Nx.UI.Core", "Localization", "LocalizationService.Strings.cs");
        foreach (string key in keys)
        {
            Assert.Contains("<data name=\"" + key + "\"", vi, StringComparison.Ordinal);
            Assert.Contains("<data name=\"" + key + "\"", en, StringComparison.Ordinal);
            Assert.Contains("public string " + key + " =>", service, StringComparison.Ordinal);
        }

        Assert.Equal(1, vi.Split("<value>Xóa chỉ ở phía tôi</value>", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void NoMultiSelectInfrastructure_WasAddedHere()
    {
        // The details view already uses IsSelected for unrelated member pickers, so the lock covers the media rows only.
        string entry = Workspace("SharedMediaEntryViewModel.cs");
        string viewText = Read("ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml");
        XDocument doc = XDocument.Parse(viewText);
        Assert.DoesNotContain("IsSelected", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectionMode=\"Multiple\"", viewText, StringComparison.Ordinal);
        foreach (XElement row in doc.Descendants().Where(e => (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "SharedMediaItemRow"))
        {
            Assert.DoesNotContain("IsSelected", row.ToString(SaveOptions.DisableFormatting), StringComparison.Ordinal);
        }
    }
}
