// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Shell.Platform;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Friend request rows draw the picture the server names, and initials without one.</summary>
[Collection("Headless")]
public sealed class ContactRequestPictureTests
{
    private static readonly byte[] s_png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private static readonly DateTimeOffset s_at = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Rows_DrawTheirPicture_AndInitialsWhereThereIsNone()
    {
        Guid with = Guid.CreateVersion7();
        EmptyListSession list = new();
        _ = list.Session.Objects.DownloadObjectBytesAsync(with, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(s_png));
        _ = list.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot
        {
            IncomingRequests = [Request("Vương Bảo", with), Request("Đỗ Tới", Guid.Empty)],
            OutgoingRequests = [Request("Lê Hà", with)],
        }));
        string[] pictured = ["VB", "LH"];
        string[] plain = ["ĐT"];

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = new(list.Session, new UIDispatcher(), new LocalizationService(), new FakeFilePickerService());
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                    vm.Contacts.ActiveSubTab = ContactsSubTab.FriendRequests;
                    ContactsView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = 1000, Height = 900, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        Stopwatch waited = Stopwatch.StartNew();
                        List<AvatarBadgeControl> badges;
                        do
                        {
                            Dispatcher.UIThread.RunJobs();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                            await Task.Delay(10).ConfigureAwait(true);
                            badges = [.. view.GetVisualDescendants().OfType<AvatarBadgeControl>().Where(b => b.IsEffectivelyVisible)];
                        }
                        while (badges.Count(b => b.ImageBytes is not null) < pictured.Length && waited.Elapsed < TimeSpan.FromSeconds(30));

                        ViewPictures.Save(window, "friend-requests-desktop");
                        AssertPictures();
                        window.Width = 390;
                        vm.Navigation.IsCompactLayout = true;
                        ViewPictures.Save(window, "friend-requests-phone");

                        // A phone lays the cards out again, so the rows are looked up anew.
                        waited.Restart();
                        do
                        {
                            Dispatcher.UIThread.RunJobs();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                            await Task.Delay(10).ConfigureAwait(true);
                            badges = [.. view.GetVisualDescendants().OfType<AvatarBadgeControl>().Where(b => b.IsEffectivelyVisible)];
                        }
                        while (badges.Count(b => b.ImageBytes is not null) < pictured.Length && waited.Elapsed < TimeSpan.FromSeconds(30));

                        AssertPictures();

                        void AssertPictures()
                        {
                            Assert.Equal(pictured.Order(), badges.Where(b => b.ImageBytes == s_png).Select(b => b.Initials).Order());
                            Assert.Equal(plain, badges.Where(b => b.ImageBytes is null && plain.Contains(b.Initials)).Select(b => b.Initials));
                        }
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

    private static FriendRequestItem Request(string name, Guid picture)
        => new()
        {
            RequestId = Guid.CreateVersion7(),
            PeerMemberId = Guid.CreateVersion7(),
            PeerDisplayName = name,
            PeerAvatarObjectId = picture,
            CreatedAtUtc = s_at,
        };

}
