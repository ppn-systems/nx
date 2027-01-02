// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

public sealed class TagsScreenTests
{
    private static readonly TagSnapshot s_vip = new(Guid.CreateVersion7(), "Khách quen", 0xFF1E88E5, 0, false);
    private static readonly TagSnapshot s_old = new(Guid.CreateVersion7(), "Cũ", 0xFF43A047, 1, true);

    private sealed class Fake
    {
        public ITagSocketClient Client { get; } = Substitute.For<ITagSocketClient>();

        public Action<IReadOnlyList<TagSnapshot>>? Push { get; private set; }

        public IDisposable Subscription { get; } = Substitute.For<IDisposable>();

        public Fake(params TagSnapshot[] tags)
        {
            this.Returns(OpStatus.Ok, tags);
            _ = this.Client.SubscribeTagsChanged(Arg.Do<Action<IReadOnlyList<TagSnapshot>>>(cb => this.Push = cb)).Returns(this.Subscription);
            _ = this.Client.UpsertTagAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new UpsertTagOutcome(OpStatus.Ok, Guid.CreateVersion7())));
            _ = this.Client.ArchiveTagAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        }

        public void Returns(OpStatus status, params TagSnapshot[] tags)
            => _ = this.Client.ListTagsAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListTagsOutcome(status, tags)));
    }

    private static async Task<(TagsScreen Screen, Fake Fake)> LoadAsync(params string[] permissions)
    {
        Fake fake = new(s_vip, s_old);
        using TagsScreen screen = new(() => fake.Client, new PermissionSet(permissions.Length == 0 ? ["*"] : permissions).Has);
        await screen.LoadAsync().ConfigureAwait(true);
        return (screen, fake);
    }

    [Fact]
    public async Task Load_AsksOnceWithArchived_AndSeparatesThem()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();

        _ = await fake.Client.Received(1).ListTagsAsync(true, Arg.Any<CancellationToken>());
        Assert.Equal([s_vip], screen.Active);
        Assert.Equal([s_old], screen.Archived);
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationRead, false)]
    [InlineData(AdminPermissions.ConversationAssign, true)]
    public async Task CanManage_FollowsTheAssignRight(string permission, bool expected)
    {
        (TagsScreen screen, _) = await LoadAsync(permission);

        Assert.Equal(expected, screen.CanManage);
    }

    [Fact]
    public async Task APushAfterARefusedLoad_ShowsTheCatalogWithoutTheError()
    {
        Fake fake = new(s_vip);
        fake.Returns(OpStatus.Fault);
        using TagsScreen screen = new(() => fake.Client, new PermissionSet(["*"]).Has);
        await screen.LoadAsync().ConfigureAwait(true);
        Assert.False(screen.IsLoaded);

        fake.Push!([s_vip]);

        Assert.True(screen.IsLoaded);
        Assert.Null(screen.ListErrorKey);
        Assert.Equal([s_vip], screen.Active);
    }

    [Fact]
    public async Task Load_Refused_ShowsForbidden()
    {
        Fake fake = new();
        fake.Returns(OpStatus.Forbidden);
        using TagsScreen screen = new(() => fake.Client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal("Error_Forbidden", screen.ListErrorKey);
        Assert.False(screen.IsLoaded);
    }

    [Fact]
    public async Task Load_Failed_ShowsNetworkError_AndRetryLoads()
    {
        Fake fake = new();
        _ = fake.Client.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(
            static _ => throw new IOException("gone"),
            static _ => Task.FromResult(new ListTagsOutcome(OpStatus.Ok, [s_vip])));
        using TagsScreen screen = new(() => fake.Client, static _ => true);

        await screen.LoadAsync();
        Assert.Equal("Error_Network", screen.ListErrorKey);
        await screen.LoadAsync();

        Assert.Null(screen.ListErrorKey);
        Assert.Equal([s_vip], screen.Active);
    }

    [Fact]
    public async Task Save_SendsTrimmedNameAndKeepsAnUntouchedOffPaletteColour()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_vip with { ColorArgb = 0xFF123456 });
        fake.Returns(OpStatus.Ok, s_vip with { ColorArgb = 0xFF123456 });
        await screen.LoadAsync();
        screen.Draft!.Name = "  Ưu tiên ";

        Assert.True(await screen.SaveAsync());

        _ = await fake.Client.Received(1).UpsertTagAsync(s_vip.TagId, "Ưu tiên", 0xFF123456, Arg.Any<CancellationToken>());
        Assert.Null(screen.Draft);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Tags_Error_Duplicate")]
    [InlineData(OpStatus.Invalid, "Tags_Error_Invalid")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    [InlineData(OpStatus.RateLimited, "Error_RateLimited")]
    public async Task Save_Refused_ExplainsAndKeepsTheText(OpStatus status, string key)
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        _ = fake.Client.UpsertTagAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new UpsertTagOutcome(status, Guid.Empty)));
        screen.OpenCreate();
        screen.Draft!.Name = "Khách quen";

        Assert.False(await screen.SaveAsync());

        Assert.Equal(key, screen.EditorErrorKey);
        Assert.Equal(status == OpStatus.Conflict ? FormField.Name : FormField.None, screen.FieldInError);
        Assert.Equal("Khách quen", screen.Draft?.Name);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("12345678901234567890123456789012345678901")]
    public async Task Save_NameOutOfRange_IsExplainedWithoutARequest(string name)
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.OpenCreate();
        screen.Draft!.Name = name;

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Tags_Error_Name", screen.EditorErrorKey);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().UpsertTagAsync(default, default!, default, default);
    }

    [Fact]
    public async Task Save_NewTagAtTheLimit_IsExplainedWithoutARequest()
    {
        Fake fake = new([.. Enumerable.Range(0, TagsScreen.MaxActiveTags).Select(i => s_vip with { TagId = Guid.CreateVersion7(), Name = "t" + i })]);
        using TagsScreen screen = new(() => fake.Client, static _ => true);
        await screen.LoadAsync();
        screen.OpenCreate();
        screen.Draft!.Name = "one more";

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Tags_Error_Limit", screen.EditorErrorKey);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().UpsertTagAsync(default, default!, default, default);
    }

    [Fact]
    public async Task RemoteChange_ToTheEditedTag_IsAnnouncedAndBlocksSaveUntilChosen()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_vip);
        screen.Draft!.Name = "Của tôi";

        fake.Push!([s_vip with { Name = "Của người khác" }, s_old]);

        Assert.True(screen.ChangedElsewhere);
        Assert.Equal("Của tôi", screen.Draft.Name);
        Assert.False(await screen.SaveAsync());
        _ = await fake.Client.DidNotReceiveWithAnyArgs().UpsertTagAsync(default, default!, default, default);

        screen.KeepMine();
        Assert.False(screen.ChangedElsewhere);
        Assert.True(await screen.SaveAsync());
        _ = await fake.Client.Received(1).UpsertTagAsync(s_vip.TagId, "Của tôi", s_vip.ColorArgb, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoteChange_TakeTheirs_ReplacesTheText()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_vip);
        fake.Push!([s_vip with { Name = "Của người khác" }]);

        screen.TakeTheirs();

        Assert.Equal("Của người khác", screen.Draft?.Name);
        Assert.False(screen.ChangedElsewhere);
    }

    [Fact]
    public async Task RemoteChange_ToAnotherTag_DoesNotAnnounce()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_vip);

        fake.Push!([s_vip, s_old with { Name = "Khác" }]);

        Assert.False(screen.ChangedElsewhere);
    }

    [Fact]
    public async Task ArchivedMeanwhile_IsAnnounced_AndTheSaveSaysItStayedArchived()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_vip);
        screen.Draft!.Name = "Của tôi";
        TagSnapshot archived = s_vip with { IsArchived = true };

        fake.Push!([archived, s_old]);

        Assert.True(screen.ChangedElsewhere);
        Assert.Equal("Tags_ArchivedElsewhere", screen.ChangedElsewhereKey);
        Assert.False(await screen.SaveAsync());

        screen.KeepMine();
        fake.Returns(OpStatus.Ok, archived with { Name = "Của tôi" }, s_old);
        Assert.True(await screen.SaveAsync());
        Assert.Equal("Toast_TagSavedArchived", screen.SavedToastKey);
    }

    [Fact]
    public async Task Save_TagInUse_SaysSaved()
    {
        (TagsScreen screen, _) = await LoadAsync();
        screen.OpenEdit(s_vip);

        Assert.True(await screen.SaveAsync());

        Assert.Equal("Toast_TagSaved", screen.SavedToastKey);
    }

    [Theory]
    [InlineData("Đổi tên", false)]
    [InlineData("Khách quen", true)]
    public async Task RemoteChange_WhileTheArchiveConfirmationIsOpen_IsAnnounced(string name, bool archived)
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.RequestArchive(s_vip);
        Assert.False(screen.PendingArchiveChanged);

        fake.Push!([s_vip with { Name = name, IsArchived = archived }, s_old]);

        Assert.True(screen.PendingArchiveChanged);
    }

    [Fact]
    public async Task PushDuringALoad_WinsOverTheOlderReply()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        TaskCompletionSource<ListTagsOutcome> pending = new();
        _ = fake.Client.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(pending.Task);

        Task load = screen.LoadAsync();
        fake.Push!([s_vip with { Name = "Mới hơn" }]);
        pending.SetResult(new ListTagsOutcome(OpStatus.Ok, [s_vip]));
        await load.ConfigureAwait(true);

        Assert.Equal("Mới hơn", Assert.Single(screen.Active).Name);
    }

    [Fact]
    public async Task Dispose_DropsThePushSubscription()
    {
        Fake fake = new(s_vip);
        TagsScreen screen = new(() => fake.Client, static _ => true);
        await screen.LoadAsync();

        screen.Dispose();

        fake.Subscription.Received(1).Dispose();
    }

    [Fact]
    public async Task Reconnect_ListsOnTheNewClientAndDropsTheOldSubscription()
    {
        Fake first = new(s_vip);
        Fake second = new(s_vip with { Name = "Sau khi nối lại" });
        Fake current = first;
        using TagsScreen screen = new(() => current.Client, static _ => true);
        await screen.LoadAsync();
        screen.OpenEdit(s_vip);

        current = second;
        await screen.LoadAsync();

        first.Subscription.Received(1).Dispose();
        _ = await second.Client.Received(1).ListTagsAsync(true, Arg.Any<CancellationToken>());
        Assert.True(screen.ChangedElsewhere);
    }

    [Fact]
    public async Task Archive_AsksFirst_ThenArchives_AndARefusalStaysInTheDialog()
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        screen.RequestArchive(s_vip);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ArchiveTagAsync(default, default, default);
        _ = fake.Client.ArchiveTagAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Forbidden), Task.FromResult(OpStatus.Ok));

        Assert.False(await screen.ConfirmArchiveAsync());
        Assert.Equal("Error_Forbidden", screen.ArchiveErrorKey);
        Assert.Equal(s_vip, screen.PendingArchive);
        Assert.True(await screen.ConfirmArchiveAsync());

        Assert.Null(screen.PendingArchive);
        _ = await fake.Client.Received(2).ArchiveTagAsync(s_vip.TagId, true, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Tags_Error_RestoreDuplicate")]
    [InlineData(OpStatus.Invalid, "Tags_Error_Limit")]
    public async Task Restore_Refused_IsExplained(OpStatus status, string key)
    {
        (TagsScreen screen, Fake fake) = await LoadAsync();
        _ = fake.Client.ArchiveTagAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(status));

        Assert.False(await screen.RestoreAsync(s_old));

        Assert.Equal(key, screen.RestoreErrorKey);
        _ = await fake.Client.Received(1).ArchiveTagAsync(s_old.TagId, false, Arg.Any<CancellationToken>());
    }
}
