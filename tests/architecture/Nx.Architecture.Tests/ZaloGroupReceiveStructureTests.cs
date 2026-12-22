// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Zalo group administration (create, rename, members, roles) stays forbidden.</summary>
public sealed class ZaloGroupReceiveStructureTests
{
    [Fact]
    public void ZaloConnector_CallsNoGroupAdministrationApi()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(files);
        string[] banned = ["CreateGroup", "AddUserToGroup", "RemoveUserFromGroup", "ChangeGroupName", "DisperseGroup", "UpdateGroupSettings", "ChangeGroupOwner"];

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string name in banned)
            {
                Assert.False(text.Contains(name, StringComparison.Ordinal), $"{ChannelKindUsageScanner.Relative(file)} references group administration API {name}.");
            }
        }
    }
}
