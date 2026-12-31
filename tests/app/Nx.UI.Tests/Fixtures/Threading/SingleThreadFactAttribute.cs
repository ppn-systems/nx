// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Nx.UI.Tests.Fixtures.Threading;

/// <summary>
/// A test that runs on one thread from its constructor to its disposal, so that what continues after an await never
/// runs beside the test or beside another continuation, as on the UI thread of the app.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer("Nx.UI.Tests.Fixtures.Threading.SingleThreadFactDiscoverer", "Nx.UI.Tests")]
public sealed class SingleThreadFactAttribute : FactAttribute;

/// <summary>A theory whose cases run as a <see cref="SingleThreadFactAttribute"/> test does.</summary>
[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer("Nx.UI.Tests.Fixtures.Threading.SingleThreadTheoryDiscoverer", "Nx.UI.Tests")]
public sealed class SingleThreadTheoryAttribute : TheoryAttribute;

/// <summary>Finds the tests marked with <see cref="SingleThreadFactAttribute"/>.</summary>
public sealed class SingleThreadFactDiscoverer(IMessageSink diagnosticMessageSink) : FactDiscoverer(diagnosticMessageSink)
{
    protected override IXunitTestCase CreateTestCase(ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo factAttribute)
        => new SingleThreadTestCase(this.DiagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(), discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod);
}

/// <summary>Finds the theories marked with <see cref="SingleThreadTheoryAttribute"/>.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "xunit owns the test cases it discovers.")]
public sealed class SingleThreadTheoryDiscoverer(IMessageSink diagnosticMessageSink) : TheoryDiscoverer(diagnosticMessageSink)
{
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo theoryAttribute, object[] dataRow)
        => [new SingleThreadTestCase(this.DiagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(), discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod, dataRow)];

    // Data that cannot be listed at discovery would run on the shared threads: fail loudly instead.
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForTheory(ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo theoryAttribute)
        => [new ExecutionErrorTestCase(this.DiagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(), discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod, "[SingleThreadTheory] needs data that can be listed at discovery.")];
}

/// <summary>Runs one test case on a thread of its own.</summary>
public sealed class SingleThreadTestCase : XunitTestCase
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete("Called by the deserializer only.")]
    public SingleThreadTestCase()
    {
    }

    public SingleThreadTestCase(
        IMessageSink diagnosticMessageSink,
        TestMethodDisplay defaultMethodDisplay,
        TestMethodDisplayOptions defaultMethodDisplayOptions,
        ITestMethod testMethod,
        object[]? testMethodArguments = null)
        : base(diagnosticMessageSink, defaultMethodDisplay, defaultMethodDisplayOptions, testMethod, testMethodArguments)
    {
    }

    public override async Task<RunSummary> RunAsync(
        IMessageSink diagnosticMessageSink,
        IMessageBus messageBus,
        object[] constructorArguments,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource)
    {
        using SingleThreadContext context = new();
        return await context
            .RunAsync(() => this.RunHereAsync(diagnosticMessageSink, messageBus, constructorArguments, aggregator, cancellationTokenSource))
            .ConfigureAwait(false);
    }

    private Task<RunSummary> RunHereAsync(
        IMessageSink diagnosticMessageSink,
        IMessageBus messageBus,
        object[] constructorArguments,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource)
        => base.RunAsync(diagnosticMessageSink, messageBus, constructorArguments, aggregator, cancellationTokenSource);
}
