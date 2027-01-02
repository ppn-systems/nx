// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One of the member's own pipelines, or one of its steps, as a line that can be moved.</summary>
public sealed partial class CustomerPipelineLineViewModel : ObservableObject
{
    internal CustomerPipelineLineViewModel(Guid id) => this.Id = id;

    /// <summary>The pipeline or the step.</summary>
    public Guid Id { get; }

    /// <summary>The stored name.</summary>
    [ObservableProperty]
    public partial string Name { get; internal set; } = string.Empty;

    /// <summary>The name being typed.</summary>
    [ObservableProperty]
    public partial string Input { get; set; } = string.Empty;

    /// <summary>Colour of a step.</summary>
    [ObservableProperty]
    public partial uint ColorArgb { get; internal set; }

    /// <summary>An archived one offers only its restoring.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(ShowsNameField))]
    public partial bool IsArchived { get; internal set; }

    /// <summary>True for the step a phone shows whole.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNameField))]
    public partial bool IsOpen { get; internal set; }

    /// <summary>True when an open step has a name to type.</summary>
    public bool ShowsNameField => this.IsOpen && this.IsActive;

    /// <summary>True when it is not archived.</summary>
    public bool IsActive => !this.IsArchived;

    /// <summary>True when it can go up.</summary>
    [ObservableProperty]
    public partial bool CanMoveUp { get; internal set; }

    /// <summary>True when it can go down.</summary>
    [ObservableProperty]
    public partial bool CanMoveDown { get; internal set; }

    /// <summary>The eight colours of a step.</summary>
    public ObservableRangeList<CustomerColorChoice> Swatches { get; } = [];
}

/// <summary>One colour a step can take.</summary>
/// <param name="LineId">The step.</param>
/// <param name="ColorArgb">The colour.</param>
/// <param name="Name">What a screen reader says.</param>
/// <param name="IsSelected">True for the step's colour.</param>
public sealed record CustomerColorChoice(Guid LineId, uint ColorArgb, string Name, bool IsSelected);

/// <summary>Where customers can go when a pipeline or a step is archived.</summary>
/// <param name="Id">The pipeline or the step.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsSelected">True for the chosen one.</param>
public sealed record CustomerTargetChoice(Guid Id, string Name, bool IsSelected);

/// <summary>
/// The member's own pipelines: make, rename, order, archive and restore them and their steps. Shared pipelines are not
/// changed here, also by who may change them.
/// </summary>
public sealed partial class CustomerPipelinesViewModel : ObservableObject, IDisposable
{
    /// <summary>Longest name of a pipeline or a step.</summary>
    public const int MaxNameLength = 40;

    private const int MaxSteps = 8;
    private const int MaxOwn = 5;

    private readonly ICustomerCareClient _client;
    private readonly CustomerStageCatalog _stages;
    private readonly LocalizationService _loc;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly Guid _me;
    private readonly Action<string> _closedWith;

    // What an archive is asked about: the pipeline, and for a step the step.
    private (Guid PipelineId, Guid StageId)? _asked;
    private Guid _targetPipeline;
    private Guid _targetStage;

    // What the open form was last shown, so that a change from elsewhere is told apart from the member's own.
    private string _signature = string.Empty;
    private string _noticeKey = string.Empty;
    private int _generation;
    private bool _writing;

    internal CustomerPipelinesViewModel(
        ICustomerCareClient client,
        CustomerStageCatalog stages,
        LocalizationService localization,
        Func<OmnichannelPermissionSet> permissions,
        Guid me,
        Action<string> closedWith)
    {
        _client = client;
        _stages = stages;
        _loc = localization;
        _permissions = permissions;
        _me = me;
        _closedWith = closedWith;
        _stages.Changed += this.OnStagesChanged;
    }

    /// <summary>True while the page is on screen.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>The member's own pipelines, archived ones last.</summary>
    public ObservableRangeList<CustomerPipelineLineViewModel> Items { get; } = [];

    /// <summary>Name of a new pipeline.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewName { get; set; } = string.Empty;

