// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One pipeline the chooser offers, or all of them.</summary>
/// <param name="PipelineId">The pipeline; empty = all of them.</param>
/// <param name="Text">Its name, and for a colleague's own the colleague.</param>
/// <param name="CountText">How many customers stand in it; empty until known.</param>
/// <param name="AccessibleName">What a screen reader says.</param>
/// <param name="IsSelected">True for the shown one.</param>
/// <param name="GroupText">A heading above this entry; empty for none.</param>
public sealed record CustomerPipelineChoice(
    Guid PipelineId,
    string Text,
    string CountText,
    string AccessibleName,
    bool IsSelected,
    string GroupText);

/// <summary>
/// Which pipeline the customers section shows. The board always shows one; the list may show all of them. What is
/// remembered is one pipeline and whether the list shows that one alone.
/// </summary>
public sealed partial class CustomerPipelineChooserViewModel : ObservableObject
{
    private readonly CustomerStageCatalog _catalog;
    private readonly LocalizationService _loc;

    // The pipeline on the board now: one the server no longer lists stays until the member leaves it.
    private Guid _held;

    internal CustomerPipelineChooserViewModel(CustomerStageCatalog catalog, LocalizationService localization)
    {
        _catalog = catalog;
        _loc = localization;
    }

    /// <summary>The entries of the menu.</summary>
    public ObservableRangeList<CustomerPipelineChoice> Choices { get; } = [];

    /// <summary>True when the chooser has its line.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    /// <summary>Name of the shown pipeline.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>What a screen reader says for the button.</summary>
    [ObservableProperty]
    public partial string ButtonName { get; private set; } = string.Empty;

    /// <summary>True when the member may make pipelines of their own, so that the menu leads there.</summary>
    [ObservableProperty]
    public partial bool OffersMine { get; private set; }

    /// <summary>The pipeline last chosen; empty = the default one.</summary>
    internal Guid Chosen { get; private set; }

    /// <summary>True when the list shows the chosen pipeline alone.</summary>
    internal bool ListsOne { get; private set; }

    /// <summary>True when there is more than one pipeline to tell apart.</summary>
    internal bool IsMulti
        => _catalog.Active.Count + (_held != Guid.Empty && !_catalog.IsListed(_held) && _catalog.Pipeline(_held) is { IsArchived: false } ? 1 : 0) > 1;

    /// <summary>The pipeline the board shows; empty while none is known.</summary>
    internal Guid BoardPipeline
    {
        get
        {
            CustomerPipeline? chosen = _catalog.Pipeline(this.Chosen);
            return chosen is { IsArchived: false } && (_catalog.IsListed(this.Chosen) || this.Chosen == _held)
                ? this.Chosen
                : _catalog.Default?.PipelineId ?? Guid.Empty;
        }
    }

    /// <summary>What the rows of a view ask for; empty = any pipeline.</summary>
    internal Guid Scope(bool board)
        => this.IsMulti && (board || this.ListsOne) ? this.BoardPipeline : Guid.Empty;

    /// <summary>The board is on screen, showing <see cref="BoardPipeline"/>.</summary>
    internal void Hold() => _held = this.BoardPipeline;

    /// <summary>The member left the board: a pipeline that is no longer listed is gone.</summary>
    internal void Release() => _held = Guid.Empty;

    /// <summary>What this device remembered.</summary>
    internal bool Remember(Guid pipelineId, bool listsOne)
    {
        if (pipelineId == this.Chosen && listsOne == this.ListsOne)
        {
            return false;
        }

        this.Chosen = pipelineId;
        this.ListsOne = listsOne;
        _held = Guid.Empty;
        return true;
    }

    /// <summary>Drops every name the menu and the line hold.</summary>
    internal void Forget()
    {
        this.Choices.Clear();
        this.Title = this.ButtonName = string.Empty;
        this.IsVisible = this.OffersMine = false;
    }

    /// <summary>The member chose a pipeline, or with an empty id all of them for the list.</summary>
    internal bool Choose(Guid pipelineId)
        => pipelineId == Guid.Empty ? this.Remember(this.Chosen, listsOne: false) : this.Remember(pipelineId, listsOne: true);

    /// <summary>Shows the line and the menu for a view.</summary>
    internal void Show(
        bool board,
        bool canHandle,
        bool mayOwn,
        CustomerTotals? all,
        Guid me,
        Func<Guid, string> nameOf)
    {
        bool multi = this.IsMulti;
        Guid scope = this.Scope(board);
        this.OffersMine = canHandle && mayOwn;
        this.IsVisible = _catalog.IsKnown && (multi || this.OffersMine);

        CustomerPipeline? shown = _catalog.Pipeline(scope == Guid.Empty && (board || !multi) ? this.BoardPipeline : scope);
        this.Title = shown?.Name ?? _loc.CustomerAllPipelines;
        this.ButtonName = _loc.Format(nameof(LocalizationService.CustomerPipelineButtonFormat), this.Title);

        List<CustomerPipeline> listed = [.. _catalog.Active];
        if (_held != Guid.Empty && !_catalog.IsListed(_held) && _catalog.Pipeline(_held) is { IsArchived: false } kept)
        {
            listed.Add(kept);
        }

        // For a reader nothing is offered to anybody, so nothing is said to be view only.
        int Rank(CustomerPipeline p) => p.OwnerMemberId == Guid.Empty ? 0 : p.OwnerMemberId == me ? 1 : 2;
        List<CustomerPipelineChoice> choices = [];
        if (multi && !board)
        {
            choices.Add(this.Choice(Guid.Empty, _loc.CustomerAllPipelines, count: null, scope == Guid.Empty, string.Empty));
        }

        bool headed = false;
        foreach (CustomerPipeline pipeline in listed.OrderBy(p => canHandle && !p.CanUse).ThenBy(Rank))
        {
            string group = string.Empty;
            if (canHandle && !pipeline.CanUse && !headed)
            {
                headed = true;
                group = _loc.CustomerPipelineViewOnly;
            }

            string owner = Rank(pipeline) == 2 ? nameOf(pipeline.OwnerMemberId) : string.Empty;
            int? count = all?.Stages.Where(s => _catalog.PipelineOf(s.StageId) == pipeline.PipelineId).Sum(static s => s.OpenDeals);
            choices.Add(this.Choice(
                pipeline.PipelineId,
                owner.Length == 0 ? pipeline.Name : pipeline.Name + " · " + owner,
                count,
                pipeline.PipelineId == (board || !multi ? this.BoardPipeline : scope),
                group));
        }

        if (!choices.SequenceEqual(this.Choices))
        {
            this.Choices.ReplaceAll(choices);
        }
    }

    private CustomerPipelineChoice Choice(Guid pipelineId, string text, int? count, bool selected, string group)
        => new(
            pipelineId,
            text,
            count?.ToString(CultureInfo.CurrentCulture) ?? string.Empty,
            count is { } n ? _loc.Format(nameof(LocalizationService.CustomerChipNameFormat), text, n) : text,
            selected,
            group);
}
