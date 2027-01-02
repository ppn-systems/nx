// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    // Public groups the signed-in user can find but has not joined.
    private readonly List<PublicChannelItem> _openChannels =
    [
        new(Guid.Parse("01930000-0000-7000-8000-000000007001"), "Câu lạc bộ đọc sách", "Mỗi tháng một cuốn sách", 12, false),
        new(Guid.Parse("01930000-0000-7000-8000-000000007002"), "Đào tạo nội bộ", "Lịch học và tài liệu đào tạo", 34, false),
        new(Guid.Parse("01930000-0000-7000-8000-000000007003"), "Thể thao cuối tuần", string.Empty, 8, false),
    ];

    /// <summary>Gives or takes the right to find and join public groups, as a sign-in that arrives later would.</summary>
    public void SetCanJoinPublicChannels(bool canJoin)
    {
        HashSet<string> nodes = [.. this.Account.EffectivePermissions];
        _ = canJoin ? nodes.Add("chat.channel.join_public") : nodes.Remove("chat.channel.join_public");
        this.Account = this.Account with { EffectivePermissions = nodes };
        this.ProfileOfOrganization.RaiseChanged();
    }
}