    /// <summary>True while one pipeline is edited.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsList))]
    public partial bool IsEditing { get; private set; }

    /// <summary>True while the pipelines are listed.</summary>
    public bool IsList => !this.IsEditing && !this.IsAsking;

    /// <summary>The edited pipeline.</summary>
    internal Guid Edited { get; private set; }

    /// <summary>Name of the edited pipeline.</summary>
    [ObservableProperty]
    public partial string NameInput { get; set; } = string.Empty;

    /// <summary>Its steps, archived ones last.</summary>
    public ObservableRangeList<CustomerPipelineLineViewModel> Steps { get; } = [];

    /// <summary>Name of a new step.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddStepCommand))]
    public partial string NewStepName { get; set; } = string.Empty;

    /// <summary>True while it is asked where the customers go.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsList))]
    [NotifyPropertyChangedFor(nameof(ShowsEditor))]
    public partial bool IsAsking { get; private set; }

    /// <summary>True when the edited pipeline is shown, and nothing is asked over it.</summary>
    public bool ShowsEditor => this.IsEditing && !this.IsAsking;

    /// <summary>The question.</summary>
    [ObservableProperty]
    public partial string QuestionText { get; private set; } = string.Empty;

    /// <summary>The pipelines the customers can go to; empty when a step is archived.</summary>
    public ObservableRangeList<CustomerTargetChoice> TargetPipelines { get; } = [];

    /// <summary>The steps they can go to.</summary>
    public ObservableRangeList<CustomerTargetChoice> TargetSteps { get; } = [];

    /// <summary>One line about what did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Notice"/> is shown.</summary>
    public bool HasNotice => this.Notice.Length > 0;

    private bool May => _permissions() is { CanHandle: true, CanOwnPipelines: true };

    private IEnumerable<CustomerPipeline> Own
        => _stages.Listed.Where(p => p.OwnerMemberId == _me).OrderBy(static p => p.IsArchived).ThenBy(static p => p.SortOrder);

    /// <summary>Opens the page.</summary>
    [RelayCommand]
    public void Open()
    {
        if (!this.May)
        {
            return;
        }

        this.Close();
        this.IsOpen = true;
        this.Show();
    }

    /// <summary>Leaves the page.</summary>
    public void Close()
    {
        _generation++;
        _writing = false;
        this.IsOpen = false;
        this.LeaveEditor();
        this.NewName = string.Empty;
        this.SetNotice(string.Empty);
        this.Items.ReplaceAll([]);
    }

    /// <summary>One level back: from the question, then from the pipeline, then from the page.</summary>
    [RelayCommand]
    public void Back()
    {
        if (this.IsAsking)
        {
            this.CancelQuestion();
        }
        else if (this.IsEditing)
        {
            this.LeaveEditor();
            this.SetNotice(string.Empty);
            this.Show();
        }
        else
        {
            this.Close();
        }
    }

    /// <summary>A lost right closes the page with a word.</summary>
    internal void OnPermissionsChanged()
    {
        if (this.IsOpen && !this.May)
        {
            this.Close();
            _closedWith(nameof(LocalizationService.CareForbidden));
        }
    }

