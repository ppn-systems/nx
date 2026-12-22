// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Full truth table of the shared room-settings authorization rule.</summary>
public sealed class RoomSettingsAccessTests
{
    public static TheoryData<bool, bool, bool, bool, bool> Table()
    {
        TheoryData<bool, bool, bool, bool, bool> data = [];
        for (int bits = 0; bits < 16; bits++)
        {
            bool direct = (bits & 8) != 0;
            bool member = (bits & 4) != 0;
            bool moderator = (bits & 2) != 0;
            bool organizationAdmin = (bits & 1) != 0;

            // Expected value written out independently of the production expression.
            bool expected;
            if (direct)
            {
                expected = member;
            }
            else if (organizationAdmin)
            {
                expected = true;
            }
            else
            {
                expected = member && moderator;
            }

            data.Add(direct, member, moderator, organizationAdmin, expected);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Table))]
    public void CanManage_MatchesTruthTable(bool direct, bool member, bool moderator, bool organizationAdmin, bool expected)
        => Assert.Equal(expected, RoomSettingsAccess.CanManage(direct, member, moderator, organizationAdmin));

    [Fact]
    public void CanManage_NamedCases()
    {
        Assert.True(RoomSettingsAccess.CanManage(isDirectRoom: false, isRoomMember: false, isRoomModeratorOrOwner: false, isOrganizationAdminOrOwner: true));
        Assert.False(RoomSettingsAccess.CanManage(isDirectRoom: true, isRoomMember: false, isRoomModeratorOrOwner: false, isOrganizationAdminOrOwner: true));
        Assert.False(RoomSettingsAccess.CanManage(isDirectRoom: false, isRoomMember: false, isRoomModeratorOrOwner: true, isOrganizationAdminOrOwner: false));
        Assert.False(RoomSettingsAccess.CanManage(isDirectRoom: false, isRoomMember: true, isRoomModeratorOrOwner: false, isOrganizationAdminOrOwner: false));
    }
}
