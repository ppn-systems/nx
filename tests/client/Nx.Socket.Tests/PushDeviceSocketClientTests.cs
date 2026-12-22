// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Push.C2S;
using Nx.Contracts.Identity.Push.S2C;
using Nx.Socket.Identity;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class PushDeviceSocketClientTests
{
    [Fact]
    public void RequestAndReplyPackets_MapToTheIdentityPushOpcodes()
    {
        Assert.Equal(0x1020, RegisterPushDevice.StaticOpCode);
        Assert.Equal(0x1021, RegisterPushDeviceReply.StaticOpCode);
        Assert.Equal(0x1022, UnregisterPushDevice.StaticOpCode);
        Assert.Equal(IdentityOpCode.RegisterPushDevice, RegisterPushDevice.StaticOpCode);
        Assert.Equal(IdentityOpCode.RegisterPushDeviceReply, RegisterPushDeviceReply.StaticOpCode);
        Assert.Equal(IdentityOpCode.UnregisterPushDevice, UnregisterPushDevice.StaticOpCode);
    }

    [Fact]
    public void WireEnums_KeepTheServerNumericValues()
    {
        Assert.Equal((byte)1, (byte)PushDeviceProvider.Fcm);
        Assert.Equal((byte)2, (byte)PushDeviceProvider.Apns);
        Assert.Equal((byte)3, (byte)PushDeviceProvider.Wns);
        Assert.Equal((byte)1, (byte)PushDevicePlatform.Android);
        Assert.Equal((byte)2, (byte)PushDevicePlatform.Ios);
        Assert.Equal((byte)3, (byte)PushDevicePlatform.MacOs);
        Assert.Equal((byte)4, (byte)PushDevicePlatform.Windows);
    }

    [Fact]
    public void Constructor_RejectsNullSession()
        => _ = Assert.Throws<ArgumentNullException>(() => new PushDeviceSocketClient(null!));
}
