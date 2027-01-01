// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>Sales care of customers: their deals, the steps of a deal and the next task of an agent.</summary>
public interface ICustomerCareClient
{
    /// <summary>
    /// Lists the pipelines the member may see with their steps, archived ones too, so that an old deal still has a name.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<CustomerPipeline> Pipelines)> LoadPipelinesAsync(CancellationToken ct = default);

    /// <summary>Makes a pipeline of the member's own (empty id), or renames one.</summary>
    Task<OpStatus> SavePipelineAsync(Guid pipelineId, string name, CancellationToken ct = default);

    /// <summary>Archives or restores a pipeline; its open deals go to <paramref name="moveToStageId"/>.</summary>
    Task<OpStatus> ArchivePipelineAsync(Guid pipelineId, bool archived, Guid moveToStageId, CancellationToken ct = default);

    /// <summary>Puts every active pipeline of the member in the given order.</summary>
    Task<OpStatus> ReorderPipelinesAsync(IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default);

    /// <summary>Adds a step to a pipeline (empty step id), or renames and recolours one.</summary>
    Task<OpStatus> SaveStageAsync(Guid pipelineId, Guid stageId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a step; its open deals go to <paramref name="moveToStageId"/>.</summary>
    Task<OpStatus> ArchiveStageAsync(Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default);

    /// <summary>Puts every active step of one pipeline in the given order.</summary>
    Task<OpStatus> ReorderStagesAsync(IReadOnlyList<Guid> stageIds, CancellationToken ct = default);

    /// <summary>Reads the deals of a customer.</summary>
    Task<CustomerDeals> LoadDealsAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Opens a deal on the channel account of the conversation, in <paramref name="pipelineId"/>, or the default pipeline
    /// when that is empty.
    /// </summary>
    Task<CustomerDealWriteOutcome> OpenDealAsync(Guid contactId, Guid conversationId, Guid pipelineId, CancellationToken ct = default);

    /// <summary>Changes the need and the amount of an open deal.</summary>
    Task<CustomerDealWriteOutcome> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default);

    /// <summary>Moves an open deal to another step.</summary>
    Task<CustomerDealWriteOutcome> MoveDealAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default);

    /// <summary>Closes a deal as won.</summary>
    Task<CustomerDealWriteOutcome> WinDealAsync(Guid dealId, long version, long amount, CancellationToken ct = default);

    /// <summary>Closes a deal as lost.</summary>
    Task<CustomerDealWriteOutcome> LoseDealAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default);

    /// <summary>Reopens a closed deal while the customer has no open one.</summary>
    Task<CustomerDealWriteOutcome> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default);

    /// <summary>Reads the open task of a customer and the latest finished ones.</summary>
    Task<CustomerTasks> LoadTasksAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Sets the task of the customer of a conversation, replacing the open one.</summary>
    Task<CustomerTaskWriteOutcome> SetTaskAsync(Guid conversationId, CustomerTaskDraft draft, CancellationToken ct = default);

    /// <summary>Sets the task of a customer named alone, as one without a conversation is, replacing the open one.</summary>
    Task<CustomerTaskWriteOutcome> SetContactTaskAsync(Guid contactId, CustomerTaskDraft draft, CancellationToken ct = default);

    /// <summary>
    /// Reads the name of a customer the member may see; <see cref="OpStatus.Ok"/> says that they may.
    /// </summary>
    Task<(OpStatus Status, string Name)> LoadCustomerNameAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Finishes a task.</summary>
    Task<CustomerTaskWriteOutcome> FinishTaskAsync(CustomerTask task, CancellationToken ct = default);

    /// <summary>Reads one page of the customers in care, the most urgent first.</summary>
    Task<CustomerListPage> LoadCustomersAsync(CustomerListRequest request, CustomerListKey? after, CancellationToken ct = default);

    /// <summary>
    /// Reads how many customers in care there are, by next task and by step, of one pipeline or, with an empty id, of all.
    /// </summary>
    Task<CustomerTotals> LoadCustomerTotalsAsync(bool mine, DateTimeOffset endOfDayUtc, Guid pipelineId, CancellationToken ct = default);

    /// <summary>Reads one page of the deals closed in the last 30 days, newest first.</summary>
    Task<ClosedDealPage> LoadClosedDealsAsync(ClosedDealRequest request, ClosedDealKey? after, CancellationToken ct = default);

    /// <summary>Names members of the organization; a member without a name maps to an empty text or is left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> LoadMemberNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default);

    /// <summary>Changed deals; raised on any thread.</summary>
    IDisposable SubscribeDealChanged(Action<CustomerDeal> onChanged);

    /// <summary>Pipelines or their steps changed, and are to be read again; raised on any thread.</summary>
    IDisposable SubscribePipelinesChanged(Action onChanged);

    /// <summary>The open task of a customer changed; raised on any thread.</summary>
    IDisposable SubscribeTaskChanged(Action<Guid, CustomerTask?> onChanged);

    /// <summary>A task of the signed-in member became due; raised on any thread.</summary>
    IDisposable SubscribeTaskDue(Action<CustomerTask> onDue);
}
