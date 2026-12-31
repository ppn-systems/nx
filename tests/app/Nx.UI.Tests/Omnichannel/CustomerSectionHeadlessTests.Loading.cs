// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Common;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The placeholders against what they stand for.</summary>
public sealed partial class CustomerSectionHeadlessTests
{
    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task ThePlaceholderRows_AreAsHighAsTheRealOnes(int width, bool touch)
    {
        this._book = new();
        this._book.Customers.AddRange(Enumerable.Range(0, 2).Select(static i => new CustomerBookRow
        {
            ContactId = Guid.CreateVersion7(),
            Name = i == 0 ? "Lan" : "Hoa",
            MaskedPhone = "•••567",
            Channels = [ChannelKind.ZaloPersonal],
            StageId = FakeCustomerCareClient.New,
            LastMessageAtUtc = s_now.AddDays(-1),
        }));
        return this.RunAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            this.WithDeals();
            Open(vm, list: true);
            List<string> wrong = [];
            Compare(wrong, "list", SkeletonKind.CustomerRows, touch, Items(view));

            Open(vm, list: false);
            if (touch)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Compare(wrong, "board", SkeletonKind.BoardCards, touch, [.. view.GetVisualDescendants().OfType<CustomerColumnView>().First(static c => c.IsEffectivelyVisible && c.GetVisualDescendants().OfType<ListBoxItem>().Count() > 1).GetVisualDescendants().OfType<ListBoxItem>()]);

            vm.Customers.ShowBookCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            CustomerBookView book = view.GetVisualDescendants().OfType<CustomerBookView>().Single();
            Compare(wrong, "book", SkeletonKind.BookRows, touch, [.. book.GetVisualDescendants().OfType<ListBoxItem>().Where(static i => i.IsEffectivelyVisible)]);

            Assert.True(wrong.Count == 0, string.Join("; ", wrong));
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Theory]
    [InlineData(360, true, true, true)]
    [InlineData(360, true, true, false)]
    [InlineData(360, true, false, false)]
    [InlineData(360, true, false, true)]
    [InlineData(1320, false, true, true)]
    [InlineData(1320, false, true, false)]
    [InlineData(1320, false, false, false)]
    [InlineData(1320, false, false, true)]
    public Task ThePlaceholderOfTheCareCard_IsAsHighAsTheCard(int width, bool touch, bool deal, bool task)
        => this.ShowAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            if (deal)
            {
                this.WithDeals();
            }

            this._care.Tasks.Clear();
            if (task)
            {
                this._care.Tasks.Add(this._care.Customers[1].Task ?? this._care.Customers[0].Task! with { ContactId = this._care.Customers[1].Deal!.ContactId });
            }

            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            await UntilShown(() => !vm.CustomerCare.IsHoldingLayout).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            Control content = Find<StackPanel>(record.GetVisualDescendants().OfType<CustomerCareCardView>().Single(), "CareContent");
            SkeletonRows blocks = new() { Kind = SkeletonKind.CareCard, IsTouch = touch, HasDeal = deal };