    internal void ShowTexts()
    {
        this.SetNotice(_noticeKey);
        if (this.IsOpen)
        {
            this.Show();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _stages.Changed -= this.OnStagesChanged;

    private void OnStagesChanged()
    {
        if (!this.IsOpen)
        {
            return;
        }

        // While a write of this member is under way the change is theirs.
        Guid subject = _asked?.PipelineId ?? (this.IsEditing ? this.Edited : Guid.Empty);
        if (!_writing && subject != Guid.Empty && Signature(_stages.Pipeline(subject), _stages.IsListed(subject)) != _signature)
        {
            this.LeaveEditor();
            this.SetNotice(nameof(LocalizationService.PipelineChangedElsewhere));
        }

        this.Show();
    }

    private static string Signature(CustomerPipeline? pipeline, bool listed)
        => pipeline is null || !listed
            ? string.Empty
            : string.Join('\n', new[] { pipeline.Name, pipeline.IsArchived.ToString() }.Concat(pipeline.Stages.Select(static s =>
                string.Create(CultureInfo.InvariantCulture, $"{s.StageId} {s.SortOrder} {s.IsArchived} {s.ColorArgb} {s.Name}"))));

    private void LeaveEditor()
    {
        _asked = null;
        this.IsAsking = false;
        this.IsEditing = false;
        this.Edited = Guid.Empty;
        this.NameInput = this.NewStepName = string.Empty;
        this.Steps.ReplaceAll([]);
        this.OnPropertyChanged(nameof(this.ShowsEditor));
    }

    private void Show()
    {
        CustomerPipeline[] own = [.. this.Own];
        int active = own.Count(static p => !p.IsArchived);
        Sync(this.Items, own.Select((p, i) => (p.PipelineId, p.Name, 0u, p.IsArchived, Up: !p.IsArchived && i > 0, Down: !p.IsArchived && i < active - 1)));

        if (this.IsEditing && _stages.Pipeline(this.Edited) is { IsArchived: false } pipeline && _stages.IsListed(this.Edited))
        {
            CustomerDealStage[] steps = [.. pipeline.Stages.OrderBy(static s => s.IsArchived).ThenBy(static s => s.SortOrder)];
            int live = steps.Count(static s => !s.IsArchived);
            Sync(this.Steps, steps.Select((s, i) => (s.StageId, s.Name, s.ColorArgb, s.IsArchived, Up: !s.IsArchived && i > 0, Down: !s.IsArchived && i < live - 1)));
            foreach (CustomerPipelineLineViewModel line in this.Steps)
            {
                line.Swatches.ReplaceAll(LabelPalette.Stored.Select((color, index) => new CustomerColorChoice(
                    line.Id, color, _loc.Get(string.Create(CultureInfo.InvariantCulture, $"PipelineColor{index}")), color == line.ColorArgb)));
            }

            _signature = Signature(pipeline, listed: true);
        }
        else if (this.IsEditing)
        {
            this.LeaveEditor();
        }
    }

    // The same line objects, so that the focus and what is being typed stay.
    private static void Sync(
        ObservableRangeList<CustomerPipelineLineViewModel> lines,
        IEnumerable<(Guid Id, string Name, uint Color, bool IsArchived, bool Up, bool Down)> stored)
    {
        List<CustomerPipelineLineViewModel> target = [];
        foreach ((Guid id, string name, uint color, bool archived, bool up, bool down) in stored)
        {
            CustomerPipelineLineViewModel line = lines.FirstOrDefault(l => l.Id == id) ?? new(id);
            if (line.Input == line.Name)
            {
                line.Input = name;
            }

            line.Name = name;
            line.ColorArgb = color;
            line.IsArchived = archived;
            line.CanMoveUp = up;
            line.CanMoveDown = down;
            target.Add(line);
        }

        if (!target.SequenceEqual(lines))
        {
            lines.SynchronizeTo(target);
        }
    }

    // One step at a time, so that the others stay one row each.
    [RelayCommand]
    private void ToggleStep(CustomerPipelineLineViewModel? line)
    {
        if (line is null)
        {
            return;
        }

        bool open = !line.IsOpen;
        foreach (CustomerPipelineLineViewModel step in this.Steps)
        {
            step.IsOpen = open && ReferenceEquals(step, line);
        }
    }

    [RelayCommand]
    private void Edit(CustomerPipelineLineViewModel? line)
    {
        if (line is not { IsArchived: false } || _stages.Pipeline(line.Id) is not { } pipeline)
        {
            return;
        }

        this.LeaveEditor();
        this.SetNotice(string.Empty);
        this.Edited = line.Id;
        this.NameInput = pipeline.Name;
        this.IsEditing = true;
        this.OnPropertyChanged(nameof(this.ShowsEditor));
        this.Show();
    }

    private bool CanAdd => !string.IsNullOrWhiteSpace(this.NewName);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        if (this.Own.Count(static p => !p.IsArchived) >= MaxOwn)
        {
            this.SetNotice(nameof(LocalizationService.PipelineOwnLimit));
            return;
        }

        string name = this.NewName.Trim();
        OpStatus? status = await this.WriteAsync(() => _client.SavePipelineAsync(Guid.Empty, name))
            .ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            this.NewName = string.Empty;
        }

        // The app checked the name and the member's own five: what is left is the organization's limit.
        this.SayNamed(status, invalid: nameof(LocalizationService.PipelineOrganizationLimit));
    }

