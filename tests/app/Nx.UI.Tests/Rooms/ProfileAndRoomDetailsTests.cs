// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;
using Nx.UI.ViewModels.Workspace.Profile;

namespace Nx.UI.Tests.Rooms;

[Collection("Headless")]
public sealed class ProfileAndRoomDetailsTests
{
    [Fact]
    public async Task ProfileModalViewModel_UpdatesOwnProfileAndUploadsImages()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            byte[] samplePng = Encoding.UTF8.GetBytes("PNGDATA");
            StubFilePickerService picker = new(new PickedMediaFile
            {
                FileName = "photo.png",
                ContentType = "image/png",
                Data = samplePng,
                ImageWidth = 64,
                ImageHeight = 64,
            });

            MemberProfileModel? lastUpdated = null;
            ProfileModalViewModel vm = new(
                loc,
                picker,
                () => session,
                () => session.Account,
                p => lastUpdated = p);

            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            Assert.True(vm.IsOpen);
            Assert.True(vm.IsOwnProfile);

            vm.BeginEditCommand.Execute(null);
            Assert.True(vm.IsEditing);

            vm.Form.EditDisplayName = "Nguyen Van Dat";
            vm.Form.EditBioDescription = "Principal Architect";
            vm.Form.IsMaleSelected = true;
            vm.Form.SelectedBirthDay = 12;
            vm.Form.SelectedBirthMonth = 6;
            vm.Form.SelectedBirthYear = 1995;
            vm.Form.EditPhoneNumber = "0988777666";

            await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.False(vm.IsEditing);
            Assert.Equal("Nguyen Van Dat", vm.Card.DisplayName);
            Assert.Equal("Principal Architect", vm.Card.BioDescription);
            Assert.NotNull(lastUpdated);

            await vm.Changes.UploadAvatarCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.NotEqual(Guid.Empty, vm.Card.AvatarObjectId);
            Assert.Equal(samplePng, vm.Card.AvatarBytes);

