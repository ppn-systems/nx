// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// CI runs test projects at once, some of them in parts, with <c>scripts/test-in-parts.py</c>. A test must not fall
/// between two parts, and no failure may be lost among the processes. The script runs here over a stand-in for
/// <c>dotnet</c> that holds a list of tests and applies the filter it is given. The script's runs need a Linux shard.
/// </summary>
public sealed partial class CiTestPartsTests : IDisposable
{
    private const string Ui = "tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj";
    private const string Script = "scripts/test-in-parts.py";

    // Lists the tests of $STUB_TESTS/<project name> or runs those the filter takes, as `dotnet test` prints it.
    private const string StandIn = """
        #!/usr/bin/env python3
        import os, sys
        args = sys.argv[1:]
        name = os.path.basename(args[1])[:-len(".csproj")]
        with open(os.path.join(os.environ["STUB_TESTS"], name), encoding="utf-8") as file:
            tests = file.read().split()
        print("args " + name + " " + " ".join(args[2:]))
        if "--list-tests" in args:
            print("The following Tests are available:")
            for test in tests:
                print("    " + test)
            sys.exit(0)

        def holds(term, test):
            if term.startswith("Category"):
                return True
            field, _, value = term.partition("~")
            return (value in test) != field.endswith("!")

        if "--filter" in args:
            text = args[args.index("--filter") + 1]
            if "|" in text:
                tests = [t for t in tests if any(holds(term, t) for term in text.split("|"))]
            else:
                tests = [t for t in tests if all(holds(term, t) for term in text.split("&"))]
        if name == os.environ.get("STUB_HANGS"):
            import subprocess, time
            child = subprocess.Popen(["sleep", "600"])
            with open(os.path.join(os.environ["STUB_TESTS"], "child"), "w", encoding="utf-8") as file:
                file.write(str(child.pid))
            print("written before the hang", flush=True)
            time.sleep(600)
        if name == os.environ.get("STUB_SILENT"):
            sys.exit(0)
        failed = name == os.environ.get("STUB_FAILS")
        print(("Failed!" if failed else "Passed!") + "  - Failed:     0, Passed:     0, Skipped:     0, Total: " + str(len(tests)) + ", Duration: 1 s")
        sys.exit(1 if failed else 0)
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("nx-parts-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task EveryNamespaceOfTheClientTestsIsInExactlyOnePart()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        (int exit, string output) = await this.RunAsync(Path.Combine(RepositoryLayout.Root, Script), ["--print-filters", Ui]).ConfigureAwait(true);
        string[] parts = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(0, exit);
        Assert.True(parts.Length > 1, "The client tests must run in parts.");

        // With one that no file holds yet: it has to be taken without a change to the script.
        List<string> namespaces = [.. ClientTestNamespaces(), "Nx.UI.Tests.AddedLater", "Nx.UI.Tests"];
        Assert.All(namespaces, name => Assert.Equal((name, 1), (name, parts.Count(part => Takes(part, $"{name}.SomeTests.Case")))));
    }

    [Fact]
    public async Task ThePartsTogetherRunEveryTestOnce()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", ClientTests());

        (int exit, string output) = await this.RunAsync(Path.Combine(RepositoryLayout.Root, Script), [Ui]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        Assert.Contains($"\n{Ui}: {ClientTests().Length} tests\n", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("return taken + [rest]", "return taken + [rest + \"&FullyQualifiedName!~Nx.UI.Tests.Composer.\"]")]
    [InlineData("return taken + [rest]", "return taken")]
    [InlineData("return taken + [rest]", "return taken + [rest, rest]")]
    public async Task APartNarrowedDroppedOrRunTwiceFailsTheStep(string from, string to)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", ClientTests());
        string source = await File.ReadAllTextAsync(Path.Combine(RepositoryLayout.Root, Script)).ConfigureAwait(true);
        Assert.Contains(from, source, StringComparison.Ordinal);
        string broken = Path.Combine(_folder, "broken.py");
        await File.WriteAllTextAsync(broken, source.Replace(from, to, StringComparison.Ordinal)).ConfigureAwait(true);

        (int exit, string output) = await this.RunAsync(broken, [Ui]).ConfigureAwait(true);

        Assert.Equal(1, exit);
        Assert.Contains($"::error::{Ui}: the parts ran ", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("STUB_FAILS", "tests/B.csproj: dotnet test ended with 1")]
    [InlineData("STUB_SILENT", "tests/B.csproj: no test ran")]
    public async Task OneProjectThatFailsOrReportsNothingFailsTheStepAndIsNamed(string how, string message)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("A", ["A.One"]);
        this.Tests("B", ["B.One"]);
        this.Tests("C", ["C.One"]);

        (int exit, string output) = await this.RunAsync(
            Path.Combine(RepositoryLayout.Root, Script),
            ["tests/A.csproj", "tests/B.csproj", "tests/C.csproj"],
            (how, "B")).ConfigureAwait(true);

        Assert.Equal(1, exit);
        Assert.Contains($"::error::{message}", output, StringComparison.Ordinal);
        Assert.DoesNotContain("::error::tests/A.csproj", output, StringComparison.Ordinal);
        // Every log is printed, also after the one that failed.
        Assert.All(["A", "B", "C"], name => Assert.Contains($"\nargs {name} ", output, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AProcessThatHangsIsKilledWithItsChildrenNamedAndShown()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("A", ["A.One"]);
        this.Tests("B", ["B.One"]);
        this.Tests("C", ["C.One"]);
        string source = await File.ReadAllTextAsync(Path.Combine(RepositoryLayout.Root, Script)).ConfigureAwait(true);
        Assert.Matches(Timeout(), source);
        string impatient = Path.Combine(_folder, "impatient.py");
        await File.WriteAllTextAsync(impatient, Timeout().Replace(source, "TIMEOUT_SECONDS = 10")).ConfigureAwait(true);

        (int exit, string output) = await this.RunAsync(
            impatient,
            ["tests/A.csproj", "tests/B.csproj", "tests/C.csproj"],
            ("STUB_HANGS", "B")).ConfigureAwait(true);

        Assert.True(exit == 1, output);
        Assert.Contains("\nwritten before the hang\n", output, StringComparison.Ordinal);
        Assert.Contains("::error::tests/B.csproj: still running after 10 s, killed with its children\n", output, StringComparison.Ordinal);
        Assert.Contains("\nargs C ", output, StringComparison.Ordinal);
        string child = await File.ReadAllTextAsync(Path.Combine(_folder, "child")).ConfigureAwait(true);
        Assert.True(await EndedAsync(child).ConfigureAwait(true), $"The child {child} of the killed process still runs.");
    }

    [Fact]
    public void AProcessIsGivenUpBeforeTheJobThatRunsIt()
    {
        string workflow = File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", "ci.yml")).ReplaceLineEndings("\n");
        Match timeout = Timeout().Match(File.ReadAllText(Path.Combine(RepositoryLayout.Root, Script)).ReplaceLineEndings("\n"));
        int[] jobs =
        [
            .. JobStart().Split(workflow)
                .Where(static job => job.Contains($" {Script} ", StringComparison.Ordinal))
                .Select(static job => int.Parse(JobTimeout().Match(job).Groups["minutes"].Value, CultureInfo.InvariantCulture)),
        ];

        Assert.True(timeout.Success);
        Assert.NotEmpty(jobs);
        // Five minutes are left for the steps before the tests.
        int seconds = int.Parse(timeout.Groups["seconds"].Value, CultureInfo.InvariantCulture);
        Assert.All(jobs, minutes => Assert.InRange(seconds, 1, (minutes - 5) * 60));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOnlyFilterOfAWholeProjectLeavesOutTheIntegrationTests(bool without)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("A", ["A.One"]);

        (int exit, string output) = await this.RunAsync(
            Path.Combine(RepositoryLayout.Root, Script),
            without ? ["--without-integration", "tests/A.csproj"] : ["tests/A.csproj"]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        string arguments = Assert.Single(output.Split('\n'), static line => line.StartsWith("args A ", StringComparison.Ordinal));
        Assert.StartsWith("args A -c Release --no-build ", arguments, StringComparison.Ordinal);
        Assert.Contains("--blame-hang-timeout 5m", arguments, StringComparison.Ordinal);
        Assert.Equal(without, arguments.EndsWith(" --filter Category!=Integration", StringComparison.Ordinal));
        Assert.Equal(without, arguments.Contains("--filter", StringComparison.Ordinal));
    }

    /// <summary>The case runner at the end of the deploy script tests, over cases that stand in for the real ones.</summary>
    [Theory]
    [InlineData("case_b() { echo 'ok b'; }", 0, "all deploy script cases passed")]
    [InlineData("case_b() { echo 'FAIL b: broken'; }", 1, "FAIL in case_b")]
    [InlineData("case_b() { exit 3; }", 1, "FAIL case_b: did not end normally")]
    [InlineData("case_b() { echo 'ok b'; exit 3; }", 1, "FAIL case_b: did not end normally")]
    [InlineData("case_b() { echo 'ok b'; exit 0; }", 1, "FAIL case_b: did not end normally")]
    [InlineData("case_b() { echo 'ok b'; echo \"$never_set\"; }", 1, "FAIL case_b: did not end normally")]
    [InlineData("case_b() { echo 'ok b'; return 1; }", 1, "FAIL case_b: did not end normally")]
    [InlineData("case_b() { :; }", 1, "FAIL case_b: ended without a verdict")]
    public async Task TheDeployTestsRunEveryCaseAndNameTheOneThatFails(string second, int expected, string message)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string script = (await File.ReadAllTextAsync(Path.Combine(RepositoryLayout.Root, "deploy", "remote-deploy.test.sh")).ConfigureAwait(true))
            .ReplaceLineEndings("\n");
        int runner = script.IndexOf("\n# The cases run several at once", StringComparison.Ordinal);
        Assert.True(runner > 0, "The case runner was not found.");
        string fakes = $"set -uo pipefail\nROOT='{_folder}'\nfailures=0\nfail() {{ echo \"FAIL $1: $2\"; failures=$((failures + 1)); }}\n"
            + $"case_a() {{ sleep 0.2; echo 'ok a'; }}\n{second}\ncase_c() {{ echo 'ok c'; }}\n";

        ProcessStartInfo start = new("bash");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(fakes + script[runner..]);
        (int exit, string output) = await CaptureAsync(start).ConfigureAwait(true);

        Assert.True(exit == expected, output);
        Assert.Contains(message, output, StringComparison.Ordinal);
        // In the order of the names, whichever case ended first.
        Assert.True(output.IndexOf("ok a\n", StringComparison.Ordinal) < output.IndexOf("ok c\n", StringComparison.Ordinal), output);
    }

    private static string[] ClientTestNamespaces()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "tests", "app", "Nx.UI.Tests");
        string[] names =
        [
            .. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
                .SelectMany(static file => Namespace().Matches(File.ReadAllText(file)).Select(static m => m.Groups["name"].Value))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
        Assert.NotEmpty(names);
        return names;
    }

    // Two of each namespace, so that a part which takes one of them by its class alone would be seen.
    private static string[] ClientTests()
        => [.. ClientTestNamespaces().Append("Nx.UI.Tests.AddedLater").SelectMany(static name => new[] { $"{name}.ATests.One", $"{name}.BTests.Two" })];

    // The two forms the script writes: `a~x|a~y` and `a!~x&a!~y`.
    private static bool Takes(string filter, string test)
    {
        bool any = filter.Contains('|', StringComparison.Ordinal) || !filter.Contains("!~", StringComparison.Ordinal);
        IEnumerable<bool> terms = filter.Split(any ? '|' : '&').Select(term =>
        {
            string[] sides = term.Split('~');
            Assert.StartsWith("FullyQualifiedName", sides[0], StringComparison.Ordinal);
            return test.Contains(sides[1], StringComparison.Ordinal) != sides[0].EndsWith('!');
        });
        return any ? terms.Any(static t => t) : terms.All(static t => t);
    }

    private static async Task<(int Exit, string Output)> CaptureAsync(ProcessStartInfo start)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        return (process.ExitCode, await output.ConfigureAwait(false) + await error.ConfigureAwait(false));
    }

    // A killed process can stay a moment as a zombie until its new parent takes it.
    private static async Task<bool> EndedAsync(string pid)
    {
        string status = $"/proc/{pid}/stat";
        for (int i = 0; i < 100; i++)
        {
            if (!File.Exists(status) || (await File.ReadAllTextAsync(status).ConfigureAwait(false)).Contains(") Z ", StringComparison.Ordinal))
            {
                return true;
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        return false;
    }

    private void Tests(string project, IEnumerable<string> tests)
        => File.WriteAllLines(Path.Combine(_folder, project), tests);

    private async Task<(int Exit, string Output)> RunAsync(string script, string[] arguments, (string Name, string Value)? variable = null)
    {
        string dotnet = Path.Combine(_folder, "dotnet");
        await File.WriteAllTextAsync(dotnet, StandIn.ReplaceLineEndings("\n") + "\n").ConfigureAwait(false);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ProcessStartInfo start = new("python3") { WorkingDirectory = _folder };
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add(script);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["PATH"] = _folder + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        start.Environment["STUB_TESTS"] = _folder;
        if (variable is { } set)
        {
            start.Environment[set.Name] = set.Value;
        }

        return await CaptureAsync(start).ConfigureAwait(false);
    }

    [GeneratedRegex(@"^TIMEOUT_SECONDS = (?<seconds>\d+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Timeout();

    [GeneratedRegex(@"^  (?=[a-z0-9-]+:$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobStart();

    [GeneratedRegex(@"^    timeout-minutes: (?<minutes>\d+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobTimeout();

    [GeneratedRegex(@"^namespace (?<name>Nx\.UI\.Tests[\w.]*);", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Namespace();
}
