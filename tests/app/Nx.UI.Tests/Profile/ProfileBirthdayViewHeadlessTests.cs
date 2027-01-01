// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Profile;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

[Collection("Headless")]
public sealed class ProfileBirthdayViewHeadlessTests
{
    [Fact]
    public async Task TheBirthdayBoxes_ShowChooseAndRemoveTheDate_AndTheFormSaysWhatIsWrong()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                ProfileServer server = new();
                ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);
                ProfileDialogView view = new() { DataContext = vm };
                Window window = new() { Width = 600, Height = 800, Content = view, Styles = { new FluentTheme() } };
                window.Show();
                try
                {
                    vm.BeginEditCommand.Execute(null);
                    window.UpdateLayout();
                    List<ComboBox> boxes = [.. view.GetVisualDescendants().OfType<ComboBox>()];
                    Assert.Equal(3, boxes.Count);
                    Assert.All(boxes, box => Assert.Null(box.SelectedItem));

                    boxes[0].SelectedItem = 31;
                    boxes[1].SelectedItem = 4;
                    boxes[2].SelectedItem = 1948;
                    Assert.Equal((31, 4, 1948), (vm.Form.SelectedBirthDay, vm.Form.SelectedBirthMonth, vm.Form.SelectedBirthYear));

                    await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);
                    window.UpdateLayout();
                    TextBlock notice = view.FindControl<TextBlock>("EditNotice")!;
                    Assert.True(notice.IsEffectivelyVisible);
                    Assert.Equal(vm.L.ProfileBirthdayInvalid, notice.Text);

                    Button remove = view.FindControl<Button>("RemoveBirthdayButton")!;
                    remove.Command!.Execute(null);
                    Assert.All(boxes, box => Assert.Null(box.SelectedItem));
                    Assert.Null(vm.Form.SelectedBirthYear);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