            string parts = string.Join(", ", ((StackPanel)content).Children.Where(static c => c.IsVisible && c.Bounds.Height > 0)
                .Select(static c => $"{c.Name ?? c.GetType().Name} {c.Bounds.Height}"));
            Assert.True(Math.Abs(content.Bounds.Height - blocks.Pitch) <= 1, $"card {content.Bounds.Height}, blocks {blocks.Pitch}: {parts}");
        });

    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task OldRows_AreDimmed_AndOutOfReachOfPointerKeyboardAndScreenReader(int width, bool touch)
        => this.ShowAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
                Dispatcher.UIThread.RunJobs();
            }

            ListBoxItem item = Items(view)[0];
            AgedRows rows = item.GetVisualAncestors().OfType<AgedRows>().First();
            AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(rows);
            Assert.NotEmpty(peer.GetChildren());
            TextBlock spoken = Find<TextBlock>(view, "CustomerLoading");
            TaskCompletionSource hold = new();
            this._care.HoldList = hold;

            vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[3]);
            Dispatcher.UIThread.RunJobs();

            Assert.True(item.IsEffectivelyVisible);
            Assert.False(item.IsEffectivelyEnabled);
            Assert.False(item.Focus());
            Assert.True(rows.Opacity < 1);
            Assert.Empty(peer.GetChildren());
            ViewPictures.Save(window, $"crm-old-rows-{width}");
            Tap(window, item);
            Assert.False(vm.Customers.Record.IsOpen);
            // Nothing is said while no placeholder is shown.
            Assert.False(spoken.IsEffectivelyVisible);

            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();

            Assert.True(spoken.IsEffectivelyVisible);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(spoken));
            Assert.DoesNotContain(Items(view), static i => i.IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-list-loading-{width}");

            hold.SetResult();
            await Task.Yield();
            this._time.Advance(LoadingPlaceholder.MinimumShown);
            Dispatcher.UIThread.RunJobs();

            Assert.False(spoken.IsEffectivelyVisible);
            Assert.True(rows.IsEnabled);
            Assert.Equal(1, rows.Opacity);
        });

    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task TheRecord_ShowsWhoItIsAtOnce_AndNothingMovesWhenTheCareArrives(int width, bool touch)
        => this.ShowAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            this.WithDeals();
            this._care.Tasks.Add(this._care.Customers[1].Task!);
            Dispatcher.UIThread.RunJobs();
            TaskCompletionSource hold = new();
            this._care.HoldLoad = hold;
            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();

            Assert.True(vm.CustomerCare.IsHoldingLayout);
            Assert.Equal("Hoa", Find<TextBlock>(record, "CustomerRecordName").Text);
            Assert.True(Find<Control>(record, "CustomerRecordPicture").IsEffectivelyVisible);
            Assert.False(string.IsNullOrEmpty(Find<TextBlock>(record, "CustomerRecordRowStep").Text));
            Assert.Equal(0, Find<Control>(record, "CustomerRecordPanels").Opacity);

            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();
            string[] parts = ["CustomerRecordHeader", "CustomerRecordPicture", "CustomerRecordName", "CustomerRecordIdentity", "CustomerRecordPanels"];
            double[] before = [.. parts.Select(n => Top(Find<Control>(record, n), window))];
            Assert.True(Find<Control>(record, "CareSkeleton").IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-record-loading-{width}");

            hold.SetResult();
            await Task.Yield();
            this._time.Advance(LoadingPlaceholder.MinimumShown);
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.CustomerCare.IsHoldingLayout);
            Assert.Equal(1, Find<Control>(record, "CustomerRecordPanels").Opacity);
            Assert.Equal(before, parts.Select(n => Top(Find<Control>(record, n), window)));
        });

    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task ASlowColumn_AndASlowBook_ShowTheirPlaceholders(int width, bool touch)
    {
        this._book = new();
        return this.RunAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            this.WithDeals();
            TaskCompletionSource column = new();
            this._care.HoldList = column;
            Open(vm, list: false);
            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(view.GetVisualDescendants().OfType<SkeletonRows>(), static s => s.Name == "CardSkeleton" && s.IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-board-loading-{width}");
            column.SetResult();
            await Task.Yield();

            TaskCompletionSource page = new();
            this._book!.HoldPage = page;
            vm.Customers.ShowBookCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(view.GetVisualDescendants().OfType<SkeletonRows>(), static s => s.Name == "BookSkeleton" && s.IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-book-loading-{width}");
            page.SetResult();
            await Task.Yield();
        });
    }

    private static void Compare(List<string> wrong, string where, SkeletonKind kind, bool touch, ListBoxItem[] rows)
    {
        SkeletonRows blocks = new() { Kind = kind, IsTouch = touch };
        double[] tops = [.. rows.Where(static r => r.IsEffectivelyVisible).Select(static r => r.Bounds.Y).OrderBy(static y => y)];
        double real = tops.Length > 1 ? tops[1] - tops[0] : -1;
        if (Math.Abs(real - blocks.Pitch) > 1)
        {
            wrong.Add($"{where}: row {real} (heights {string.Join('/', rows.Select(static r => r.Bounds.Height))}), blocks {blocks.Pitch}");
        }
    }
}
