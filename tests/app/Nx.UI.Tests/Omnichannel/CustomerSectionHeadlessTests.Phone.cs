// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

// The CRM screens on a phone: what a finger must reach, and what a narrow row may cut.
public sealed partial class CustomerSectionHeadlessTests
{
    private const string LongPipeline = "Bán hàng trực tuyến miền Nam";

    // Set by a test whose record shows the number the book holds.
    private Fixtures.FakeCustomerBook? _book;

    [Fact]
    public Task ARowOfAPhone_TrimsThePipelineBeforeTheStep() => this.RunAsync(360, async (vm, window, view) =>
    {
        this.WithPhoneStyles(window);
        this.Ship(Warranty(LongPipeline));
        for (int i = 0; i < this._care.Customers.Count; i++)
        {
            this._care.Customers[i] = this._care.Customers[i] with { Deal = this._care.Customers[i].Deal! with { StageId = s_received } };
        }

        this.WithDeals();
        vm.Navigation.IsCompactLayout = true;
        Open(vm, list: true);
        await UntilShown(() => Items(view).Length == 3).ConfigureAwait(true);

        foreach (ListBoxItem item in Items(view))
        {
            TextBlock step = Find<TextBlock>(item, "CustomerStep");
            Assert.False(Cut(step), "The step is cut while the pipeline name can still give way.");
        }

        Assert.Contains(Items(view), item => Cut(Find<TextBlock>(item, "CustomerStepPipeline"))
            || Find<TextBlock>(item, "CustomerStepPipeline").Bounds.Width == 0);

        // With room to spare neither is cut.
        window.Width = 700;
        Dispatcher.UIThread.RunJobs();
        Assert.All(Items(view), item => Assert.False(Cut(Find<TextBlock>(item, "CustomerStepPipeline"))));
    });

