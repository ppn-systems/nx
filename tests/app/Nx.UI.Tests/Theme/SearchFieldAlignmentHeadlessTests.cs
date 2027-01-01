// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Customers.Record;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Details.Omnichannel;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>The text of every search field, what stands in it before typing and the icon beside it share a centre line.</summary>
[Collection("Headless")]
public sealed class SearchFieldAlignmentHeadlessTests
{
    private const string Marks = "Tìm Ễ ợ";

    private static readonly Dictionary<string, (Func<Control> Create, int Fields)> s_views = new(StringComparer.Ordinal)
    {
        ["ConversationList"] = (static () => new ConversationListView(), 1),
        ["ShareMessage"] = (static () => new ShareMessageDialogView(), 1),
        ["NewDirectChat"] = (static () => new NewDirectChatDialogView(), 1),
        ["CreateGroup"] = (static () => new CreateGroupDialogView(), 1),
        ["BrowseGroups"] = (static () => new BrowseGroupsDialogView(), 1),
        ["ContactsSidebar"] = (static () => new ContactsSidebarView(), 1),
        ["ContactsCompactHeader"] = (static () => new ContactsCompactHeaderView(), 2),
        ["GroupsTab"] = (static () => new GroupsTabView(), 1),
        ["FriendsTab"] = (static () => new FriendsTabView(), 1),
        ["StickerEmoji"] = (static () => new StickerEmojiFlyoutView(), 1),
        ["QuickReply"] = (static () => new QuickReplyFlyoutView(), 1),
        ["Assignee"] = (static () => new AssigneeSectionView(), 1),
        ["AddRoomMembers"] = (static () => new AddRoomMembersDialogView(), 1),
        ["SendContact"] = (static () => new SendContactDialogView(), 1),
        ["CustomerMerge"] = (static () => new CustomerMergeView(), 1),
        ["SearchInChat"] = (static () => new SearchInChatPaneView(), 3),
        ["SharedMediaFilters"] = (static () => new SharedMediaFilterBar(), 2),
    };

    public static TheoryData<string, double> Views()
    {
        TheoryData<string, double> data = [];
        foreach (string name in s_views.Keys)
        {
            data.Add(name, 1.0);
            data.Add(name, 1.5);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Views))]
    public async Task PlaceholderTypedTextAndIcon_ShareOneCentreLine(string name, double scaling)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                (Func<Control> create, int count) = s_views[name];
                Control view = create();
                Window window = Show(view, scaling);
                try
                {
                    List<TextBox> fields = FlyoutFields.Fields(view, static box => box.Classes.Contains("search"));
                    Assert.Equal(count, fields.Count);
                    foreach (TextBox field in fields)
                    {
                        // A field in a flyout is measured where the flyout is not in the way.
                        if (TopLevel.GetTopLevel(field) is null)
                        {
                            Window alone = Show(FlyoutFields.Detach(view, field), scaling);
                            Measure(field, name);
                            alone.Close();
                        }
                        else
                        {
                            Measure(field, name);
                        }
                    }
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static Window Show(Control content, double scaling)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = content });
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
        window.SetRenderScaling(scaling);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Measure(TextBox field, string view)
    {
        // A dialog or one of two fields that share a place may be hidden without its view model.
        foreach (Visual node in field.GetVisualAncestors().Prepend(field))
        {
            node.IsVisible = true;
        }

        Dispatcher.UIThread.RunJobs();
        PathIcon? icon = field.Parent is Grid row
            ? row.Children.OfType<PathIcon>().SingleOrDefault()
            : null;

        field.PlaceholderText = Marks;
        field.Text = string.Empty;
        Dispatcher.UIThread.RunJobs();
        TextBlock placeholder = field.GetVisualDescendants().OfType<TextBlock>().Single(part => part.Name == "PART_Placeholder");
        double expected = Centre(icon ?? (Control)field, field);
        AssertOnLine(view, "placeholder", expected, placeholder, field);

        field.Text = Marks;
        Dispatcher.UIThread.RunJobs();
        TextPresenter typed = field.GetVisualDescendants().OfType<TextPresenter>().Single();
        AssertOnLine(view, "typed text", expected, typed, field);
    }

    // The line that is drawn, not the box of the element: a stretched element draws its line at its top.
    private static void AssertOnLine(string view, string what, double expected, Control text, TextBox field)
    {
        (double inset, double line) = text switch
        {
            TextBlock block => (block.Padding.Top, (double)block.TextLayout.Height),
            TextPresenter presenter => (0.0, presenter.TextLayout.Height),
            _ => throw new InvalidOperationException("Not a line of text."),
        };
        double top = text.TranslatePoint(new Point(0, inset), field)!.Value.Y;
        double centre = top + (line / 2);
        Assert.True(Math.Abs(expected - centre) <= 1.0, $"{view}: the {what} is at {centre:F2}, the line at {expected:F2}.");

        // Vietnamese letters with two marks are whole: the line has its full height inside the field.
        Assert.True(text.Bounds.Height - inset >= line - 0.5, $"{view}: the {what} is squeezed.");
        Assert.True(top >= 0 && top + line <= field.Bounds.Height + 0.5, $"{view}: the {what} leaves the field.");
    }

    private static double Centre(Control part, Control field)
        => part.TranslatePoint(new Point(0, part.Bounds.Height / 2), field)!.Value.Y;
}
