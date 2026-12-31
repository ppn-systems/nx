// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Deals;

/// <summary>
/// Pipelines of deals on PostgreSQL under the runtime role: what an organization from before them sees, who may use and
/// change one, the limits and races, archiving, and the member who is erased.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DealPipelineStoreIntegrationTests : IAsyncLifetime
{
    private const string ScriptPrefix = "Nx.Infrastructure.Migrations.Scripts.";
    private const int Rounds = 8;
    private static readonly DateTimeOffset s_now = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new(empty: true);
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private int _sent;

    private PostgresDealPipelineStore Pipelines => new(_runtime!);

    private PostgresDealStageStore Stages => new(_runtime!);

    private PostgresDealStore Deals => new(_runtime!);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _admin = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await this.ApplyScriptsBeforeAsync("0061_").ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task AnOrganizationFromBefore_KeepsItsStepsAndDeals_AlsoWhenThePreviousReleaseAddsAStep()
    {
        Tenant tenant = await this.SeedTenantAsync("before").ConfigureAwait(true);
        Guid fresh = await this.OldStageAsync(tenant, "Mới", 0, archived: false).ConfigureAwait(true);
        Guid win = await this.OldStageAsync(tenant, "Win", 1, archived: false).ConfigureAwait(true);
        Guid gone = await this.OldStageAsync(tenant, "Cũ", 2, archived: true).ConfigureAwait(true);
        (Guid contact, Guid deal) = await this.OldDealAsync(tenant, fresh).ConfigureAwait(true);
        await this.MigrateAsync().ConfigureAwait(true);

        DealActor agent = Agent(tenant);
        DealPipelineRecord first = Assert.Single(await this.Pipelines.ListAsync(tenant.Id, agent, true, s_now).ConfigureAwait(true));
        Assert.Equal((DealRules.FirstPipelineName, true, true, Guid.Empty, true), (first.Name, first.IsDefault, first.ForEverybody, first.OwnerMemberId, first.CanUse));
        Assert.Equal([fresh, win, gone], first.Stages.Select(static s => s.Id));
        Assert.Equal([fresh, win], (await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true)).Select(static s => s.Id));
        DealRecord kept = Assert.Single(await this.Deals.ListForContactAsync(tenant.Id, contact).ConfigureAwait(true));
        Assert.Equal((deal, fresh, 1L), (kept.Id, kept.StageId, kept.Version));
        Assert.Equal(DealWriteStatus.Ok, (await this.Deals.MoveAsync(tenant.Id, deal, 1, win, agent, s_now).ConfigureAwait(true)).Status);

        // The release still running writes a step that names no pipeline: it belongs to the first one.
        Guid late = await this.OldStageAsync(tenant, "Thêm sau", 3, archived: false).ConfigureAwait(true);
        Assert.Equal([fresh, win, late], (await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true)).Select(static s => s.Id));
        Assert.Equal(DealWriteStatus.Ok, (await this.Deals.MoveAsync(tenant.Id, deal, 2, late, agent, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(
            DealStageWriteStatus.NameConflict,
            (await this.Stages.UpsertAsync(tenant.Id, Manager(tenant), Guid.Empty, Guid.Empty, "thêm sau", 1, s_now, Audit(tenant)).ConfigureAwait(true)).Status);
    }

    // Decision 5: who may use and who may change what.
    [Fact]
    public async Task OnlyWhoMayUseAPipeline_PutsACustomerInIt_AndOnlyWhoMayChangeIt_ChangesIt()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("callers").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("callers-other").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        DealActor listed = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        DealActor owner = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        DealActor outsider = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        Guid restricted = await this.CreateAsync(tenant, manager, "Đại lý", everybody: false, members: [listed.MemberId]).ConfigureAwait(true);
        Guid own = await this.CreateAsync(tenant, owner, "Riêng", personal: true).ConfigureAwait(true);

        Dictionary<Guid, DealPipelineRecord> all = (await this.Pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true)).ToDictionary(static p => p.Id);
        Guid first = all.Values.Single(static p => p.IsDefault).Id;
        Assert.All(all.Values, static p => Assert.True(p.CanUse && p.CanChange));
        Assert.Equal([listed.MemberId], all[restricted].MemberIds);

        foreach ((DealActor who, Guid[] usable, Guid[] changeable) in new[]
        {
            (listed, new[] { first, restricted }, Array.Empty<Guid>()),
            (owner, [first, own], [own]),
            (outsider, [first], []),
        })
        {
            IReadOnlyList<DealPipelineRecord> seen = await this.Pipelines.ListAsync(tenant.Id, who, false, s_now).ConfigureAwait(true);
            Assert.Equal(usable.Order(), seen.Where(static p => p.CanUse).Select(static p => p.Id).Order());
            Assert.Equal(changeable.Order(), seen.Where(static p => p.CanChange).Select(static p => p.Id).Order());
            Assert.All(seen.Where(static p => !p.CanChange), static p => Assert.Empty(p.MemberIds));

            foreach (DealPipelineRecord pipeline in all.Values)
            {
                bool may = usable.Contains(pipeline.Id);
                Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
                DealWriteResult opened = await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, pipeline.Id, who, s_now).ConfigureAwait(true);
                Assert.Equal(may ? DealWriteStatus.Ok : DealWriteStatus.Forbidden, opened.Status);

                DealRecord mine = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, Guid.Empty, who, s_now).ConfigureAwait(true)).Deal!;
                DealWriteResult moved = await this.Deals.MoveAsync(tenant.Id, mine.Id, mine.Version, pipeline.Stages[1].Id, who, s_now).ConfigureAwait(true);
                Assert.Equal(may ? DealWriteStatus.Ok : DealWriteStatus.Forbidden, moved.Status);

                DealStageWriteStatus written = (await this.Stages
                    .UpsertAsync(tenant.Id, who, pipeline.Stages[2].Id, Guid.Empty, "Chốt", 9, s_now, Audit(tenant)).ConfigureAwait(true)).Status;
                Assert.Equal(changeable.Contains(pipeline.Id) ? DealStageWriteStatus.Ok : DealStageWriteStatus.Forbidden, written);
                if (!changeable.Contains(pipeline.Id))
                {
                    Assert.Equal(
                        DealPipelineWriteStatus.Forbidden,
                        await this.Pipelines.SetArchivedAsync(tenant.Id, who, pipeline.Id, true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));
                    Assert.Equal(
                        DealPipelineWriteStatus.Forbidden,
                        (await this.Pipelines.UpsertAsync(tenant.Id, who, new DealPipelineDraft(pipeline.Id, "Đổi", false, true, []), s_now, Audit(tenant)).ConfigureAwait(true)).Status);
                }
            }
        }

        // Moving inside the pipeline a customer stands in needs no use of it.
        DealRecord inside = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, restricted, manager, s_now).ConfigureAwait(true)).Deal!;
        Assert.Equal(DealWriteStatus.Ok, (await this.Deals.MoveAsync(tenant.Id, inside.Id, 1, all[restricted].Stages[1].Id, outsider, s_now).ConfigureAwait(true)).Status);

        // A pipeline that stands on a customer is named to whoever reads customers.
        Assert.Contains(await this.Pipelines.ListAsync(tenant.Id, outsider, false, s_now).ConfigureAwait(true), p => p.Id == restricted && !p.CanUse);

        // Only a creator with the right makes one, and never for another organization.
        DealActor plain = outsider with { OwnsPipelines = false };
        Assert.Equal(DealPipelineWriteStatus.Forbidden, (await this.Pipelines.UpsertAsync(tenant.Id, plain, new DealPipelineDraft(Guid.Empty, "Của tôi", true, false, []), s_now, Audit(tenant)).ConfigureAwait(true)).Status);
        Assert.Equal(DealPipelineWriteStatus.Forbidden, (await this.Pipelines.UpsertAsync(tenant.Id, owner, new DealPipelineDraft(Guid.Empty, "Chung", false, true, []), s_now, Audit(tenant)).ConfigureAwait(true)).Status);

        // Another organization's ids lead nowhere, and its members cannot be given a pipeline.
        DealActor foreign = Manager(other);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.OpenAsync(other.Id, await this.SeedContactAsync(other).ConfigureAwait(true), Guid.Empty, restricted, foreign, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealPipelineWriteStatus.NotFound, (await this.Pipelines.UpsertAsync(other.Id, foreign, new DealPipelineDraft(restricted, "Đổi", false, true, []), s_now, Audit(other)).ConfigureAwait(true)).Status);
        Assert.Equal(DealPipelineWriteStatus.NotFound, await this.Pipelines.SetArchivedAsync(other.Id, foreign, restricted, true, Guid.Empty, s_now, Audit(other)).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.NotFound, await this.Pipelines.SetDefaultAsync(other.Id, first, s_now, Audit(other)).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.NotFound, (await this.Stages.UpsertAsync(other.Id, foreign, Guid.Empty, restricted, "x", 1, s_now, Audit(other)).ConfigureAwait(true)).Status);
        Assert.Equal(DealPipelineWriteStatus.Invalid, (await this.Pipelines.UpsertAsync(other.Id, foreign, new DealPipelineDraft(Guid.Empty, "Lạ", false, false, [listed.MemberId]), s_now, Audit(other)).ConfigureAwait(true)).Status);
        _ = Assert.Single(await this.Pipelines.ListAsync(other.Id, foreign, true, s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task Limits_Names_AndTheDefault_Hold()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("limits").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        DealActor owner = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        Guid shared = await this.CreateAsync(tenant, manager, "Đại lý").ConfigureAwait(true);

        // Names are unique in folded form among the active ones of one owner.
        Assert.Equal(DealPipelineWriteStatus.NameConflict, (await this.TryCreateAsync(tenant, manager, "dai ly").ConfigureAwait(true)).Status);
        Guid own = await this.CreateAsync(tenant, owner, "Đại lý", personal: true).ConfigureAwait(true);
        for (int i = 1; i < DealRules.MaxOwnedPipelines - 1; i++)
        {
            _ = await this.CreateAsync(tenant, owner, $"Riêng {i}", personal: true).ConfigureAwait(true);
        }

        // Two at once reach the owner's limit, then the organization's.
        DealPipelineUpsertResult[] both = await Task.WhenAll(
            Task.Run(() => this.TryCreateAsync(tenant, owner, "A", personal: true)),
            Task.Run(() => this.TryCreateAsync(tenant, owner, "B", personal: true))).ConfigureAwait(true);
        Assert.Equal([DealPipelineWriteStatus.Ok, DealPipelineWriteStatus.LimitReached], both.Select(static r => r.Status).Order());

        int active = (await this.Pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true)).Count;
        for (int i = active; i < DealRules.MaxActivePipelines - 1; i++)
        {
            _ = await this.CreateAsync(tenant, manager, $"Chung {i}").ConfigureAwait(true);
        }

        both = await Task.WhenAll(
            Task.Run(() => this.TryCreateAsync(tenant, manager, "C")),
            Task.Run(() => this.TryCreateAsync(tenant, manager, "D"))).ConfigureAwait(true);
        Assert.Equal([DealPipelineWriteStatus.Ok, DealPipelineWriteStatus.LimitReached], both.Select(static r => r.Status).Order());

        // Eight active steps and the last one are per pipeline.
        for (int i = 3; i < DealRules.MaxActiveStages; i++)
        {
            Assert.Equal(DealStageWriteStatus.Ok, (await this.Stages.UpsertAsync(tenant.Id, manager, Guid.Empty, shared, $"Bước {i}", 1, s_now, Audit(tenant)).ConfigureAwait(true)).Status);
        }

        Assert.Equal(DealStageWriteStatus.LimitReached, (await this.Stages.UpsertAsync(tenant.Id, manager, Guid.Empty, shared, "Thừa", 1, s_now, Audit(tenant)).ConfigureAwait(true)).Status);
        Assert.Equal(DealStageWriteStatus.Ok, (await this.Stages.UpsertAsync(tenant.Id, manager, Guid.Empty, Guid.Empty, "Bước 3", 1, s_now, Audit(tenant)).ConfigureAwait(true)).Status);
        DealPipelineRecord mine = (await this.Pipelines.ListAsync(tenant.Id, owner, false, s_now).ConfigureAwait(true)).Single(p => p.Id == own);
        Guid[] reversed = [.. mine.Stages.Select(static s => s.Id).Reverse()];
        Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.ReorderAsync(tenant.Id, owner, reversed, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(reversed, (await this.Pipelines.ListAsync(tenant.Id, owner, false, s_now).ConfigureAwait(true)).Single(p => p.Id == own).Stages.Select(static s => s.Id));
        Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.SetArchivedAsync(tenant.Id, owner, reversed[0], true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.SetArchivedAsync(tenant.Id, owner, reversed[1], true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.LastStage, await this.Stages.SetArchivedAsync(tenant.Id, owner, reversed[2], true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));

        // The default one is shared by everybody and stays: not archived, not restricted. Another can take its place.
        Guid first = (await this.Stages.ListEveryAsync(tenant.Id, s_now).ConfigureAwait(true)).DefaultPipelineId;
        Assert.Equal(DealPipelineWriteStatus.IsDefault, await this.Pipelines.SetArchivedAsync(tenant.Id, manager, first, true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(
            DealPipelineWriteStatus.IsDefault,
            (await this.Pipelines.UpsertAsync(tenant.Id, manager, new DealPipelineDraft(first, "Bán hàng", false, false, []), s_now, Audit(tenant)).ConfigureAwait(true)).Status);
        Assert.Equal(DealPipelineWriteStatus.Invalid, await this.Pipelines.SetDefaultAsync(tenant.Id, own, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Ok, await this.Pipelines.SetDefaultAsync(tenant.Id, shared, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(shared, (await this.Stages.ListEveryAsync(tenant.Id, s_now).ConfigureAwait(true)).DefaultPipelineId);
        DealRecord opened = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, Guid.Empty, owner, s_now).ConfigureAwait(true)).Deal!;
        Assert.Contains(await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true), s => s.Id == opened.StageId && s.PipelineId == shared);
        Assert.True(await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{tenant.Id.Value}' AND action = {(short)AuditAction.DealPipelinesChanged}").ConfigureAwait(true) > 0);
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{tenant.Id.Value}' AND detail_json::text LIKE '%Đại lý%'").ConfigureAwait(true));
    }

    [Fact]
    public async Task Reordering_TakesEveryActivePipelineOfOneOwner_AndNothingElse()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("order").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("order-other").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        DealActor owner = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        DealActor outsider = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        Guid shared = await this.CreateAsync(tenant, manager, "Đại lý").ConfigureAwait(true);
        Guid gone = await this.CreateAsync(tenant, manager, "Cũ").ConfigureAwait(true);
        _ = await this.Pipelines.SetArchivedAsync(tenant.Id, manager, gone, true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true);
        Guid one = await this.CreateAsync(tenant, owner, "Một", personal: true).ConfigureAwait(true);
        Guid two = await this.CreateAsync(tenant, owner, "Hai", personal: true).ConfigureAwait(true);
        Guid first = (await this.Stages.ListEveryAsync(tenant.Id, s_now).ConfigureAwait(true)).DefaultPipelineId;
        Task<DealPipelineWriteStatus> ReorderAsync(OrganizationId organization, DealActor actor, params Guid[] ids)
            => this.Pipelines.ReorderAsync(organization, actor, ids, s_now, Audit(tenant with { Id = organization }));

        Assert.Equal(DealPipelineWriteStatus.Ok, await ReorderAsync(tenant.Id, manager, shared, first).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Ok, await ReorderAsync(tenant.Id, owner, two, one).ConfigureAwait(true));
        List<Guid> listed = [.. (await this.Pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true)).Select(static p => p.Id)];
        Assert.True(listed.IndexOf(shared) < listed.IndexOf(first));
        Assert.True(listed.IndexOf(two) < listed.IndexOf(one));

        // A part, an archived one, a mix of owners and another organization's are refused.
        Assert.Equal(DealPipelineWriteStatus.Invalid, await ReorderAsync(tenant.Id, manager, first).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Invalid, await ReorderAsync(tenant.Id, manager, first, shared, gone).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Invalid, await ReorderAsync(tenant.Id, manager, first, shared, one).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Forbidden, await ReorderAsync(tenant.Id, owner, first, shared).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Forbidden, await ReorderAsync(tenant.Id, outsider, one, two).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Forbidden, await ReorderAsync(tenant.Id, manager, one, two).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Invalid, await ReorderAsync(other.Id, Manager(other), shared, first).ConfigureAwait(true));
    }

    [Fact]
    public async Task Archiving_MovesTheOpenDeals_AndAReopenedOneNeverReturnsToIt()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("archive").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        Guid second = await this.CreateAsync(tenant, manager, "Đại lý").ConfigureAwait(true);
        Dictionary<Guid, DealPipelineRecord> all = (await this.Pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true)).ToDictionary(static p => p.Id);
        DealPipelineRecord first = all.Values.Single(static p => p.IsDefault);

        DealRecord closed = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, second, manager, s_now).ConfigureAwait(true)).Deal!;
        _ = await this.Deals.MoveAsync(tenant.Id, closed.Id, 1, all[second].Stages[2].Id, manager, s_now).ConfigureAwait(true);
        _ = await this.Deals.CloseAsync(tenant.Id, closed.Id, 2, DealOutcome.Won, 5, DealLostReason.None, new MemberId(tenant.Member), s_now).ConfigureAwait(true);

        // Reopened while the pipeline lives: its first step.
        DealRecord again = (await this.Deals.ReopenAsync(tenant.Id, closed.Id, 3, new MemberId(tenant.Member), s_now).ConfigureAwait(true)).Deal!;
        Assert.Equal(all[second].Stages[0].Id, again.StageId);
        _ = await this.Deals.CloseAsync(tenant.Id, closed.Id, again.Version, DealOutcome.Lost, null, DealLostReason.Price, new MemberId(tenant.Member), s_now).ConfigureAwait(true);

        DealRecord open = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, second, manager, s_now).ConfigureAwait(true)).Deal!;
        Assert.Equal(DealPipelineWriteStatus.MoveTargetRequired, await this.Pipelines.SetArchivedAsync(tenant.Id, manager, second, true, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Invalid, await this.Pipelines.SetArchivedAsync(tenant.Id, manager, second, true, all[second].Stages[1].Id, s_now, Audit(tenant)).ConfigureAwait(true));
        Assert.Equal(DealPipelineWriteStatus.Ok, await this.Pipelines.SetArchivedAsync(tenant.Id, manager, second, true, first.Stages[1].Id, s_now, Audit(tenant)).ConfigureAwait(true));
        DealRecord moved = (await this.Deals.GetAsync(tenant.Id, open.Id).ConfigureAwait(true))!;
        Assert.Equal((first.Stages[1].Id, open.Version + 1), (moved.StageId, moved.Version));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_step WHERE deal_id = '{open.Id}' AND stage_id = '{first.Stages[1].Id}'").ConfigureAwait(true));
        Assert.Equal(DealWriteStatus.Refused, (await this.Deals.MoveAsync(tenant.Id, open.Id, moved.Version, all[second].Stages[0].Id, manager, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, second, manager, s_now).ConfigureAwait(true)).Status);

        // Reopened after the archive: the default one's first step.
        DealRecord back = (await this.Deals.GetAsync(tenant.Id, closed.Id).ConfigureAwait(true))!;
        Assert.Equal(first.Stages[0].Id, (await this.Deals.ReopenAsync(tenant.Id, closed.Id, back.Version, new MemberId(tenant.Member), s_now).ConfigureAwait(true)).Deal!.StageId);

        // Its name is free while it is archived, and restoring respects that.
        _ = await this.CreateAsync(tenant, manager, "Đại lý").ConfigureAwait(true);
        Assert.Equal(DealPipelineWriteStatus.NameConflict, await this.Pipelines.SetArchivedAsync(tenant.Id, manager, second, false, Guid.Empty, s_now, Audit(tenant)).ConfigureAwait(true));
    }

    // Archiving moves deals, so who does not assign conversations needs to see every customer it would move.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArchivingWhatHoldsACustomer_NeedsTheSightOfThem(bool wholePipeline)
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("sight").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        DealActor owner = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        DealActor colleague = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        Guid account = await this.SeedAccountAsync(tenant).ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{tenant.Id.Value}', '{account}', 3)").ConfigureAwait(true);
        Guid own = await this.CreateAsync(tenant, owner, "Riêng", personal: true).ConfigureAwait(true);
        DealPipelineRecord pipeline = (await this.Pipelines.ListAsync(tenant.Id, owner, false, s_now).ConfigureAwait(true)).Single(p => p.Id == own);
        Guid step = pipeline.Stages[0].Id;
        Guid inside = pipeline.Stages[1].Id;
        Guid outside = (await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true))[0].Id;
        Guid target = wholePipeline ? outside : inside;

        async Task<bool> ArchiveAsync(DealActor who, Guid moveTo, bool expectForbidden, bool expectTargetRequired = false)
        {
            if (wholePipeline)
            {
                DealPipelineWriteStatus status = await this.Pipelines.SetArchivedAsync(tenant.Id, who, own, true, moveTo, s_now, Audit(tenant)).ConfigureAwait(false);
                Assert.Equal(expectForbidden ? DealPipelineWriteStatus.Forbidden : expectTargetRequired ? DealPipelineWriteStatus.MoveTargetRequired : DealPipelineWriteStatus.Ok, status);
                return status == DealPipelineWriteStatus.Ok;
            }

            DealStageWriteStatus written = await this.Stages.SetArchivedAsync(tenant.Id, who, step, true, moveTo, s_now, Audit(tenant)).ConfigureAwait(false);
            Assert.Equal(expectForbidden ? DealStageWriteStatus.Forbidden : expectTargetRequired ? DealStageWriteStatus.MoveTargetRequired : DealStageWriteStatus.Ok, written);
            return written == DealStageWriteStatus.Ok;
        }

        async Task<(Guid Contact, DealRecord Deal)> CustomerAsync(Guid assignee)
        {
            Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(false);
            await this.ExecAsync($"INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, assignee_member_ids) VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{account}', '{contact}', '{contact:N}', 1, now(), ARRAY['{assignee}']::uuid[])").ConfigureAwait(false);
            DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, own, owner, s_now).ConfigureAwait(false)).Deal!;
            return (contact, deal);
        }

        // One they see, and one a manager has since handed to a colleague.
        (_, DealRecord seen) = await CustomerAsync(owner.MemberId).ConfigureAwait(true);
        (Guid contact, DealRecord handed) = await CustomerAsync(colleague.MemberId).ConfigureAwait(true);

        Assert.False(await ArchiveAsync(owner, Guid.Empty, expectForbidden: true).ConfigureAwait(true));
        Assert.False(await ArchiveAsync(owner, target, expectForbidden: true).ConfigureAwait(true));
        foreach (DealRecord deal in (DealRecord[])[seen, handed])
        {
            DealRecord now = (await this.Deals.GetAsync(tenant.Id, deal.Id).ConfigureAwait(true))!;
            Assert.Equal((step, 1L), (now.StageId, now.Version));
        }

        Assert.Contains((await this.Pipelines.ListAsync(tenant.Id, owner, false, s_now).ConfigureAwait(true)).Single(p => p.Id == own).Stages, s => s.Id == step && !s.Archived);

        // Handed back, they see every one of them.
        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY['{owner.MemberId}']::uuid[] WHERE contact_id = '{contact}'").ConfigureAwait(true);
        Assert.False(await ArchiveAsync(owner, Guid.Empty, expectForbidden: false, expectTargetRequired: true).ConfigureAwait(true));
        Assert.True(await ArchiveAsync(owner, target, expectForbidden: false).ConfigureAwait(true));
        Assert.Equal(target, (await this.Deals.GetAsync(tenant.Id, handed.Id).ConfigureAwait(true))!.StageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AManager_ArchivesWhatHoldsCustomersOfOthers(bool wholePipeline)
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("sight-manager").ConfigureAwait(true);
        DealActor owner = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        Guid own = await this.CreateAsync(tenant, owner, "Riêng", personal: true).ConfigureAwait(true);
        DealPipelineRecord pipeline = (await this.Pipelines.ListAsync(tenant.Id, owner, false, s_now).ConfigureAwait(true)).Single(p => p.Id == own);
        Guid outside = (await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true))[0].Id;

        // No conversation and added by nobody: an agent does not see them.
        DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, own, owner, s_now).ConfigureAwait(true)).Deal!;

        if (wholePipeline)
        {
            Assert.Equal(DealPipelineWriteStatus.Ok, await this.Pipelines.SetArchivedAsync(tenant.Id, Manager(tenant), own, true, outside, s_now, Audit(tenant)).ConfigureAwait(true));
        }
        else
        {
            outside = pipeline.Stages[1].Id;
            Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.SetArchivedAsync(tenant.Id, Manager(tenant), deal.StageId, true, outside, s_now, Audit(tenant)).ConfigureAwait(true));
        }

        Assert.Equal(outside, (await this.Deals.GetAsync(tenant.Id, deal.Id).ConfigureAwait(true))!.StageId);
    }

    [Fact]
    public async Task ArchivingAgainstOpensMovesAndInboundMessages_LeavesNoOpenDealBehind_AndLosesNoMessage()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("races").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        Guid account = await this.SeedAccountAsync(tenant).ConfigureAwait(true);

        // Two first uses of one organization store one first pipeline and one set of steps.
        _ = await Task.WhenAll(
            Task.Run(() => this.Pipelines.ListAsync(tenant.Id, manager, false, s_now)),
            Task.Run(() => this.Pipelines.ListAsync(tenant.Id, manager, false, s_now))).ConfigureAwait(true);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_pipeline WHERE organization_id = '{tenant.Id.Value}'").ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_stage WHERE organization_id = '{tenant.Id.Value}'").ConfigureAwait(true));

        for (int round = 0; round < Rounds; round++)
        {
            Guid second = await this.CreateAsync(tenant, manager, $"Vòng {round}").ConfigureAwait(true);
            IReadOnlyList<DealPipelineRecord> all = await this.Pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true);
            DealPipelineRecord target = all.Single(p => p.Id == second);
            DealPipelineRecord safe = all.Single(static p => p.IsDefault);
            DealRecord mover = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, safe.Id, manager, s_now).ConfigureAwait(true)).Deal!;
            _ = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, second, manager, s_now).ConfigureAwait(true)).Deal!;
            Guid fresh = await this.SeedContactAsync(tenant).ConfigureAwait(true);

            Task<DealPipelineWriteStatus> archive = Task.Run(() => this.Pipelines.SetArchivedAsync(tenant.Id, manager, second, true, safe.Stages[0].Id, s_now, Audit(tenant)));
            Task<DealWriteResult> move = Task.Run(() => this.Deals.MoveAsync(tenant.Id, mover.Id, 1, target.Stages[1].Id, manager, s_now));
            Task<DealWriteResult> open = Task.Run(() => this.Deals.OpenAsync(tenant.Id, fresh, Guid.Empty, second, manager, s_now));
            Task<ApplyInboundResult> inbound = Task.Run(() => this.ReceiveAsync(tenant, account, $"vào {round}"));
            await Task.WhenAll(archive, move, open, inbound).ConfigureAwait(true);

            Assert.Equal(DealPipelineWriteStatus.Ok, await archive.ConfigureAwait(true));
            Assert.Null((await inbound.ConfigureAwait(true)).DealFailure);
            Assert.NotNull((await inbound.ConfigureAwait(true)).OpenedDeal);
            Assert.Equal(0L, await this.ScalarAsync<long>(
                $"SELECT count(*) FROM omni_deal d JOIN omni_deal_stage s ON s.id = d.stage_id WHERE d.outcome = 0 AND s.pipeline_id = '{second}'").ConfigureAwait(true));
        }

        // A message that arrives while the default pipeline's first step is archived still opens its deal.
        for (int round = 0; round < Rounds; round++)
        {
            Guid fallback = (await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true))[1].Id;
            Guid doomed = (await this.Stages.ListAsync(tenant.Id, false, s_now).ConfigureAwait(true))[0].Id;
            Task<DealStageWriteStatus> archive = Task.Run(() => this.Stages.SetArchivedAsync(tenant.Id, manager, doomed, true, fallback, s_now, Audit(tenant)));
            Task<ApplyInboundResult> inbound = Task.Run(() => this.ReceiveAsync(tenant, account, $"bước {round}"));
            await Task.WhenAll(archive, inbound).ConfigureAwait(true);

            Assert.Equal(DealStageWriteStatus.Ok, await archive.ConfigureAwait(true));
            Assert.NotNull((await inbound.ConfigureAwait(true)).OpenedDeal);
            Assert.Equal(DealStageWriteStatus.Ok, (await this.Stages
                .UpsertAsync(tenant.Id, manager, Guid.Empty, Guid.Empty, $"Thay {round}", 1, s_now, Audit(tenant)).ConfigureAwait(true)).Status);
        }

        // A message that arrives while another pipeline becomes the default still opens its deal.
        for (int round = 0; round < Rounds; round++)
        {
            Guid next = await this.CreateAsync(tenant, manager, $"Mặc định {round}").ConfigureAwait(true);
            Task<DealPipelineWriteStatus> swap = Task.Run(() => this.Pipelines.SetDefaultAsync(tenant.Id, next, s_now, Audit(tenant)));
            Task<ApplyInboundResult> inbound = Task.Run(() => this.ReceiveAsync(tenant, account, $"đổi {round}"));
            await Task.WhenAll(swap, inbound).ConfigureAwait(true);
            Assert.NotNull((await inbound.ConfigureAwait(true)).OpenedDeal);
        }
    }

    [Fact]
    public async Task MergingContactsWithDealsInTwoPipelines_KeepsTheSurvivorsDealWhereItStands()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("merge").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        Guid second = await this.CreateAsync(tenant, manager, "Đại lý").ConfigureAwait(true);
        Guid survivor = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Guid source = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        DealRecord kept = (await this.Deals.OpenAsync(tenant.Id, survivor, Guid.Empty, second, manager, s_now).ConfigureAwait(true)).Deal!;
        DealRecord other = (await this.Deals.OpenAsync(tenant.Id, source, Guid.Empty, Guid.Empty, manager, s_now).ConfigureAwait(true)).Deal!;

        MergeContactsOutcome outcome = await new PostgresInboxQueryStore(_runtime!)
            .MergeContactsAsync(tenant.Id, new MemberId(tenant.Member), survivor, [source], s_now)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Dictionary<Guid, DealRecord> deals = (await this.Deals.ListForContactAsync(tenant.Id, survivor).ConfigureAwait(true)).ToDictionary(static d => d.Id);
        Assert.Equal((DealOutcome.Open, kept.StageId), (deals[kept.Id].Outcome, deals[kept.Id].StageId));
        Assert.Equal((DealOutcome.Lost, DealLostReason.Merged, other.StageId), (deals[other.Id].Outcome, deals[other.Id].LostReason, deals[other.Id].StageId));
    }

    [Fact]
    public async Task AnErasedOwnersPipeline_BecomesAManagersOne_KeepingItsNameAndCustomers()
    {
        await this.MigrateAsync().ConfigureAwait(true);
        Tenant tenant = await this.SeedTenantAsync("erase").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("erase-other").ConfigureAwait(true);
        DealActor manager = Manager(tenant);
        DealActor owner = Agent(tenant) with { MemberId = await this.SeedMemberAsync(tenant).ConfigureAwait(true) };
        _ = await this.CreateAsync(tenant, manager, "Chung").ConfigureAwait(true);
        Guid restricted = await this.CreateAsync(tenant, manager, "Đại lý", everybody: false, members: [owner.MemberId]).ConfigureAwait(true);
        Guid own = await this.CreateAsync(tenant, owner, "Chung", personal: true).ConfigureAwait(true);
        DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, await this.SeedContactAsync(tenant).ConfigureAwait(true), Guid.Empty, own, owner, s_now).ConfigureAwait(true)).Deal!;
        PostgresDataSubjectExportReader export = new(_runtime!);

        Assert.Equal(["Chung"], (await export.ListExportDealPipelinesAsync(tenant.Id, new MemberId(owner.MemberId)).ConfigureAwait(true)).Select(static p => p.Name));
        Assert.Empty(await new PostgresDataSubjectExportReader(_admin!).ListExportDealPipelinesAsync(other.Id, new MemberId(owner.MemberId)).ConfigureAwait(true));

        // Another organization's erasure of the same id touches nothing.
        PostgresDataSubjectErasureStore erasure = new(_admin!);
        await erasure.ReleaseMemberDealPipelinesAsync(other.Id, new MemberId(owner.MemberId), s_now).ConfigureAwait(true);
        _ = Assert.Single(await export.ListExportDealPipelinesAsync(tenant.Id, new MemberId(owner.MemberId)).ConfigureAwait(true));

        await new PostgresDataSubjectErasureStore(_runtime!).ReleaseMemberDealPipelinesAsync(tenant.Id, new MemberId(owner.MemberId), s_now).ConfigureAwait(true);

        Assert.Empty(await export.ListExportDealPipelinesAsync(tenant.Id, new MemberId(owner.MemberId)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_pipeline_member WHERE member_id = '{owner.MemberId}'").ConfigureAwait(true));
        IReadOnlyList<DealPipelineRecord> all = await this.Pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true);
        DealPipelineRecord released = all.Single(p => p.Id == own);
        Assert.Equal(("Chung", Guid.Empty, false), (released.Name, released.OwnerMemberId, released.ForEverybody));
        Assert.Empty(all.Single(p => p.Id == restricted).MemberIds);
        Assert.Equal(deal.StageId, (await this.Deals.GetAsync(tenant.Id, deal.Id).ConfigureAwait(true))!.StageId);
        Assert.DoesNotContain(await this.Pipelines.ListAsync(tenant.Id, Agent(tenant), false, s_now).ConfigureAwait(true), p => p.Id == own && p.CanUse);
    }

    private static DealActor Manager(Tenant tenant) => new(tenant.Member, ManagesAll: true, OwnsPipelines: true);

    private static DealActor Agent(Tenant tenant) => new(tenant.Member, ManagesAll: false, OwnsPipelines: true);

    private static AuditLogEntry Audit(Tenant tenant)
        => AuditLogEntry.Create(tenant.Id, new MemberId(tenant.Member), AuditAction.DealPipelinesChanged, s_now);

    private Task<DealPipelineUpsertResult> TryCreateAsync(Tenant tenant, DealActor actor, string name, bool personal = false, bool everybody = true, Guid[]? members = null)
        => this.Pipelines.UpsertAsync(tenant.Id, actor, new DealPipelineDraft(Guid.Empty, name, personal, everybody, members ?? []), s_now, Audit(tenant));

    private async Task<Guid> CreateAsync(Tenant tenant, DealActor actor, string name, bool personal = false, bool everybody = true, Guid[]? members = null)
    {
        DealPipelineUpsertResult result = await this.TryCreateAsync(tenant, actor, name, personal, everybody, members).ConfigureAwait(false);
        Assert.Equal(DealPipelineWriteStatus.Ok, result.Status);
        return result.PipelineId;
    }

    private Task<ApplyInboundResult> ReceiveAsync(Tenant tenant, Guid account, string thread)
        => new PostgresOmnichannelTestStores(_runtime!).InboundMessages.ApplyInboundMessageAsync(tenant.Id, new InboundMessageInput
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = thread,
            DisplayName = "Khách",
            ProviderMessageId = $"m{Interlocked.Increment(ref _sent)}",
            Body = "xin chào",
            SentAt = DateTimeOffset.UtcNow,
            Kind = ChannelConversationKind.Direct,
        });

    private async Task<Tenant> SeedTenantAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}', 'Organization {slug}', 1)").ConfigureAwait(false);
        Tenant tenant = new(organization, Guid.Empty);
        return tenant with { Member = await this.SeedMemberAsync(tenant).ConfigureAwait(false) };
    }

    private async Task<Guid> SeedMemberAsync(Tenant tenant)
    {
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES ('{tenant.Id.Value}', '{member}', 'M', '{member:N}@care.vn', 0, 1, now())").ConfigureAwait(false);
        return member;
    }

    private async Task<Guid> SeedAccountAsync(Tenant tenant)
        => (await new PostgresOmnichannelTestStores(_runtime!).Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = tenant.Id,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = new MemberId(tenant.Member),
        }).ConfigureAwait(false)).Id;

    private async Task<Guid> SeedContactAsync(Tenant tenant)
    {
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{tenant.Id.Value}', '{contact}', 'Khách')").ConfigureAwait(false);
        return contact;
    }

    // A step as the release before pipelines wrote it.
    private async Task<Guid> OldStageAsync(Tenant tenant, string name, int order, bool archived)
    {
        Guid stage = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_deal_stage (organization_id, id, name, sort_order, archived, created_at, updated_at) VALUES ('{tenant.Id.Value}', '{stage}', '{name}', {order}, {archived}, now(), now())").ConfigureAwait(false);
        return stage;
    }

    private async Task<(Guid Contact, Guid Deal)> OldDealAsync(Tenant tenant, Guid stage)
    {
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(false);
        Guid deal = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, need, opened_at, changed_at) VALUES ('{tenant.Id.Value}', '{deal}', '{contact}', '{stage}', '', now(), now())").ConfigureAwait(false);
        return (contact, deal);
    }

    // Applies the pending scripts and connects as the role the server runs as.
    private async Task MigrateAsync()
    {
        await SqlMigrationRunner.MigrateAsync(_admin!).ConfigureAwait(false);
        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        NpgsqlConnectionStringBuilder runtime = new(_postgres.GetConnectionString()) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
    }

    private async Task ApplyScriptsBeforeAsync(string prefix)
    {
        Assembly assembly = typeof(SqlMigrationRunner).Assembly;
        await this.ExecAsync("CREATE TABLE IF NOT EXISTS schema_migrations (version text PRIMARY KEY, checksum bytea NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());").ConfigureAwait(false);
        foreach (string name in assembly.GetManifestResourceNames()
            .Where(static n => n.StartsWith(ScriptPrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal))
        {
            string version = name[ScriptPrefix.Length..];
            if (string.CompareOrdinal(version, prefix) >= 0)
            {
                break;
            }

            using Stream stream = assembly.GetManifestResourceStream(name)!;
            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string sql = await reader.ReadToEndAsync().ConfigureAwait(false);
            await this.ExecAsync($"BEGIN;\n{sql}\n;COMMIT;").ConfigureAwait(false);
            using NpgsqlCommand record = _admin!.CreateCommand("INSERT INTO schema_migrations (version, checksum) VALUES ($1, $2);");
            _ = record.Parameters.AddWithValue(version);
            _ = record.Parameters.AddWithValue(Keccak256.HashData(Encoding.UTF8.GetBytes(sql)));
            _ = await record.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private sealed record Tenant(OrganizationId Id, Guid Member);
}