    [RelayCommand]
    private async Task RenameAsync()
    {
        string name = this.NameInput.Trim();
        Guid pipeline = this.Edited;
        if (name.Length == 0 || !this.IsEditing)
        {
            return;
        }

        this.SayNamed(
            await this.WriteAsync(() => _client.SavePipelineAsync(pipeline, name)).ConfigureAwait(true));
    }

    [RelayCommand]
    private Task MoveUpAsync(CustomerPipelineLineViewModel? line) => this.StepAsync(line, -1);

    [RelayCommand]
    private Task MoveDownAsync(CustomerPipelineLineViewModel? line) => this.StepAsync(line, 1);

    private Task StepAsync(CustomerPipelineLineViewModel? line, int by)
    {
        if (line is null)
        {
            return Task.CompletedTask;
        }

        ObservableRangeList<CustomerPipelineLineViewModel> lines = this.Items.Contains(line) ? this.Items : this.Steps;
        return this.ReorderAsync(line, lines.IndexOf(line) + by);
    }

    /// <summary>Puts a pipeline or a step at another place among the active ones, as a drag does.</summary>
    public async Task ReorderAsync(CustomerPipelineLineViewModel line, int to)
    {
        ArgumentNullException.ThrowIfNull(line);
        bool pipelines = this.Items.Contains(line);
        List<CustomerPipelineLineViewModel> active = [.. (pipelines ? this.Items : this.Steps).Where(static l => !l.IsArchived)];
        int from = active.IndexOf(line);
        if (from < 0 || to < 0 || to >= active.Count || to == from)
        {
            return;
        }

        active.RemoveAt(from);
        active.Insert(to, line);
        Guid[] order = [.. active.Select(static l => l.Id)];
        OpStatus? status = await this.WriteAsync(() => pipelines ? _client.ReorderPipelinesAsync(order) : _client.ReorderStagesAsync(order))
            .ConfigureAwait(true);
        this.Say(status, status is OpStatus.Invalid or OpStatus.Conflict ? nameof(LocalizationService.PipelineOrderChanged) : null);
    }

    private bool CanAddStep => !string.IsNullOrWhiteSpace(this.NewStepName);

    [RelayCommand(CanExecute = nameof(CanAddStep))]
    private async Task AddStepAsync()
    {
        if (!this.IsEditing)
        {
            return;
        }

        if (this.Steps.Count(static l => !l.IsArchived) >= MaxSteps)
        {
            this.SetNotice(nameof(LocalizationService.PipelineStepLimit));
            return;
        }

        string name = this.NewStepName.Trim();
        Guid pipeline = this.Edited;
        uint color = LabelPalette.Stored[this.Steps.Count % LabelPalette.Stored.Count];
        OpStatus? status = await this.WriteAsync(() => _client.SaveStageAsync(pipeline, Guid.Empty, name, color))
            .ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            this.NewStepName = string.Empty;
        }

