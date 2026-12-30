// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Shell.Platform;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Showcase;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Several pipelines over the showcase customers, and their pictures for a pull request.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace view model disposes the showcase session.")]
public sealed class CustomerPipelinePictureTests
{
    [Theory]
    [InlineData("desktop1440", 1440, 900, false)]
    [InlineData("phone390", 390, 800, true)]
    public async Task EveryScreen_OfSeveralPipelines_IsShown(string device, int width, int height, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(new ShowcaseWorkspaceSession(time), new UIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                vm.Navigation.IsCompactLayout = compact;
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
                CustomerListViewModel customers = vm.Customers;
                customers.ShowBoardCommand.Execute(null);
                CustomerSectionView section = new() { DataContext = vm };
                Window window = new() { Width = width, Height = height, Content = section };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.True(customers.Chooser.IsVisible);
                    Assert.Equal(4, customers.Chooser.Choices.Count);
                    Assert.Equal(2, customers.BoardColumns.OfType<CustomerClosedColumnViewModel>().Count());
                    ViewPictures.Save(window, $"{device}-board");

                    CustomerRowViewModel row = customers.Columns.SelectMany(static c => c.Rows).First();
                    customers.CloseCardCommand.Execute(new CustomerClose(row, DealOutcome.Won));
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(customers.Closing.IsWinning);
                    ViewPictures.Save(window, $"{device}-close-won");
                    customers.Closing.CancelCommand.Execute(null);

                    customers.CloseCardCommand.Execute(new CustomerClose(row, DealOutcome.Lost));
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(5, customers.Closing.Reasons.Count);
                    ViewPictures.Save(window, $"{device}-close-lost");
                    customers.Closing.CancelCommand.Execute(null);

                    customers.Pipelines.OpenCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.NotEmpty(customers.Pipelines.Items);
                    ViewPictures.Save(window, $"{device}-my-pipelines");
                    customers.Pipelines.EditCommand.Execute(customers.Pipelines.Items[0]);
                    Dispatcher.UIThread.RunJobs();
                    ViewPictures.Save(window, $"{device}-my-pipeline");
                    customers.Pipelines.Close();

                    customers.OpenCommand.Execute(row);
                    for (int i = 0; i < 20; i++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        await Task.Delay(10).ConfigureAwait(true);
                    }

                    Assert.True(vm.CustomerCare.HasOpenDeal);
                    Assert.NotEmpty(vm.CustomerCare.PipelineName);
                    ViewPictures.Save(window, $"{device}-care-card");

                    CustomerCareLineView line = new() { DataContext = vm };
                    window.Content = line;
                    window.Height = 80;
                    Dispatcher.UIThread.RunJobs();
                    ViewPictures.Save(window, $"{device}-care-line");
                    window.Height = height;
                    window.Content = section;
                    customers.Record.CloseCommand.Execute(null);

                    customers.ShowListCommand.Execute(null);
                    customers.ChoosePipelineCommand.Execute(customers.Chooser.Choices.Single(static c => c.PipelineId == Guid.Empty));
                    Dispatcher.UIThread.RunJobs();
                    ViewPictures.Save(window, $"{device}-list-all");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);
}
