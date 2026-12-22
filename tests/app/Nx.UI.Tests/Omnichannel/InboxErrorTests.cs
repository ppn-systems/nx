// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>A failed inbox action is seen in the open conversation, and its error ends when it should.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class InboxErrorTests
{
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000e2ff");
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000f4ff");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 15, 0, TimeSpan.Zero);
    private static readonly QuickReplyTemplate s_reply = new(Guid.Parse("01930000-0000-7000-8000-00000000a0ff"), QuickReplyScope.Personal, "/chao", "Chào", "Xin chào", true);

    /// <summary>Every place that writes the inbox error.</summary>
    public enum Writer
    {
        Attachment,
        QuickReplySave,
        QuickReplyDelete,
        TagSave,
        Pin,
        Unread,
        Assignment,
        Contact,
        Load,
    }

    [Theory]
    [InlineData(Writer.Attachment, "ComposerAttachmentKindNotAccepted")]
    [InlineData(Writer.QuickReplySave, "OmnichannelErrorGeneric")]
    [InlineData(Writer.QuickReplyDelete, "OmnichannelErrorQuickReplyDelete")]
    [InlineData(Writer.TagSave, "OmnichannelErrorGeneric")]
    [InlineData(Writer.Pin, "OmnichannelErrorPin")]
    [InlineData(Writer.Unread, "OmnichannelErrorUnread")]
    [InlineData(Writer.Assignment, "OmnichannelErrorAssignment")]
    [InlineData(Writer.Contact, "OmnichannelErrorGeneric")]
    [InlineData(Writer.Load, "OmnichannelLoadFailed")]
    public Task EveryWriter_ShowsItsErrorInTheOpenConversation(Writer writer, string key) => RunAsync(writer, async h =>
    {
        await h.FailAsync(writer).ConfigureAwait(true);
        h.Render();

        // No editor is open: the customer editor and the quick-reply editor are closed again.
        h.CloseEditors(keepError: writer is Writer.QuickReplySave or Writer.Contact);
        h.Render();

        TextBlock line = Assert.Single(h.ShownInConversation(h.Loc.Get(key)));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line));
    });

    [Fact]
    public Task AnEditor_ShowsOnlyItsOwnError() => RunAsync(Writer.Pin, async h =>
    {
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
        h.Render();
        ConversationDetailsView details = h.Find<ConversationDetailsView>();

        Assert.Empty(Shown(details, h.Loc.Get("OmnichannelErrorPin")));
        _ = Assert.Single(h.ShownInConversation(h.Loc.Get("OmnichannelErrorPin")));

        await h.FailAsync(Writer.Contact).ConfigureAwait(true);
        h.Render();

        _ = Assert.Single(Shown(details, h.Loc.Get("OmnichannelErrorGeneric")));
        h.Vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
        Assert.False(h.Vm.CustomerInfo.HasQuickReplyError);
        Assert.True(h.Vm.CustomerInfo.HasContactError);
    });

    [Fact]
    public Task Dismissing_RemovesTheError() => RunAsync(Writer.Pin, async h =>
    {
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        h.Render();

        Button dismiss = h.Find<ConversationTimelineView>().GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "DismissInboxErrorButton");
        Assert.Equal(h.Loc.Get("CloseButton"), AutomationProperties.GetName(dismiss));
        dismiss.Command!.Execute(null);
        h.Render();

        Assert.False(h.Vm.CustomerInfo.HasOmnichannelError);
        Assert.Empty(h.ShownInConversation(h.Loc.Get("OmnichannelErrorPin")));
    });

    [Theory]
    [InlineData(Writer.Attachment)]
    [InlineData(Writer.QuickReplySave)]
    [InlineData(Writer.QuickReplyDelete)]
    [InlineData(Writer.TagSave)]
    [InlineData(Writer.Pin)]
    [InlineData(Writer.Unread)]
    [InlineData(Writer.Assignment)]
    [InlineData(Writer.Contact)]
    [InlineData(Writer.Load)]
    public Task TheSameActionSucceeding_RemovesItsError(Writer writer) => RunAsync(writer, async h =>
    {
        await h.FailAsync(writer).ConfigureAwait(true);
        Assert.True(h.Vm.CustomerInfo.HasOmnichannelError);

        await h.SucceedAsync(writer).ConfigureAwait(true);

        Assert.False(h.Vm.CustomerInfo.HasOmnichannelError);
    });

    [Fact]
    public Task AnotherActionSucceeding_KeepsTheError() => RunAsync(Writer.Pin, async h =>
    {
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);

        await h.SucceedAsync(Writer.Unread).ConfigureAwait(true);
        await h.SucceedAsync(Writer.Assignment).ConfigureAwait(true);
        _ = h.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        await h.Vm.ConversationList.ToggleConversationPinCommand.ExecuteAsync(s_other).ConfigureAwait(true);

        Assert.True(h.Vm.CustomerInfo.HasOmnichannelError);
    });

    [Fact]
    public Task OpeningAnotherConversation_RemovesTheError_ReopeningTheSameOneDoesNot() => RunAsync(Writer.Pin, async h =>
    {
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        await h.Vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        Assert.True(h.Vm.CustomerInfo.HasOmnichannelError);

        await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

        Assert.False(h.Vm.CustomerInfo.HasOmnichannelError);
    });

    [Theory]
    [InlineData(Writer.TagSave, "OmnichannelErrorGeneric")]
    [InlineData(Writer.Contact, "OmnichannelErrorGeneric")]
    [InlineData(Writer.Assignment, "OmnichannelErrorAssignment")]
    [InlineData(Writer.Attachment, "ComposerAttachmentKindNotAccepted")]
    public Task AFailureThatArrivesInAnotherConversation_SaysSo(Writer writer, string key) => RunAsync(writer, async h =>
    {
        Task failing = h.FailLate(writer);
        await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

        await h.ReleaseAsync(failing).ConfigureAwait(true);
        h.Render();

        _ = Assert.Single(h.ShownInConversation(h.Loc.Format("OmnichannelErrorOtherConversationFormat", h.Loc.Get(key))));
        Assert.Empty(h.ShownInConversation(h.Loc.Get(key)));
        Assert.False(h.Vm.CustomerInfo.HasContactError);
    });

    [Fact]
    public Task ATagSaveThatFailsLate_IsNotBlamedOnAConversationWithASaveOfItsOwn() => RunAsync(Writer.TagSave, async h =>
    {
        Task failing = h.FailLate(Writer.TagSave);
        await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        _ = h.Session.SetOmnichannelRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        await h.Vm.Room.QuickLabels.Items[0].ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        await h.ReleaseAsync(failing).ConfigureAwait(true);

        Assert.Equal(
            h.Loc.Format("OmnichannelErrorOtherConversationFormat", h.Loc.Get("OmnichannelErrorGeneric")),
            h.Vm.CustomerInfo.OmnichannelErrorText);
    });

    [Fact]
    public Task OnACompactList_AFailedActionShowsThere() => RunAsync(Writer.Pin, async h =>
    {
        h.Vm.BackToConversationListCommand.Execute(null);
        h.Render();

        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        h.Render();

        TextBlock line = Assert.Single(Shown(h.Window, h.Loc.Get("OmnichannelErrorPin")));
        Assert.Contains(h.Find<ConversationListView>(), line.GetVisualAncestors());
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line));
        Assert.True(BoundsIn(line, h.Window).Right <= 390);
        h.Save("inbox-error-list-light");
        h.Window.RequestedThemeVariant = ThemeVariant.Dark;
        h.Render();
        h.Save("inbox-error-list-dark");

        Button dismiss = h.Find<ConversationListView>().GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "DismissListErrorButton");
        Assert.Equal(h.Loc.Get("CloseButton"), AutomationProperties.GetName(dismiss));
        dismiss.Command!.Execute(null);
        h.Render();
        Assert.Empty(Shown(h.Window, h.Loc.Get("OmnichannelErrorPin")));

        // Seen on the list, so another conversation ends it.
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        Assert.False(h.Vm.CustomerInfo.HasOmnichannelError);
    }, 390, 780);

    [Fact]
    public Task AnErrorNobodyCouldSee_SurvivesTheNextConversation() => RunAsync(Writer.Pin, async h =>
    {
        h.Vm.ToggleDetailsPaneCommand.Execute(null);
        h.Render();
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        h.Render();
        Assert.Empty(Shown(h.Window, h.Loc.Get("OmnichannelErrorPin")));

        await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        h.Vm.Navigation.IsMobileDetailsOpen = false;
        h.Render();

        _ = Assert.Single(h.ShownInConversation(h.Loc.Format("OmnichannelErrorOtherConversationFormat", h.Loc.Get("OmnichannelErrorPin"))));
    }, 390, 780);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ARefusedFileOfABatch_IsStillSaidAfterTheOthers(bool paste, bool refusedFirst)
    {
        PickedMediaFile refused = new() { FileName = "a.webp", ContentType = "image/webp", Data = new byte[16], ImageWidth = 4, ImageHeight = 4 };
        PickedMediaFile accepted = new() { FileName = "b.png", ContentType = "image/png", Data = new byte[16], ImageWidth = 4, ImageHeight = 4 };
        IReadOnlyList<PickedMediaFile> batch = refusedFirst ? [refused, accepted] : [accepted, refused];
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        IReadOnlyList<ConversationRoomItem> rooms =
        [
            new ConversationRoomItem { RoomId = ChannelVmFixture.Room, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer, ExternalChannel = ChannelKind.FacebookPage, Title = "Lan", LastSeq = 1, LastActivityAtUtc = s_now },
        ];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        InMemoryFilePickerService picker = new();
        foreach (PickedMediaFile file in batch)
        {
            picker.NextImages.Add(file);
        }

        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), picker, new FakeTimeProvider(s_now), clipboardMediaProvider: () => Task.FromResult(batch));
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            if (paste)
            {
                _ = await vm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true);
            }
            else
            {
                await vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            _ = Assert.Single(vm.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(vm.L.Get("ComposerAttachmentKindNotAccepted"), vm.CustomerInfo.OmnichannelErrorText);
        }
    }

    [Theory]
    [InlineData(1320, 840, 0)]
    [InlineData(390, 780, 1)]
    public Task OnACompactScreen_TheDetailsShowTheAssignmentErrorThemselves(int width, int height, int shown) => RunAsync(Writer.Assignment, async h =>
    {
        if (h.Vm.Navigation.IsCompactLayout)
        {
            h.Vm.ToggleDetailsPaneCommand.Execute(null);
            h.Render();
        }

        await h.FailAsync(Writer.Assignment).ConfigureAwait(true);
        h.Render();

        Assert.Equal(shown, Shown(h.Find<ConversationDetailsView>(), h.Loc.Get("OmnichannelErrorAssignment")).Length);
        if (shown > 0)
        {
            h.Save($"inbox-error-{width}-details");
        }
    }, width, height);

    [Theory]
    [InlineData(1320, 840)]
    [InlineData(390, 780)]
    public Task TheStrip_SitsBelowTheMessages_AndFitsTheWidth(int width, int height) => RunAsync(Writer.Pin, async h =>
    {
        ListBox list = h.Find<ConversationTimelineView>().GetVisualDescendants().OfType<ListBox>().Single(static l => l.Name == "TimelineListBox");
        ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);

        // At the newest message: it stays in view.
        double Below() => scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y;
        double below = Below();
        double viewport = scroll.Viewport.Height;
        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        h.Render();

        Assert.True(scroll.Viewport.Height < viewport);
        Assert.Equal(below, Below(), 1);
        TextBlock line = Assert.Single(h.ShownInConversation(h.Loc.Get("OmnichannelErrorPin")));
        Rect listBounds = BoundsIn(list, h.Window);
        Rect lineBounds = BoundsIn(line, h.Window);
        Assert.True(lineBounds.Top >= listBounds.Bottom);
        Assert.True(lineBounds.Left >= 0 && lineBounds.Right <= width);
        h.Save($"inbox-error-{width}-light");
        h.Window.RequestedThemeVariant = ThemeVariant.Dark;
        h.Render();
        h.Save($"inbox-error-{width}-dark");

        // Reading older messages: the list does not move.
        h.Vm.CustomerInfo.DismissOmnichannelErrorCommand.Execute(null);
        h.Render();
        scroll.Offset = new Vector(0, 40);
        h.Render();
        double offset = scroll.Offset.Y;

        await h.FailAsync(Writer.Pin).ConfigureAwait(true);
        h.Render();

        Assert.Equal(offset, scroll.Offset.Y, 1);
    }, width, height);

    private static Rect BoundsIn(Visual visual, Visual root)
        => new(visual.TranslatePoint(default, root)!.Value, visual.Bounds.Size);

    private static TextBlock[] Shown(Visual root, string text)
        => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text == text)];

    private static async Task RunAsync(Writer writer, Func<Harness, Task> test, int width = 1320, int height = 840)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                // Only Facebook refuses the file type used here, and only Zalo has pins and unread markers.
                Harness h = new(writer == Writer.Load, writer == Writer.Attachment ? ChannelKind.FacebookPage : ChannelKind.ZaloPersonal);
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), new FakeTimeProvider(s_now), startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(h.Session).ConfigureAwait(true);
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        await h.OpenAsync(window, view, shell.ActiveWorkspace!).ConfigureAwait(true);
                        await test(h).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Harness
    {
        private readonly TaskCompletionSource<OpStatus> _late = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private AppShellView _view = null!;

        public Harness(bool failingLoad, ChannelKind channel)
        {
            this.Session = ChannelVmFixture.CreateSession(
                OmnichannelPermissionSet.All,
                replies: [s_reply],
                labels: [new ConversationLabelItem { LabelId = s_tag, Name = "VIP", RoomIds = [] }]);
            IReadOnlyList<ConversationRoomItem> rooms = [Customer(ChannelVmFixture.Room, "Lan", channel), Customer(s_other, "Hoa", channel)];
            _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            IReadOnlyList<ChatMessageItem> messages =
            [
                .. Enumerable.Range(1, 40).Select(static i => new ChatMessageItem
                {
                    MessageId = Guid.CreateVersion7(),
                    RoomId = ChannelVmFixture.Room,
                    RoomSeq = i,
                    SenderId = ChannelSessionFixture.Me,
                    SenderName = "Tôi",
                    Body = "Xin chào",
                    CreatedAtUtc = s_now.AddMinutes(i - 60),
                }),
            ];
            _ = this.Session.LoadMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
            if (failingLoad)
            {
                _ = this.Session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Fault, [])));
            }
        }

        public IWorkspaceSession Session { get; }

        public LocalizationService Loc => this.Vm.L;

        public WorkspaceViewModel Vm { get; private set; } = null!;

        public Window Window { get; private set; } = null!;

        public async Task OpenAsync(Window window, AppShellView view, WorkspaceViewModel vm)
        {
            this.Window = window;
            _view = view;
            this.Vm = vm;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
            this.Render();
        }

        public T Find<T>()
            where T : Visual
            => _view.GetVisualDescendants().OfType<T>().First();

        public TextBlock[] ShownInConversation(string text) => Shown(this.Find<ConversationTimelineView>(), text);

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            Dispatcher.UIThread.RunJobs();
        }

        public void Save(string name)
        {
            using WriteableBitmap? frame = this.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("NX_UI_SHOTS") is { Length: > 0 } folder)
            {
                frame.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
            }
        }

        public void CloseEditors(bool keepError)
        {
            if (keepError)
            {
                // Cancelling an editor drops its error, so here the editor is only folded away.
                this.Vm.CustomerInfo.IsEditingCustomerInfo = false;
                this.Vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen = false;
            }
        }

        public Task FailAsync(Writer writer) => this.ActAsync(writer, OpStatus.Fault);

        public Task SucceedAsync(Writer writer) => this.ActAsync(writer, OpStatus.Ok);

        /// <summary>Starts an action whose failure arrives only when <see cref="ReleaseAsync"/> runs.</summary>
        public Task FailLate(Writer writer)
        {
            switch (writer)
            {
                case Writer.TagSave:
                    _ = this.Session.SetOmnichannelRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                        .Returns(_late.Task);
                    return this.Vm.Room.QuickLabels.Items[0].ToggleCommand.ExecuteAsync(null);
                case Writer.Contact:
                    _ = this.Session.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(_late.Task);
                    this.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
                    return this.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);
                case Writer.Assignment:
                    _ = this.Session.SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                        .Returns(this.LateAssigneesAsync());
                    return this.Vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null);
                case Writer.Attachment:
                case Writer.QuickReplySave:
                case Writer.QuickReplyDelete:
                case Writer.Pin:
                case Writer.Unread:
                case Writer.Load:
                default:
                    return this.AttachLateAsync(this.Vm.MessageComposer.Attachments.PrepareScreenshotAttachment());
            }
        }

        public async Task ReleaseAsync(Task failing)
        {
            _late.SetResult(OpStatus.Fault);
            await failing.ConfigureAwait(true);
        }

        private static ConversationRoomItem Customer(Guid roomId, string title, ChannelKind channel) => new()
        {
            RoomId = roomId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = channel,
            Title = title,
            ChannelContactId = ChannelVmFixture.Contact,
            LastSeq = 40,
            LastActivityAtUtc = s_now,
        };

        private static void Attach(Func<ChatAttachmentPreview, PickedMediaFile?, bool> attach, string contentType)
        {
            PickedMediaFile file = new() { FileName = "a", ContentType = contentType, Data = new byte[16], ImageWidth = 4, ImageHeight = 4 };
            _ = attach(ChatAttachmentPreview.Create(Guid.Empty, file.FileName, file.ContentType, file.Data.LongLength, file.Data, 4, 4), file);
        }

        private async Task AttachLateAsync(Func<ChatAttachmentPreview, PickedMediaFile?, bool> attach)
        {
            _ = await _late.Task.ConfigureAwait(true);
            Attach(attach, "image/webp");
        }

        private async Task<(OpStatus, IReadOnlyList<Guid>, string)> LateAssigneesAsync()
            => (await _late.Task.ConfigureAwait(true), [], string.Empty);

        private async Task ActAsync(Writer writer, OpStatus status)
        {
            switch (writer)
            {
                case Writer.Attachment:
                    Attach(this.Vm.MessageComposer.Attachments.PrepareScreenshotAttachment(), status == OpStatus.Ok ? "image/png" : "image/webp");
                    break;
                case Writer.QuickReplySave:
                    _ = this.Session.UpsertQuickReplyAsync(Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((status, [s_reply])));
                    this.Vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
                    this.Vm.MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput = "/gia";
                    this.Vm.MessageComposer.QuickReplyLibrary.QuickReplyTitleInput = "Giá";
                    this.Vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "Bảng giá";
                    if (status == OpStatus.Ok)
                    {
                        // Opening the editor already drops the old error; fail once more so that the save is what clears it.
                        _ = this.Session.UpsertQuickReplyAsync(Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                            .Returns(
                                Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Fault, [])),
                                Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((status, [s_reply])));
                        await this.Vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);
                    }

                    await this.Vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);
                    break;
                case Writer.QuickReplyDelete:
                    _ = this.Session.DeleteQuickReplyAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((status, [s_reply])));
                    await this.Vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries[0].DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);
                    break;
                case Writer.TagSave:
                    _ = this.Session.SetOmnichannelRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult(status));
                    await this.Vm.Room.QuickLabels.Items[0].ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
                    break;
                case Writer.Pin:
                    _ = this.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult(status));
                    await this.Vm.ConversationList.ToggleConversationPinCommand.ExecuteAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                    break;
                case Writer.Unread:
                    _ = this.Session.SetOmnichannelManualUnreadAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult(status));
                    await this.Vm.ConversationList.ToggleConversationUnreadCommand.ExecuteAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                    break;
                case Writer.Assignment:
                    _ = this.Session.SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((status, [], string.Empty)));
                    await this.Vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);
                    break;
                case Writer.Contact:
                    _ = this.Session.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult(status));
                    this.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
                    await this.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
                    break;
                case Writer.Load:
                default:
                    // The load ran while the workspace opened; a later one that works ends its error.
                    if (status == OpStatus.Ok)
                    {
                        _ = this.Session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
                            .Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [s_reply])));
                        await this.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
                    }

                    break;
            }
        }
    }
}
