// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>The steps of the organization's deals, read once when something first shows one and kept by their pushes.</summary>
internal sealed class CustomerStageCatalog : IDisposable
{
    private readonly ICustomerCareClient? _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly IDisposable? _subscription;
    private Dictionary<Guid, CustomerDealStage> _stages = [];
    private bool _asked;
    private bool _disposed;

    public CustomerStageCatalog(ICustomerCareClient? client, IUIDispatcher dispatcher)
    {
        _client = client;
        _dispatcher = dispatcher;
        _subscription = client?.SubscribeStagesChanged(stages => _dispatcher.Post(() => this.Apply(stages)));
    }

    /// <summary>Raised on the UI thread when the steps are other ones.</summary>
    public event Action? Changed;

    /// <summary>The steps a deal can stand on, in the organization's order.</summary>
    public IReadOnlyList<CustomerDealStage> Active
        => [.. _stages.Values.Where(static s => !s.IsArchived).OrderBy(static s => s.SortOrder)];

    public CustomerDealStage? Find(Guid stageId) => _stages.GetValueOrDefault(stageId);

    /// <summary>Asks for the steps unless they were asked for already.</summary>
    public void EnsureLoaded()
    {
        if (!_asked && !_disposed && _client is not null)
        {
            _ = this.LoadAsync();
        }
    }

    /// <summary>Asks again: after a reconnect or a change of rights, pushes may have been missed.</summary>
    public void Reload()
    {
        if (_asked)
        {
            _asked = false;
            this.EnsureLoaded();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _subscription?.Dispose();
    }

    private async Task LoadAsync()
    {
        _asked = true;
        (OpStatus status, IReadOnlyList<CustomerDealStage> stages) = await SaveCall
            .RunAsync(() => _client!.LoadStagesAsync(), (OpStatus.Unavailable, []))
            .ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            this.Apply(stages);
        }
        else
        {
            _asked = false;
        }
    }

    private void Apply(IReadOnlyList<CustomerDealStage> stages)
    {
        if (!_disposed)
        {
            _asked = true;
            _stages = stages.ToDictionary(static s => s.StageId);
            this.Changed?.Invoke();
        }
    }
}
