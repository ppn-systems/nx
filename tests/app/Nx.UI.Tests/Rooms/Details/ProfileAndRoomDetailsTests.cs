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
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;
using Nx.UI.ViewModels.Workspace.Profile;

namespace Nx.UI.Tests.Rooms.Details;

[Collection("Headless")]
public sealed class ProfileAndRoomDetailsTests
{
    [Fact]
    public async Task ProfileDialogViewModel_UpdatesOwnProfileAndUploadsImages()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        FakeWorkspaceSession session = new(time);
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
            ProfileDialogViewModel vm = new(
                loc,
                picker,
                () => session.Profile,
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
    public async Task CreateGroupDialog_CreatesInviteOnlyGroupWithoutHashPrefix_AndAddsSelectedMembers()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), loc, new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.False(vm.Room.ActiveRoomTitle.StartsWith('#'));

                await vm.CreateGroupDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.CreateGroupDialog.IsOpen);
                Assert.NotEmpty(vm.CreateGroupDialog.Candidates);

                vm.CreateGroupDialog.Candidates[0].IsSelected = true;
                vm.CreateGroupDialog.Name = "Nhóm Dự án mới";
                vm.CreateGroupDialog.Topic = "Triển khai Q1";
                await vm.CreateGroupDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.False(vm.CreateGroupDialog.IsOpen);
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
