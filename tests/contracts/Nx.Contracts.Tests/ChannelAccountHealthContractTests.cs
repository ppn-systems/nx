// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel.Linking;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>
/// Wire guards for channel account health: targeted Zalo re-login and the manager flag on the account list.
/// </summary>
public sealed class ChannelAccountHealthContractTests
{
    [Fact]
    public void QrLoginStatus_AccountMismatch_IsNine()
    {
        Assert.Equal((byte)9, (byte)QrLoginStatus.AccountMismatch);
        string[] names =
        [
            "Starting", "Pending", "Scanned", "Connected", "Expired", "Declined", "Failed", "NotFound", "Cancelled",
        ];
        for (int i = 0; i < names.Length; i++)
        {
            Assert.Equal(names[i], ((QrLoginStatus)i).ToString());
        }
    }

    [Fact]
    public void WireProtocol_Version_IsStillOne() => Assert.Equal((ushort)1, WireProtocol.Version);
}
