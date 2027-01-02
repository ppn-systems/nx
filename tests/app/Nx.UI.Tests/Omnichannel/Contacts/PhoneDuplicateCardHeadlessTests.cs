// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views.Customers.Record;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Contacts;

/// <summary>The line under the phone number as the app lays it out, and its pictures for a pull request.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class PhoneDuplicateCardHeadlessTests
{
    private const string Number = "0900000123";

    private static readonly DateTimeOffset s_activity = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);

    private static readonly PhoneDuplicateItem[] s_others =
    [
        Customer(1, "Nguyễn Thị Hồng Nhung (phụ huynh bé An)", ChannelKind.FacebookPage),
        Customer(2, "Trần Văn Bình", ChannelKind.ZaloPersonal),
        Customer(3, "Lan Anh", ChannelKind.FacebookPage),
    ];

    [Theory]
    [InlineData("desktop", 1000, 820, false, AppLocale.Vietnamese, 1)]
    [InlineData("desktop", 1000, 820, false, AppLocale.English, 3)]
    [InlineData("desktop", 1280, 820, false, AppLocale.Vietnamese, 3)]
    [InlineData("phone390", 390, 844, true, AppLocale.Vietnamese, 1)]
    [InlineData("phone390", 390, 844, true, AppLocale.Vietnamese, 3)]
    [InlineData("phone360", 360, 780, true, AppLocale.English, 1)]
    [InlineData("short", 390, 420, true, AppLocale.Vietnamese, 1)]
    public async Task TheLine_SitsUnderTheNumber_Fits_AndOpensTheMergePanelInSight(
        string device, int width, int height, bool compact, AppLocale locale, int count)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            IReadOnlyList<ConversationRoomItem> rooms =
            [
                new()
                {
                    RoomId = ChannelVmFixture.Room,
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.ZaloPersonal,
                    Title = "Phạm Thu Hà",
                    CustomerHandle = Number,
                    ChannelContactId = ChannelVmFixture.Contact,
                    LastSeq = 1,
                    LastActivityAtUtc = s_activity,
                },
            ];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = session.CustomerContacts.LoadCustomerPhoneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((Nx.Contracts.Common.OpStatus.Ok, Number)));
            _ = session.CustomerContacts.ListPhoneDuplicatesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>(s_others[..count]));

            FakeTimeProvider time = new(s_activity.AddMinutes(15));
            AppShellView view = new();
            AppShellViewModel shell = FakeWorkspaceShell.Create(
                new FakeSynchronousUIDispatcher(), time, startInWorkspace: false, localization: new LocalizationService { Locale = locale });
            await using (shell.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(session).ConfigureAwait(true);
                view.DataContext = shell;
                Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
                window.SetRenderScaling(2);
                window.Show();
                try
                {
                    Settle();
                    WorkspaceViewModel vm = shell.ActiveWorkspace!;
                    await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                    await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                    if (compact)
                    {
                        vm.ToggleDetailsPaneCommand.Execute(null);
                    }

                    Settle();
                    CustomerChannelsCardView card = Assert.Single(view.GetVisualDescendants().OfType<CustomerChannelsCardView>());
                    PhoneDuplicateLineView line = Assert.Single(view.GetVisualDescendants().OfType<PhoneDuplicateLineView>());
                    Assert.Contains(line, card.GetVisualDescendants());
                    Button merge = line.FindControl<Button>("PhoneDuplicateMergeButton")!;
                    Button name = line.FindControl<Button>("PhoneDuplicateOpenButton")!;
                    TextBlock several = line.FindControl<TextBlock>("PhoneDuplicateCountText")!;
                    Button copy = card.FindControl<Button>("CustomerHandleCopyButton")!;
                    line.BringIntoView();
                    Settle();

                    Assert.True(merge.IsEffectivelyVisible);
                    Assert.Equal(count == 1, name.IsEffectivelyVisible);
                    Assert.Equal(count > 1, several.IsEffectivelyVisible);
                    Control words = count == 1 ? name : several;

                    // Under the number, inside the pane, and the button beside the words rather than over them.
                    Assert.True(Within(words, card).Top >= Within(copy, card).Bottom - 1);
                    Assert.True(Within(merge, card).Right <= card.Bounds.Width);
                    Assert.True(Within(words, card).Right <= Within(merge, card).Left);
                    TextBlock text = count == 1 ? Assert.Single(name.GetVisualDescendants().OfType<TextBlock>()) : several;
                    Assert.DoesNotContain(text.TextLayout.TextLines, static l => l.HasCollapsed);
                    Assert.True(text.TextLayout.Height <= text.Bounds.Height + 1);

                    double touch = compact ? 44 : 0;
                    Assert.True(merge.Bounds.Height >= touch);

                    // Drawn as low as the other small buttons of the pane, whatever the touch height.
                    Assert.True(merge.FindControl<Border>("PhoneDuplicateMergePill")!.Bounds.Height < 34);
                    Assert.True(count > 1 || name.Bounds.Height >= touch);

                    Assert.DoesNotContain(Number, $"{text.Text} {AutomationProperties.GetName(name)} {AutomationProperties.GetName(merge)}", StringComparison.Ordinal);
                    Assert.NotEmpty(AutomationProperties.GetName(merge)!);
                    Assert.Null(ToolTip.GetTip(merge));
                    Assert.Null(ToolTip.GetTip(name));

                    string shot = $"{device}-{width}-{count}-{(locale == AppLocale.Vietnamese ? "vi" : "en")}";
                    if (height > 600)
                    {
                        ViewPictures.Save(window, $"{shot}-card");
                    }

                    // As far down the pane as it goes, so the panel is not in sight by luck.
                    ScrollViewer pane = card.FindAncestorOfType<ScrollViewer>()!;
                    pane.ScrollToEnd();
                    Settle();

                    merge.Command!.Execute(null);
                    Settle();
                    CustomerMergeView panelHost = Assert.Single(view.GetVisualDescendants().OfType<CustomerMergeView>());
                    Border panel = panelHost.FindControl<Border>("CustomerMergePanel")!;
                    ScrollViewer scroller = panel.FindAncestorOfType<ScrollViewer>()!;
                    Assert.True(panel.IsEffectivelyVisible);

                    // The panel is above the card, so the pane scrolls to it.
                    double top = Within(panel, scroller).Top;
                    Assert.True(top >= -1 && top < scroller.Bounds.Height - 44, $"panel top {top} of {scroller.Bounds.Height}");

                    // A conversation that is not loaded has no count, and no empty line in its place.
                    TextBlock[] counts =
                    [
                        .. panel.GetVisualDescendants().OfType<TextBlock>()
                            .Where(static t => t.DataContext is Nx.UI.ViewModels.Workspace.Omnichannel.Contacts.OmnichannelMergeCandidateViewModel c && t.Text == c.CountText),
                    ];
                    Assert.Equal(count, counts.Length);
                    Assert.All(counts, static t => Assert.False(t.IsVisible));
                    Assert.Equal(count, panel.GetVisualDescendants().OfType<CheckBox>().Count(static c => c.IsChecked == true));

                    // Each name is level with its check box and keeps off the channel's name.
                    foreach (CheckBox box in panel.GetVisualDescendants().OfType<CheckBox>())
                    {
                        Grid row = box.FindAncestorOfType<Grid>()!;
                        StackPanel words2 = Assert.Single(row.Children.OfType<StackPanel>());
                        TextBlock shown = Assert.Single(words2.Children.OfType<TextBlock>(), static t => t.IsVisible);
                        TextBlock channel = Assert.Single(row.Children.OfType<TextBlock>());
                        Assert.InRange(Within(shown, row).Center.Y - Within(box, row).Center.Y, -1.5, 1.5);
                        Assert.True(Within(channel, row).Left - Within(words2, row).Right >= 8);
                    }
                    if (height > 600)
                    {
                        ViewPictures.Save(window, $"{shot}-merge");
                    }
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);

    private static PhoneDuplicateItem Customer(int n, string name, ChannelKind channel)
        => new(new Guid(n, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0), name, new Guid(n, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0), new Guid(n, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0), channel);

    private static Rect Within(Visual child, Visual parent)
        => new(child.TranslatePoint(default, parent)!.Value, child.Bounds.Size);

    private static void Settle()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        }
    }
}