        this.SayNamed(status);
    }

    [RelayCommand]
    private async Task RenameStepAsync(CustomerPipelineLineViewModel? line)
    {
        if (line is null || line.Input.Trim().Length == 0)
        {
            return;
        }

        string name = line.Input.Trim();
        Guid pipeline = this.Edited;
        this.SayNamed(await this.WriteAsync(() => _client.SaveStageAsync(pipeline, line.Id, name, line.ColorArgb))
            .ConfigureAwait(true));
    }

    [RelayCommand]
    private async Task ColorStepAsync(CustomerColorChoice? choice)
    {
        if (choice is null || choice.IsSelected || this.Steps.FirstOrDefault(l => l.Id == choice.LineId) is not { } line)
        {
            return;
        }

        Guid pipeline = this.Edited;
        this.SayNamed(await this.WriteAsync(() => _client.SaveStageAsync(pipeline, line.Id, line.Name, choice.ColorArgb))
            .ConfigureAwait(true));
    }

    /// <summary>Archives a pipeline, asking where its customers go when the server says it holds some.</summary>
    [RelayCommand]
    private Task ArchiveAsync(CustomerPipelineLineViewModel? line)
        => line is { IsArchived: false } ? this.TryArchiveAsync((line.Id, Guid.Empty), Guid.Empty) : Task.CompletedTask;

    [RelayCommand]
    private async Task RestoreAsync(CustomerPipelineLineViewModel? line)
    {
        if (line is not { IsArchived: true })
        {
            return;
        }

        if (this.Own.Count(static p => !p.IsArchived) >= MaxOwn)
        {
            this.SetNotice(nameof(LocalizationService.PipelineOwnLimit));
            return;
        }

        this.SayNamed(
            await this.WriteAsync(() => _client.ArchivePipelineAsync(line.Id, archived: false, Guid.Empty)).ConfigureAwait(true),
            invalid: nameof(LocalizationService.PipelineOrganizationLimit));
    }

    [RelayCommand]
    private Task ArchiveStepAsync(CustomerPipelineLineViewModel? line)
        => line is { IsArchived: false } ? this.TryArchiveAsync((this.Edited, line.Id), Guid.Empty) : Task.CompletedTask;

    [RelayCommand]
    private async Task RestoreStepAsync(CustomerPipelineLineViewModel? line)
    {
        if (line is not { IsArchived: true })
        {
            return;
        }

        if (this.Steps.Count(static l => !l.IsArchived) >= MaxSteps)
        {
            this.SetNotice(nameof(LocalizationService.PipelineStepLimit));
            return;
        }

        this.SayNamed(await this.WriteAsync(() => _client.ArchiveStageAsync(line.Id, archived: false, Guid.Empty)).ConfigureAwait(true));
    }

    [RelayCommand]
    private void ChooseTargetPipeline(CustomerTargetChoice? choice)
    {
        if (choice is not null)
        {
            _targetPipeline = choice.Id;
            _targetStage = Guid.Empty;
            this.ShowTargets();
        }
    }

    [RelayCommand]
    private void ChooseTargetStep(CustomerTargetChoice? choice)
    {
        if (choice is not null)
        {
            _targetStage = choice.Id;
            this.ShowTargets();
        }
    }

    [RelayCommand]
    private Task ConfirmArchiveAsync()
        => _asked is { } asked && _targetStage != Guid.Empty ? this.TryArchiveAsync(asked, _targetStage) : Task.CompletedTask;

    [RelayCommand]
    private void CancelQuestion()
    {
        _asked = null;
        this.IsAsking = false;
        _signature = Signature(_stages.Pipeline(this.Edited), _stages.IsListed(this.Edited));
    }

    private async Task TryArchiveAsync((Guid PipelineId, Guid StageId) subject, Guid target)
    {
        OpStatus? status = await this.WriteAsync(() => subject.StageId == Guid.Empty
                ? _client.ArchivePipelineAsync(subject.PipelineId, archived: true, target)
                : _client.ArchiveStageAsync(subject.StageId, archived: true, target))
            .ConfigureAwait(true);
        bool targeted = target != Guid.Empty;
        if (status is null)
        {
            return;
        }

        if (status == OpStatus.Ok)
        {
            this.CancelQuestion();
            this.SetNotice(string.Empty);
        }
        else if (status == OpStatus.Conflict && !targeted)
        {
            this.Ask(subject, string.Empty);
        }
        else if (targeted && (status is OpStatus.Invalid or OpStatus.NotFound or OpStatus.Conflict
            || (status == OpStatus.Forbidden && !this.IsUsable(subject, target))))
        {
            this.Ask(subject, nameof(LocalizationService.PipelineTargetGone));
        }
        else if (status == OpStatus.Forbidden)
        {
            // Not the bare refusal: a customer the member cannot see stands there, and a manager can move them.
            this.CancelQuestion();
            this.SetNotice(nameof(LocalizationService.PipelineHiddenCustomer));
        }
        else
        {
            this.Say(status);
        }
    }

    private bool IsUsable((Guid PipelineId, Guid StageId) subject, Guid target)
        => _stages.Find(target) is { IsArchived: false }
            && (subject.StageId != Guid.Empty || _stages.Pipeline(_stages.PipelineOf(target)) is { CanUse: true, IsArchived: false });

    private void Ask((Guid PipelineId, Guid StageId) subject, string notice)
    {
        _asked = subject;
        _signature = Signature(_stages.Pipeline(subject.PipelineId), _stages.IsListed(subject.PipelineId));
        _targetStage = Guid.Empty;
        // The default pipeline is proposed.
        _targetPipeline = subject.StageId != Guid.Empty
            ? subject.PipelineId
            : this.Targets(subject).OrderByDescending(static p => p.IsDefault).FirstOrDefault()?.PipelineId ?? Guid.Empty;
        this.IsAsking = true;
        this.SetNotice(notice);
        this.ShowTargets();
    }

    private IEnumerable<CustomerPipeline> Targets((Guid PipelineId, Guid StageId) subject)
        => _stages.Active.Where(p => p.CanUse && p.PipelineId != subject.PipelineId && CustomerStageCatalog.StagesOf(p).Count > 0);

    private void ShowTargets()
    {
        if (_asked is not { } asked)
        {
            return;
        }

        bool step = asked.StageId != Guid.Empty;
        string name = step ? _stages.Find(asked.StageId)?.Name ?? string.Empty : _stages.Pipeline(asked.PipelineId)?.Name ?? string.Empty;
        this.QuestionText = _loc.Format(nameof(LocalizationService.PipelineArchiveQuestionFormat), name);
        this.TargetPipelines.ReplaceAll(step ? [] : this.Targets(asked).Select(p => new CustomerTargetChoice(p.PipelineId, p.Name, p.PipelineId == _targetPipeline)));
        CustomerDealStage[] stages = [.. CustomerStageCatalog.StagesOf(_stages.Pipeline(_targetPipeline)).Where(s => s.StageId != asked.StageId)];
        if (_targetStage == Guid.Empty && stages.Length > 0)
        {
            _targetStage = stages[0].StageId;
        }

        this.TargetSteps.ReplaceAll(stages.Select(s => new CustomerTargetChoice(s.StageId, s.Name, s.StageId == _targetStage)));
    }

    // One write at a time; the pipelines are read again before it is over, so that the page shows what is stored.
    // Null when nothing was sent, or the page was left meanwhile.
    private async Task<OpStatus?> WriteAsync(Func<Task<OpStatus>> write)
    {
        if (_writing || !this.May)
        {
            return null;
        }

        _writing = true;
        int generation = _generation;
        this.SetNotice(string.Empty);
        OpStatus status = await SessionCallGuard.RunAsync(write, OpStatus.Unavailable).ConfigureAwait(true);
        await _stages.ReadAsync().ConfigureAwait(true);
        if (generation != _generation)
        {
            return null;
        }

        _writing = false;
        this.Show();
        return status;
    }

    // Making, renaming and restoring: a conflict says that the name is in use.
    private void SayNamed(OpStatus? status, string? invalid = null)
        => this.Say(status, status == OpStatus.Conflict ? nameof(LocalizationService.PipelineNameTaken) : status == OpStatus.Invalid ? invalid : null);

    private void Say(OpStatus? status, string? key = null)
    {
        if (status is null or OpStatus.Ok)
        {
            return;
        }

        this.SetNotice(key ?? (status == OpStatus.Forbidden ? nameof(LocalizationService.CareForbidden) : nameof(LocalizationService.CareWriteFailed)));
    }

    private void SetNotice(string key)
    {
        _noticeKey = key;
        this.Notice = key.Length == 0 ? string.Empty : _loc.Get(key);
    }
}
