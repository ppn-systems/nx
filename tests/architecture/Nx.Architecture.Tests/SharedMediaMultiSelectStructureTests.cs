// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural locks for the media storage panel multi-select mode.</summary>
public sealed class SharedMediaMultiSelectStructureTests
{
    private static readonly XNamespace s_x = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static string Workspace(string name) => Read("ui", "Nx.UI.ViewModels", "Workspace", name);

    private static string Body(string text, string signature)
    {
        int start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int open = text.IndexOf('{', start);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}' && --depth == 0)
            {
                return text[open..(i + 1)];
            }
        }

        throw new InvalidOperationException("Unbalanced braces after " + signature);
    }

    [Fact]
    public void BulkActions_OnlyRouteThroughTheEntryCommands()
    {
        string room = Workspace("RoomSharedMediaViewModel.cs");
        string download = Body(room, "Task BulkDownloadAsync()");
        string delete = Body(room, "void BulkDeleteForMe()");

        Assert.Contains("DownloadCommand", download, StringComparison.Ordinal);
        Assert.Contains("_isSharingBlocked()", download, StringComparison.Ordinal);
        Assert.Contains("DeleteForMeCommand", delete, StringComparison.Ordinal);
        foreach (string body in new[] { download, delete })
        {
            foreach (string banned in new[] { "_download", "_itemActions", "IFilePickerService", "SaveFileAsync", "RoomStateCache" })
            {
                Assert.DoesNotContain(banned, body, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void TabChange_ClearsSelection_ViaTheDetailsDrawerSubPane()
    {
        string host = Workspace("WorkspaceViewModel.cs");
        int sub = host.IndexOf("this.DetailsDrawer.PropertyChanged", StringComparison.Ordinal);
        Assert.True(sub >= 0);
        string handler = host[sub..Math.Min(host.Length, sub + 400)];
        Assert.Contains("nameof(DetailsDrawerViewModel.SubPane)", handler, StringComparison.Ordinal);
        Assert.Contains("SharedMedia.ClearSelection", handler, StringComparison.Ordinal);

        foreach (string text in new[] { Workspace("DetailsDrawerViewModel.cs"), Read("app", "Nx.Shell", "Services", "SocketWorkspaceSession.cs") })
        {
            Assert.DoesNotContain("ClearSelection", text, StringComparison.Ordinal);
            Assert.DoesNotContain("IsSelecting", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DetailsView_SelectionMarkup_ExistsOnAllThreeRows()
    {
        XDocument doc = XDocument.Parse(Read("ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml"));
        List<XElement> rows = [.. doc.Descendants().Where(e => e.Name.LocalName == "Border" && (string?)e.Attribute(s_x + "Name") == "SharedMediaItemRow")];
        Assert.Equal(3, rows.Count);
        foreach (XElement row in rows)
        {
            XElement toggle = row.Descendants().Single(e => (string?)e.Attribute(s_x + "Name") == "MediaItemSelectToggle");
            Assert.Equal("{Binding ToggleSelectionCommand}", (string?)toggle.Attribute("Command"));
            XElement check = row.Descendants().Single(e => (string?)e.Attribute(s_x + "Name") == "MediaItemSelectCheck");
            Assert.Equal("False", (string?)check.Attribute("IsHitTestVisible"));
            Assert.All(row.DescendantsAndSelf().Where(e => e.Name.LocalName != "ContextMenu"), e => Assert.Null(e.Attribute("Click")));
        }

        XElement bar = doc.Descendants().Single(e => (string?)e.Attribute(s_x + "Name") == "MediaSelectionBar");
        foreach (string name in new[] { "MediaSelectEnter", "MediaSelectionCount", "MediaSelectionDownload", "MediaSelectionDeleteForMe", "MediaSelectionDone" })
        {
            _ = bar.Descendants().Single(e => (string?)e.Attribute(s_x + "Name") == name);
        }

        Assert.Contains("SharedMedia.CanBulkDownload", BoundPaths(bar, "MediaSelectionDownload"), StringComparison.Ordinal);
        Assert.Contains("SharedMedia.CanBulkDeleteForMe", BoundPaths(bar, "MediaSelectionDeleteForMe"), StringComparison.Ordinal);
        Assert.All(bar.DescendantsAndSelf(), e => Assert.Null(e.Attribute("Click")));

        List<XElement> menus = [.. doc.Descendants().Where(e => e.Name.LocalName == "ContextMenu")];
        Assert.Equal(3, menus.Count);
        string first = menus[0].ToString(SaveOptions.DisableFormatting);
        Assert.All(menus, m => Assert.Equal(first, m.ToString(SaveOptions.DisableFormatting)));
    }

    private static string BoundPaths(XElement bar, string name)
    {
        XElement button = bar.Descendants().Single(e => (string?)e.Attribute(s_x + "Name") == name);
        return button.ToString(SaveOptions.DisableFormatting);
    }

    [Fact]
    public void SelectionStrings_ExistInBothResxFiles_AndAreExposed()
    {
        string[] keys = ["MediaSelectButton", "MediaSelectDoneButton", "MediaSelectionCountFormat"];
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
}