    [Theory]
    [InlineData(320, AppLocale.Vietnamese)]
    [InlineData(320, AppLocale.English)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(390, AppLocale.English)]
    public Task TheHeadOfAPhone_FitsWithThreeDigitCounts(int width, AppLocale locale) => this.RunAsync(width, async (vm, window, view) =>
    {
        this.WithPhoneStyles(window);
        this._loc.Locale = locale;
        this.WithDeals();
        this._care.Totals = new(Nx.Contracts.Common.OpStatus.Ok, 888, 888, 888, 888, [new(Fixtures.FakeCustomerCareClient.New, 888, 7_000_000)]);
        vm.Navigation.IsCompactLayout = true;
        Open(vm, list: true);
        await Task.CompletedTask.ConfigureAwait(true);

        Grid head = Find<Grid>(view, "CustomerHead");
        TextBlock[] texts = [.. head.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible && t.Text?.Length > 0)];
        Assert.All(texts, t => Assert.False(Cut(t), $"'{t.Text}' is cut at {width}."));
        Assert.All(texts, static t => Assert.True(t.FontSize >= 12 || t.Classes.Contains("count")));
        Assert.All(
            head.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible),
            b =>
            {
                Assert.True(b.Bounds.Height >= 44 && b.Bounds.Width >= 44, $"{AutomationProperties.GetName(b)} is {b.Bounds.Size}.");
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= width);
            });
    });

    [Theory]
    [InlineData(320, AppLocale.Vietnamese)]
    [InlineData(360, AppLocale.English)]
    [InlineData(390, AppLocale.Vietnamese)]
    public Task TheRecordOfAPhone_PutsTheTaskFirst_AndCopiesTheNumberWithOneTouch(int width, AppLocale locale)
    {
        this._book = new();
        return this.ShowAsync(width, async (vm, window, view) =>
        {
            this.WithPhoneStyles(window);
            this._loc.Locale = locale;
            this.WithDeals();
            this._care.Tasks.Add(this._care.Customers[1].Task!);
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: true);
            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            await UntilShown(() => record.GetVisualDescendants().OfType<Grid>().Any(static g => g.Name == "CareTaskRow" && g.IsEffectivelyVisible)
                && Find<Border>(record, "CustomerRecordPhoneRow").IsEffectivelyVisible).ConfigureAwait(true);

            Border row = Find<Border>(record, "CustomerRecordPhoneRow");
            Control line = row.Child!;
            Assert.Equal(48, line.Bounds.Height);
            Button copy = Find<Button>(record, "CustomerRecordPhoneCopy");
            Assert.True(copy.Bounds is { Width: >= 44, Height: >= 44 }, copy.Bounds.ToString());
            Assert.Equal(this._loc.Get("CustomerCopyPhone"), AutomationProperties.GetName(copy));
            Assert.DoesNotContain("0900", AutomationProperties.GetName(copy), StringComparison.Ordinal);
            Assert.DoesNotContain("0900", ToolTip.GetTip(copy)?.ToString() ?? string.Empty, StringComparison.Ordinal);
            Assert.True(Find<TextBlock>(record, "CustomerRecordPhone").FontSize >= 12);

            Press(window, copy);

            string? copied = await window.Clipboard!.TryGetTextAsync().ConfigureAwait(true);
            Assert.Equal("0900000123", copied);

            // The number comes first, then the next task, above the steps and the details.
            Control task = Find<Grid>(record, "CareTaskRow");
            Assert.True(Top(row, window) < Top(task, window));
            Assert.True(Top(task, window) < Top(Find<ItemsControl>(record, "CareSteps"), window));
            Assert.True(Top(task, window) < Top(Find<Control>(record, "CustomerRecordDetails"), window));

            Button finish = task.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == this._loc.Get("CareTaskDone"));
            TextBlock word = Find<TextBlock>(finish, "CareFinishTaskText");
            Assert.True(word.IsEffectivelyVisible);
            Assert.Equal(this._loc.Get("CareTaskDoneShort"), word.Text);
            Assert.False(Cut(word));
            Assert.True(finish.Bounds is { Width: >= 44, Height: >= 44 }, finish.Bounds.ToString());
            Button won = Find<Button>(record, "CareWonButton");
            Assert.Contains("primary", won.Classes);
            Assert.True(won.Bounds.Height >= 44);
            Assert.All(
                record.GetVisualDescendants().OfType<CustomerCareCardView>().Single().GetVisualDescendants().OfType<TextBlock>()
                    .Where(static t => t.IsEffectivelyVisible && t.Text?.Length > 0),
                static t => Assert.True(t.FontSize >= 12, $"'{t.Text}' is {t.FontSize}."));
        });
    }

    [Fact]
    public Task TheRecordOfADesktop_KeepsItsOrderAndItsIcon()
    {
        this._book = new();
        return this.ShowAsync(1100, async (vm, window, view) =>
        {
            this.WithDeals();
            this._care.Tasks.Add(this._care.Customers[1].Task!);
            Open(vm, list: true);
            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            await UntilShown(() => record.GetVisualDescendants().OfType<Grid>().Any(static g => g.Name == "CareTaskRow" && g.IsEffectivelyVisible))
                .ConfigureAwait(true);

            Assert.False(Find<Button>(record, "CustomerRecordPhoneCopy").IsEffectivelyVisible);
            Assert.True(Top(Find<Control>(record, "CustomerRecordDetails"), window) < Top(Find<Grid>(record, "CareTaskRow"), window));
            Assert.True(Top(Find<ItemsControl>(record, "CareSteps"), window) < Top(Find<Grid>(record, "CareTaskRow"), window));
            Assert.False(Find<TextBlock>(record, "CareFinishTaskText").IsEffectivelyVisible);
            Assert.DoesNotContain("primary", Find<Button>(record, "CareWonButton").Classes);
        });
    }

    [Theory]
    [InlineData(320, AppLocale.English)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(390, AppLocale.English)]
    public Task AStepOfAPhone_IsOneLine_AndOpensToAllItsSettings(int width, AppLocale locale)
    {
        this._ownsPipelines = true;
        return this.RunAsync(width, async (vm, window, view) =>
        {
            this.WithPhoneStyles(window);
            this._loc.Locale = locale;
            this.Ship(Warranty(owner: ChannelSessionFixture.Me));
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: true);
            vm.Customers.Pipelines.OpenCommand.Execute(null);
            vm.Customers.Pipelines.EditCommand.Execute(vm.Customers.Pipelines.Items[0]);
            Dispatcher.UIThread.RunJobs();
            CustomerPipelinesView page = view.GetVisualDescendants().OfType<CustomerPipelinesView>().Single();
            Grid[] heads = [.. page.GetVisualDescendants().OfType<Grid>().Where(static g => g.Classes.Contains("stepHead"))];
            Assert.Equal(2, heads.Length);
            Assert.All(heads, static g => Assert.Equal(56, ((Control)g.Parent!).Bounds.Height));
            Assert.DoesNotContain(Shown<Button>(page), static b => b.Classes.Contains("swatch"));

            Button toggle = heads[0].GetVisualDescendants().OfType<Button>().Single(static b => b.Classes.Contains("stepToggle"));
            Assert.True(toggle.Bounds is { Width: >= 44, Height: >= 44 }, toggle.Bounds.ToString());
            Press(window, toggle);

            StackPanel stepLine = (StackPanel)heads[0].Parent!;
            Button[] swatches = [.. Shown<Button>(stepLine).Where(static b => b.Classes.Contains("swatch"))];
            Assert.True(swatches.Length >= 8);
            Assert.All(swatches, b => Assert.NotEmpty(AutomationProperties.GetName(b)!));
            _ = Assert.Single(Shown<TextBox>(stepLine));
            Button[] buttons = [.. Shown<Button>(stepLine)];
            Assert.All(buttons, b =>
            {
                Assert.True(b.Bounds is { Width: >= 44, Height: >= 44 }, $"{AutomationProperties.GetName(b)} is {b.Bounds.Size}.");
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= width);
            });
            Assert.All(
                Shown<TextBlock>(stepLine).Where(static t => t.Text?.Length > 0),
                static t => Assert.True(t.FontSize >= 12, $"'{t.Text}' is {t.FontSize}."));
            // Order, archive and rename are all still there beside the colours.
            Assert.True(buttons.Length >= swatches.Length + 4, $"{buttons.Length} buttons for {swatches.Length} colours.");

            // Another step opened closes this one.
            Press(window, heads[1].GetVisualDescendants().OfType<Button>().Single(static b => b.Classes.Contains("stepToggle")));
            Assert.DoesNotContain(Shown<Button>(stepLine), static b => b.Classes.Contains("swatch"));
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    // Hoa has no conversation, so the record shows the number.
    private void OpenRecordOfHoa(Window window, Control view)
        => Tap(window, Items(view).Single(static i => ((CustomerRowViewModel)i.DataContext!).Name == "Hoa"));

    // The head row of a list is cut where its text no longer fits.
    private static bool Cut(TextBlock text) => text.TextLayout.TextLines.Any(static l => l.HasCollapsed);

    private static double Top(Control control, Window window) => control.TranslatePoint(default, window)!.Value.Y;

    private static T[] Shown<T>(Control root)
        where T : Control
        => [.. root.GetVisualDescendants().OfType<T>().Where(static c => c.IsEffectivelyVisible)];

    private void WithPhoneStyles(Window window)
    {
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
        Dispatcher.UIThread.RunJobs();
    }
}
