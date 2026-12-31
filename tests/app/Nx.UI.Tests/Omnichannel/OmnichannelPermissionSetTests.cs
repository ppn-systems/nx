// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

public sealed class OmnichannelPermissionSetTests
{
    [Fact]
    public void HasSameGrantsAs_IgnoresOrderAndCase()
    {
        OmnichannelPermissionSet left = OmnichannelPermissionSet.Create(["a", "B"]);
        OmnichannelPermissionSet right = OmnichannelPermissionSet.Create(["b", "A"]);

        Assert.True(left.HasSameGrantsAs(right));
        Assert.True(right.HasSameGrantsAs(left));
    }

    [Fact]
    public void HasSameGrantsAs_DetectsAddedAndRemovedNode()
    {
        OmnichannelPermissionSet small = OmnichannelPermissionSet.Create(["a"]);
        OmnichannelPermissionSet large = OmnichannelPermissionSet.Create(["a", "b"]);
        OmnichannelPermissionSet other = OmnichannelPermissionSet.Create(["a", "c"]);

        Assert.False(small.HasSameGrantsAs(large));
        Assert.False(large.HasSameGrantsAs(small));
        Assert.False(large.HasSameGrantsAs(other));
    }

    [Fact]
    public void HasSameGrantsAs_EmptyAndNull()
    {
        Assert.True(OmnichannelPermissionSet.Empty.HasSameGrantsAs(OmnichannelPermissionSet.Create([])));
        Assert.False(OmnichannelPermissionSet.Create([OmnichannelPermissions.Read]).HasSameGrantsAs(OmnichannelPermissionSet.Empty));
        Assert.False(OmnichannelPermissionSet.Empty.HasSameGrantsAs(null));
    }
}
