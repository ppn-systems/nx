// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.LocalStore.Files;
using Xunit;
using static Nx.UI.Tests.Composer.Suggestions.ComposerMentionTests;

namespace Nx.UI.Tests.Rooms.Members;

/// <summary>The word under a member's name is made when it is shown, never kept with the row.</summary>
public sealed class MemberSecondLineTests
{
    [Fact]
    public async Task OpenLists_SayTheRoleInTheNewLanguage()
    {
        MentionHarness h = await MentionHarness.CreateAsync(members:
        [
            Member(1, "An") with { Role = RoomMemberRole.Owner },
            Member(2, "Bình") with { Role = RoomMemberRole.Moderator },
            Member(3, "Chi"),
        ]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = await h.Vm.Room.RoomMembers.ReloadAsync().ConfigureAwait(true);
            h.Vm.MessageComposer.ComposerText = "@";
            LocalizationService loc = h.Vm.L;
            Assert.Equal(["Trưởng nhóm", "Phó nhóm", "Thành viên"], MentionSecondLines(h));
            Assert.Equal(["Trưởng nhóm", "Phó nhóm", string.Empty], h.Vm.Room.RoomMembers.Entries.Select(static e => e.RoleBadgeText));

            loc.Locale = AppLocale.English;

            Assert.Equal([loc.RoleOwnerLabel, loc.RoleModeratorLabel, loc.RoleMemberLabel], MentionSecondLines(h));
            Assert.Equal([loc.RoleOwnerLabel, loc.RoleModeratorLabel, string.Empty], h.Vm.Room.RoomMembers.Entries.Select(static e => e.RoleBadgeText));
            Assert.NotEqual("Trưởng nhóm", loc.RoleOwnerLabel);
        }
    }

    // store-1-members.zip was written when a row still carried the translated word under the name RoleLabel.
    [Fact]
    public async Task MembersStoredByTheVersionBefore_AreShownByName()
    {
        using StoreFolder folder = new();
        _ = Directory.CreateDirectory(folder.Path_);
        using (Stream zip = typeof(MemberSecondLineTests).Assembly.GetManifestResourceStream("store-1-members.zip")!)
        {
            await ZipFile.ExtractToDirectoryAsync(zip, folder.Path_).ConfigureAwait(true);
        }

        IReadOnlyList<ConversationMemberItem> stored;
        LocalWorkspaceStore store = await folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            stored = await store.LoadMembersAsync(StoreFolder.Room).ConfigureAwait(true);
        }

        MentionHarness h = await MentionHarness.CreateAsync(members: stored).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.L.Locale = AppLocale.English;
            h.Vm.MessageComposer.ComposerText = "@";

            Assert.Equal(
                ["Đỗ Thử Nghiệm", "Lê Ví Dụ", "Trần Giả Định"],
                h.Vm.MessageComposer.Autocomplete.Suggestions.Where(static s => s.TargetMemberId is not null).Select(static s => s.Title));
            Assert.Equal([h.Vm.L.RoleOwnerLabel, h.Vm.L.RoleModeratorLabel, h.Vm.L.RoleMemberLabel], MentionSecondLines(h));
        }
    }

    private static IEnumerable<string> MentionSecondLines(MentionHarness h)
        => h.Vm.MessageComposer.Autocomplete.Suggestions.Where(static s => s.TargetMemberId is not null).Select(static s => s.Subtitle);
}
