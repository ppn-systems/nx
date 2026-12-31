// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;

namespace Nx.UI.Tests.Fixtures.Scenes;

/// <summary>Messages with attachments for the shared-media tests, and the details pane over a room of the fake.</summary>
internal static class SharedMediaSamples
{
    public static readonly Guid RoomId = Guid.Parse("01930000-0000-7000-8000-00000000f0ff");
    public static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-000000001001");

    public static ChatMessageItem Msg(int seq, string body = "", ChatAttachmentPreview? att = null, bool recalled = false)
        => new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = RoomId,
            RoomSeq = seq,
            SenderId = Guid.NewGuid(),
            SenderName = "Lan",
            Body = body,
            Attachment = att,
            IsRecalled = recalled,
            CreatedAtUtc = Now.AddMinutes(-seq),
        };

    public static ChatAttachmentPreview Att(string name, bool image, string contentType = "")
        => new()
        {
            ObjectId = Guid.NewGuid(),
            FileName = name,
            FileSizeLabel = "1 KB",
            PreviewTitle = name,
            PreviewSummary = string.Empty,
            IsImage = image,
            ContentType = contentType,
        };

    /// <summary>Runs <paramref name="body"/> over the details pane of the seeded room, in a window 1200 high.</summary>
    public static async Task RunDetailsAsync(Func<WorkspaceViewModel, ConversationDetailsView, FakeTimeProvider, Task> body, FakeFilePickerService? picker = null)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                FakeWorkspaceSession fake = new(time);
                await using (fake.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(
                        fake,
                        new FakeSynchronousUIDispatcher(),
                        new LocalizationService(),
                        picker ?? new FakeFilePickerService(),
                        time,
                        clipboardTextWriter: _ => Task.CompletedTask,
                        clipboardImageWriter: _ => Task.CompletedTask);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
                        ConversationDetailsView view = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
                        Window window = HeadlessWindows.Track(new Window { Width = DetailsPaneWidths.Panel, Height = 1200, Content = view });
                        window.Show();
                        try
                        {
                            HeadlessPump.Run();
                            await body(vm, view, time).ConfigureAwait(true);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
