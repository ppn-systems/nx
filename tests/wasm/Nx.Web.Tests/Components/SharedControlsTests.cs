// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Nx.Web.Components;
using Nx.Web.Layout;
using Nx.Web.Services;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests.Components;

/// <summary>The parts every page shares. Without resources a text is its key.</summary>
public sealed class SharedControlsTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly RecordingJs _js = new();
    private readonly ServiceProvider _services;

    public SharedControlsTests()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton<TimeProvider>(_time);
        _ = services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(_js);
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddSingleton<ToastService>();
        _services = services.BuildServiceProvider();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Theory]
    [InlineData(false, "btn btn--primary")]
    [InlineData(true, "btn btn--danger btn--solid")]
    public async Task AConfirmation_IsRedOnlyForWhatCannotBeTakenBack(bool danger, string expected)
    {
        using DomRenderer page = await this.ShowAsync<ConfirmDialog>(new()
        {
            [nameof(ConfirmDialog.Title)] = "Xóa nhóm",
            [nameof(ConfirmDialog.Message)] = "Xóa?",
            [nameof(ConfirmDialog.ConfirmText)] = "Xóa",
            [nameof(ConfirmDialog.ConfirmId)] = "go",
            [nameof(ConfirmDialog.Danger)] = danger,
        }).ConfigureAwait(true);

        Assert.Equal(expected, (await page.ByIdAsync("go").ConfigureAwait(true)).Attribute("class"));
        Assert.Equal("Xóa nhóm", (await page.ByIdAsync("go-title").ConfigureAwait(true)).Text.Trim());
    }

    [Theory]
    [InlineData(null, "help", null, "help")]
    [InlineData("wrong", "help", "true", "name-error help")]
    [InlineData("wrong", null, "true", "name-error")]
    public async Task AnError_NeverTakesTheHelpOfItsFieldAway(string? error, string? help, string? invalid, string described)
    {
        IReadOnlyDictionary<string, object>? given = null;
        using DomRenderer page = await this.ShowAsync<FieldError>(new()
        {
            [nameof(FieldError.For)] = "name",
            [nameof(FieldError.Error)] = error,
            [nameof(FieldError.HelpId)] = help,
            [nameof(FieldError.ChildContent)] = (RenderFragment<IReadOnlyDictionary<string, object>>)(attributes => _ => given = attributes),
        }).ConfigureAwait(true);

        Assert.Equal(invalid, given!.GetValueOrDefault("aria-invalid"));
        Assert.Equal(described, given!["aria-describedby"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptyList_OffersToClearOnlyWhenSomethingWasFiltered(bool filtered)
    {
        int cleared = 0;
        using DomRenderer page = await this.ShowAsync<ListState>(new()
        {
            [nameof(ListState.IsEmpty)] = true,
            [nameof(ListState.EmptyText)] = "Chưa có gì",
            [nameof(ListState.IsFiltered)] = filtered,
            [nameof(ListState.OnClear)] = EventCallback.Factory.Create(this, () => cleared++),
        }).ConfigureAwait(true);
        DomNode? clear = await page.FindAsync(static n => n.HasClass("act-clear-filters")).ConfigureAwait(true);

        Assert.Equal(filtered, clear is not null);
        if (clear is not null)
        {
            await page.ClickAsync(clear).ConfigureAwait(true);
            Assert.Equal(1, cleared);
        }
    }

    [Fact]
    public async Task AClosedPart_SaysWhatIsInIt_AndAnOpenOneDoesNot()
    {
        PageFolds folds = _services.GetRequiredService<PageFolds>();
        Dictionary<string, object?> part = new()
        {
            [nameof(Fold.Kind)] = "test.part",
            [nameof(Fold.Title)] = "Part",
            [nameof(Fold.Summary)] = "3 giấy tờ",
        };
        using DomRenderer page = await this.ShowAsync<Fold>(part).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.HasClass("fold__summary")).ConfigureAwait(true));

        folds.Set(true, "test.part");
        await page.SetAsync(part).ConfigureAwait(true);

        Assert.Equal("3 giấy tờ", (await page.FindAsync(static n => n.HasClass("fold__summary")).ConfigureAwait(true))!.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Ngày chưa đúng")]
    public async Task AWrongField_SaysSoToAReader_AndTakesTheFocus(string? error)
    {
        RenderFragment<IReadOnlyDictionary<string, object>> field = attributes => builder =>
        {
            builder.OpenElement(0, "input");
            builder.AddAttribute(1, "id", "d");
            builder.AddMultipleAttributes(2, attributes);
            builder.CloseElement();
        };
        using DomRenderer page = await this.ShowAsync<FieldError>(new()
        {
            [nameof(FieldError.For)] = "d",
            [nameof(FieldError.Error)] = error,
            [nameof(FieldError.ChildContent)] = field,
        }).ConfigureAwait(true);
        DomNode input = await page.ByIdAsync("d").ConfigureAwait(true);

        Assert.Equal(error is null ? null : "true", input.Attribute("aria-invalid"));
        Assert.Equal(error is null ? null : "d-error", input.Attribute("aria-describedby"));
        Assert.Equal(error, (await page.FindAsync(static n => n.Attribute("id") == "d-error").ConfigureAwait(true))?.Text);
        Assert.Equal(error is not null, _js.Called.Contains("nxField.focusInvalid"));
    }

    [Fact]
    public async Task AMessage_StaysEightSeconds_AndWaitsWhileItIsRead()
    {
        ToastService toasts = _services.GetRequiredService<ToastService>();
        toasts.Show("Toast_A");
        Guid id = Assert.Single(toasts.Items).Id;

        await this.AdvanceAsync(TimeSpan.FromSeconds(7)).ConfigureAwait(true);
        toasts.Pause(id);
        await this.AdvanceAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(true);
        _ = Assert.Single(toasts.Items);

        toasts.Resume(id);
        await this.AdvanceAsync(TimeSpan.FromSeconds(7)).ConfigureAwait(true);
        _ = Assert.Single(toasts.Items);
        await this.AdvanceAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(true);
        Assert.Empty(toasts.Items);
    }

    [Fact]
    public async Task AMessageWithAnAct_RunsItOnce_AndGoes()
    {
        ToastService toasts = _services.GetRequiredService<ToastService>();
        int undone = 0;
        using DomRenderer page = await this.ShowAsync<ToastHost>([]).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => toasts.Show("Toast_A", new ToastAct("Toast_Undo", () => undone++))).ConfigureAwait(true);

        DomNode act = (await page.FindAsync(static n => n.Tag == "button" && n.Text == "Toast_Undo").ConfigureAwait(true))!;
        await page.ClickAsync(act).ConfigureAwait(true);

        Assert.Equal(1, undone);
        Assert.Empty(toasts.Items);
    }

    private async Task AdvanceAsync(TimeSpan by)
    {
        _time.Advance(by);
        await Task.Delay(20).ConfigureAwait(true);
    }

    private async Task<DomRenderer> ShowAsync<TPart>(Dictionary<string, object?> parameters)
        where TPart : IComponent
    {
        DomRenderer page = new(_services, _js);
        await page.ShowAsync<TPart>(parameters).ConfigureAwait(true);
        return page;
    }
}