            await vm.Changes.UploadCoverCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.NotEqual(Guid.Empty, vm.Card.CoverObjectId);
            Assert.Equal(samplePng, vm.Card.CoverBytes);
        }
    }

    [Fact]
    public async Task WorkspaceViewModel_GroupDetailsSubPanesMuteBoardAndSearch_Work()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);

                ConversationListItemViewModel? channel = null;
                for (int i = 0; i < vm.ConversationList.Conversations.Count; i++)
                {
                    if (vm.ConversationList.Conversations[i].Kind != ConversationKind.Direct)
                    {
                        channel = vm.ConversationList.Conversations[i];
                        break;
                    }
                }

                Assert.NotNull(channel);
                await vm.SelectRoomAsync(channel.RoomId).ConfigureAwait(true);
                Assert.True(vm.Room.IsGroupOrChannel);
                Assert.True(vm.Room.DetailsDrawer.IsOverview);

                // Mute modal -> mute 1h -> unmute
                await vm.Room.MuteModal.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.Room.MuteModal.IsOpen);
                vm.Room.MuteModal.SelectOptionCommand.Execute(0);
                await vm.Room.MuteModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(vm.Room.MuteModal.IsOpen);
                Assert.True(vm.Room.IsActiveRoomMuted);

                await vm.Room.MuteModal.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(vm.Room.IsActiveRoomMuted);

                // Disappearing messages
                vm.Room.RoomActions.Disappearing.OpenCommand.Execute(null);
                vm.Room.RoomActions.Disappearing.SelectCommand.Execute(86400);
                await vm.Room.RoomActions.Disappearing.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(86400, vm.Room.RoomActions.DisappearingSeconds);

                // Hide conversation + ShowHiddenConversations toggle
                await vm.Room.RoomActions.ToggleHideCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.Room.RoomActions.IsHidden);
                Assert.DoesNotContain(vm.ConversationList.Conversations, c => c.RoomId == channel.RoomId);

                vm.ConversationList.ToggleShowHiddenConversationsCommand.Execute(null);
                Assert.True(vm.ConversationList.ShowHiddenConversations);
                Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == channel.RoomId);

                // Board create & delete
                vm.Room.DetailsDrawer.OpenBoardCommand.Execute(null);
                Assert.True(vm.Room.DetailsDrawer.IsBoard);
                vm.Room.Board.NewItemTitle = "Launch Checklist";
                vm.Room.Board.NewItemContent = "Verify S3 backups";
                await vm.Room.Board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.NotEmpty(vm.Room.Board.Items);

                Guid createdBoardId = vm.Room.Board.Items[0].ItemId;
                await vm.Room.Board.Items[0].DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.DoesNotContain(vm.Room.Board.Items, b => b.ItemId == createdBoardId);

                // Search in chat
                vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
                Assert.True(vm.Room.DetailsDrawer.IsSearchInChat);
                vm.MessageTimeline.InChatSearch.Query = "an";
                await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.NotEmpty(vm.MessageTimeline.InChatSearch.Results);

                vm.Room.DetailsDrawer.BackCommand.Execute(null);
                Assert.True(vm.Room.DetailsDrawer.IsOverview);
            }
        }
    }

    [Fact]
    [Trait("Category", "Headless")]
    public async Task ProfileModalAndDetailsViews_RenderWithoutBindingErrors()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.OpenOwnProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Assert.True(shell.Profile.IsOpen);

                    WorkspaceView view = new() { DataContext = shell };
                    Window window = new()
                    {
                        Width = 1280,
                        Height = 800,
                        Content = view,
                        Styles = { new FluentTheme() },
                    };

                    window.Show();
                    try
                    {
                        window.UpdateLayout();
                        Assert.True(view.Bounds.Width > 0);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task CreateGroupModal_CreatesInviteOnlyGroupWithoutHashPrefix_AndAddsSelectedMembers()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.False(vm.Room.ActiveRoomTitle.StartsWith('#'));

                await vm.CreateGroupModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.CreateGroupModal.IsOpen);
                Assert.NotEmpty(vm.CreateGroupModal.Candidates);

                vm.CreateGroupModal.Candidates[0].IsSelected = true;
                vm.CreateGroupModal.Name = "Nhóm Dự án mới";
                vm.CreateGroupModal.Topic = "Triển khai Q1";
                await vm.CreateGroupModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.False(vm.CreateGroupModal.IsOpen);
                Assert.Equal("Nhóm Dự án mới", vm.Room.ActiveRoomTitle);
                Assert.Contains(vm.ConversationList.Conversations, c => c.Title == "Nhóm Dự án mới" && c.Kind == ConversationKind.PrivateChannel);
                Assert.True(vm.Room.RoomMembers.Entries.Count >= 2);
            }
        }
    }

    [Fact]
    [Trait("Category", "Headless")]
    public async Task LabelTagAndAvatarControls_RenderDistinctPaletteColors()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            () =>
            {
                StackPanel panel = new();
                List<LabelTagIconControl> tagControls = [];
                for (int i = 0; i < 8; i++)
                {
                    LabelTagIconControl tag = new() { ColorIndex = i };
                    tagControls.Add(tag);
                    panel.Children.Add(tag);
                }

                List<AvatarBadgeControl> avatarControls = [];
                for (int i = 0; i < 6; i++)
                {
                    AvatarBadgeControl avatar = new() { ColorIndex = i, Initials = "NX" };
                    avatarControls.Add(avatar);
                    panel.Children.Add(avatar);
                }

                Window window = new()
                {
                    Width = 400,
                    Height = 400,
                    Content = panel,
                    Styles = { new FluentTheme() },
                };

                // The label colours live in the theme only, which the application shell always gives its views.
                Nx.UI.Tests.Timeline.PhoneRoom.AddTheme(window);
                window.Show();
                try
                {
                    window.UpdateLayout();

                    HashSet<Color> distinctTagColors = [];
                    for (int i = 0; i < tagControls.Count; i++)
                    {
                        PathIcon? icon = tagControls[i].FindControl<PathIcon>("TagIcon");
                        Assert.NotNull(icon);
                        ISolidColorBrush? solid = icon.Foreground as ISolidColorBrush;
                        Assert.NotNull(solid);
                        _ = distinctTagColors.Add(solid.Color);
                    }

                    Assert.Equal(8, distinctTagColors.Count);

                    HashSet<IBrush?> distinctAvatarBrushes = [];
                    for (int i = 0; i < avatarControls.Count; i++)
                    {
                        Border? circle = avatarControls[i].FindControl<Border>("CircleBorder");
                        Assert.NotNull(circle);
                        Assert.NotNull(circle.Background);
                        _ = distinctAvatarBrushes.Add(circle.Background);
                    }

                    Assert.Equal(6, distinctAvatarBrushes.Count);
                }
                finally
                {
                    window.Close();
                }
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    [Trait("Category", "Headless")]
    public async Task ConversationDetails_CollapsibleSectionsAndFileBadges_ToggleAndRenderCleanly()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.ActiveWorkspace!.InitializeAsync().ConfigureAwait(true);
                    WorkspaceViewModel ws = shell.ActiveWorkspace;

                    Assert.True(ws.Room.DetailsDrawer.IsMembersExpanded);
                    Assert.True(ws.Room.DetailsDrawer.IsBoardExpanded);
                    Assert.True(ws.Room.DetailsDrawer.IsPhotosVideosExpanded);
                    Assert.True(ws.Room.DetailsDrawer.IsFilesExpanded);
                    Assert.True(ws.Room.DetailsDrawer.IsLinksExpanded);
                    Assert.True(ws.Room.DetailsDrawer.IsPrivacyExpanded);

                    Assert.Contains(ws.MessageTimeline.SharedMedia.FilesPreview, static f => f.FileBadgeKind == 0 && f.FileBadgeText == "PDF");
                    Assert.Contains(ws.MessageTimeline.SharedMedia.LinksPreview, static l => l.SizeLabel == "tai-lieu.ppnsystems.vn");

                    ws.Room.DetailsDrawer.ToggleMembersCommand.Execute(null);
                    ws.Room.DetailsDrawer.ToggleBoardCommand.Execute(null);
                    ws.Room.DetailsDrawer.TogglePhotosVideosCommand.Execute(null);
                    ws.Room.DetailsDrawer.ToggleFilesCommand.Execute(null);
                    ws.Room.DetailsDrawer.ToggleLinksCommand.Execute(null);
                    ws.Room.DetailsDrawer.TogglePrivacyCommand.Execute(null);

                    Assert.False(ws.Room.DetailsDrawer.IsMembersExpanded);
                    Assert.False(ws.Room.DetailsDrawer.IsBoardExpanded);
                    Assert.False(ws.Room.DetailsDrawer.IsPhotosVideosExpanded);
                    Assert.False(ws.Room.DetailsDrawer.IsFilesExpanded);
                    Assert.False(ws.Room.DetailsDrawer.IsLinksExpanded);
                    Assert.False(ws.Room.DetailsDrawer.IsPrivacyExpanded);

                    ws.Room.DetailsDrawer.ToggleFilesCommand.Execute(null);
                    ws.Room.DetailsDrawer.ToggleLinksCommand.Execute(null);
                    Assert.True(ws.Room.DetailsDrawer.IsFilesExpanded);
                    Assert.True(ws.Room.DetailsDrawer.IsLinksExpanded);

                    ws.Navigation.IsDetailsPaneOpen = true;
                    AppShellView view = new() { DataContext = shell };
                    Window window = new()
                    {
                        Width = 1280,
                        Height = 800,
                        Content = view,
                        Styles = { new FluentTheme() },
                    };

                    window.Show();
                    try
                    {
                        window.UpdateLayout();
                        Assert.True(view.Bounds.Width > 0);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed class StubFilePickerService(PickedMediaFile file) : IFilePickerService
    {
        public bool IsHandheld => false;

        public bool MayOpen(string fileName) => true;

        public Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default)
            => Task.FromResult<PickedMediaFile?>(file);

        public Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PickedMediaFile>>([file]);

        public Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PickedMediaFile>>([file]);

        public Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default)
            => Task.FromResult<PickedMediaFile?>(file);

        public Task<bool> SaveFileAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<string?> SaveFileWithPathAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
            => Task.FromResult<string?>(suggestedFileName);

        public Task<string?> SaveToDownloadsAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
            => Task.FromResult<string?>(suggestedFileName);

        public Task<bool> RevealInFileManagerAsync(string localPath, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default)
            => Task.FromResult(false);
    }
}
