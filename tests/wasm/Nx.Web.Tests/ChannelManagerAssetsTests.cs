// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ChannelManagerAssetsTests
{
    private static readonly string[] s_keys =
    [
        "Channels_Manager_None", "Channels_Manager_Unknown", "Channels_Manager_Appoint", "Channels_Manager_Change",
        "Channels_Manager_Title", "Channels_Manager_Help", "Channels_Manager_Search", "Channels_Manager_Current",
        "Channels_Manager_Remove", "Channels_Manager_Saved", "Channels_Manager_Removed",
        "Channels_Manager_MembersUnavailable", "Channels_Manager_NoMatch", "Channels_Manager_Assigned",
    ];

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
}
