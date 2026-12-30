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
/// between two parts, no two processes may write to one place, and no failure may be lost among them. The script runs
/// here over a stand-in for <c>dotnet</c> that holds a list of tests, lists and filters them and writes .trx files.
/// The script's runs need a Linux shard.
/// </summary>
public sealed partial class CiTestPartsTests : IDisposable
{
    private const string Ui = "tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj";
    private const string Script = "scripts/test-in-parts.py";

    // Stands in for `dotnet vstest --ListFullyQualifiedTests` and `dotnet test`: the test methods of a project are the
    // lines of $STUB_TESTS/<project name>; a method with "Integration" in its name is an integration test. A run takes
    // the methods its filter names, writes them to its .trx file and prints its arguments and folders.
    private const string StandIn = """
        #!/usr/bin/env python3
        import os, sys, time
        args = sys.argv[1:]
        root = os.environ["STUB_TESTS"]
        listing = args[0] == "vstest"
        name = os.path.basename(args[1]).rsplit(".", 1)[0]
        with open(os.path.join(root, name), encoding="utf-8") as file:
            tests = file.read().split()

        def value(prefix):
            return next((a[len(prefix):] for a in args if a.startswith(prefix)), None)

        if listing:
            if args[1] != os.path.join("artifacts", "bin", name, "release", name + ".dll"):
                sys.exit("not the built assembly: " + args[1])
            if value("--TestCaseFilter:") == "Category!=Integration":
                tests = [t for t in tests if "Integration" not in t]
            with open(value("--ListTestsTargetPath:"), "w", encoding="utf-8") as file:
                file.write("".join(t + "\n" for t in tests))
            sys.exit(0)

        def option(flag):
            return args[args.index(flag) + 1] if flag in args else None

        with open(os.path.join(root, "started"), "a", encoding="utf-8") as file:
            file.write(name + "\n")
        started = time.monotonic()
        print("args " + name + " " + " ".join(args[2:]))
        folders = [os.environ.get(n, "") for n in ("TMPDIR", "NALIX_BASE_PATH", "XDG_DATA_HOME")]
        if all(os.path.isdir(f) for f in folders) and os.environ.get("TMP") == folders[0] and os.environ.get("TEMP") == folders[0]:
            print("folders " + " ".join(folders))

        text = option("--filter")
        if text:
            if text.endswith("Category!=Integration"):
                tests = [t for t in tests if "Integration" not in t]
                text = text[:-len("Category!=Integration")].rstrip("&")
            if text:
                named = [term.partition("~") for term in text.strip("()").split("|")]
                if any(field != "FullyQualifiedName" for field, _, _ in named):
                    sys.exit("unknown filter: " + text)
                tests = [t for t in tests if any(part in t for _, _, part in named)]

        if name == os.environ.get("STUB_HANGS"):
            import subprocess
            child = subprocess.Popen(["sleep", "600"])
            with open(os.path.join(root, "child"), "w", encoding="utf-8") as file:
                file.write(str(child.pid))
            print("written before the hang", flush=True)
            time.sleep(600)
        if name == os.environ.get("STUB_SILENT"):
            sys.exit(0)

        results = [t for t in tests if t != os.environ.get("STUB_OMITS")]
        if os.environ.get("STUB_REPEATS"):
            results.append(os.environ["STUB_REPEATS"])
        logger = option("--logger")
        if logger:
            units, outcomes = "", ""
            for number, test in enumerate(results):
                owner, _, method = test.rpartition(".")
                units += f'<UnitTest id="{number}" storage="/x/{name.lower()}.dll"><TestMethod className="{owner}" name="{method}"/></UnitTest>'
                outcomes += f'<UnitTestResult testId="{number}" startTime="2030-01-01T00:00:00+00:00" endTime="2030-01-01T00:00:01+00:00"/>'
            with open(os.path.join(option("--results-directory"), logger.partition("LogFileName=")[2]), "w", encoding="utf-8") as file:
                file.write('<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                           f"<Results>{outcomes}</Results><TestDefinitions>{units}</TestDefinitions></TestRun>")

        time.sleep(float(os.environ.get("STUB_SECONDS", "0")))
        with open(os.path.join(root, "spans"), "a", encoding="utf-8") as file:
            file.write(f"{started} {time.monotonic()} {name}\n")
        failed = name == os.environ.get("STUB_FAILS")
        print(("Failed!" if failed else "Passed!") + "  - Failed:     0, Passed:     0, Skipped:     0, Total: " + str(len(tests)) + ", Duration: 1 s")
        sys.exit(1 if failed else 0)
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("nx-parts-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task EveryClassRunsInOnePartOnly_AlsoOneTheTableDoesNotKnow_AndTheSameInputGivesTheSamePlan()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string[] tests = [.. ClientTests(), "Nx.UI.Tests.AddedLater.NewTests.One"];
        this.Tests("Nx.UI.Tests", tests);
        string known = Table(Ui, ClientClasses().Select(static (name, index) => (name, (double)(index + 1))));
        string stale = Table(Ui, ClientClasses().Select(static (name, index) => (name, (double)(index + 1))).Append(("Nx.UI.Tests.Gone.DeletedTests", 500d)));

        (int exit, string output) = await this.RunAsync(await this.CopyAsync(known).ConfigureAwait(true), [Ui]).ConfigureAwait(true);
        (_, string again) = await this.RunAsync(await this.CopyAsync(known).ConfigureAwait(true), [Ui]).ConfigureAwait(true);
        (_, string withStale) = await this.RunAsync(await this.CopyAsync(stale).ConfigureAwait(true), [Ui]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        Assert.Contains($"\n{Ui}: {tests.Length} tests\n", output, StringComparison.Ordinal);
        string[] filters = Filters(output);
        Assert.Equal(4, filters.Length);
        Assert.All(
            tests.Select(static test => test[..test.LastIndexOf('.')]).Distinct(StringComparer.Ordinal),
            name => Assert.Equal((name, 1), (name, filters.Count(filter => filter.Contains($"~{name}.", StringComparison.Ordinal)))));
        Assert.Equal(filters, Filters(again));
        Assert.Equal(filters, Filters(withStale));
        Assert.DoesNotContain("DeletedTests", withStale, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHeaviestClassesGoFirst_EachToTheLightestPart()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // By name the heavy ones would share a part; by weight each gets one, and the light ones fill up the fourth.
        (string Name, double Seconds)[] classes = [("T.A", 1), ("T.B", 100), ("T.C", 1), ("T.D", 90), ("T.E", 1), ("T.F", 80)];
        this.Tests("Nx.UI.Tests", classes.Select(static c => c.Name + ".One"));

        (int exit, string output) = await this.RunAsync(await this.CopyAsync(Table(Ui, classes)).ConfigureAwait(true), [Ui]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        Assert.Equal(
            ["FullyQualifiedName~T.A.|FullyQualifiedName~T.C.|FullyQualifiedName~T.E.", "FullyQualifiedName~T.B.", "FullyQualifiedName~T.D.", "FullyQualifiedName~T.F."],
            Filters(output).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TheClassesOfSerialCollectionsAreSharedOutFirst()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // By weight alone the two parts that are empty after E would take a second one of the serial four.
        this.Tests("Nx.UI.Tests", ["T.A.One", "T.B.One", "T.C.One", "T.D.One", "T.E.One", "T.F.One"]);
        string table = $"{{\"{Ui}\": {{\"T.A\": {{\"seconds\": 10, \"serial\": true}}, \"T.B\": {{\"seconds\": 10, \"serial\": true}}, "
            + "\"T.C\": {\"seconds\": 10, \"serial\": true}, \"T.D\": {\"seconds\": 10, \"serial\": true}, \"T.E\": 100, \"T.F\": 1}}";

        (int exit, string output) = await this.RunAsync(await this.CopyAsync(table).ConfigureAwait(true), [Ui]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        Assert.Equal(
            ["FullyQualifiedName~T.A.|FullyQualifiedName~T.E.", "FullyQualifiedName~T.B.|FullyQualifiedName~T.F.", "FullyQualifiedName~T.C.", "FullyQualifiedName~T.D."],
            Filters(output).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("parts[lightest].append(name)", "parts[lightest].extend([name] if not name.endswith(\"ATests\") else [])", "is in 0 parts")]
    [InlineData("parts[lightest].append(name)", "parts[lightest].append(name); parts[(lightest + 1) % count].append(name)", "is in 2 parts")]
    public async Task APlanThatDropsAClassOrRunsItTwiceFailsBeforeATestRuns(string from, string to, string message)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", ClientTests());

        (int exit, string output) = await this.RunAsync(await this.CopyAsync(null, (from, to)).ConfigureAwait(true), [Ui]).ConfigureAwait(true);

        Assert.True(exit == 1, output);
        Assert.Contains($"::error::{Ui}: the class Nx.UI.Tests.Rooms.ATests {message}\n", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_folder, "started")), output);
    }

    [Theory]
    [InlineData("STUB_OMITS", "no result in their part")]
    [InlineData("STUB_REPEATS", "a result in another part")]
    public async Task AMethodWithoutAResultInItsPartAloneFailsTheStepAndIsNamed(string how, string message)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", ClientTests());

        (int exit, string output) = await this.RunAsync(Path.Combine(RepositoryLayout.Root, Script), [Ui], (how, "Nx.UI.Tests.Shell.BTests.Two")).ConfigureAwait(true);

        Assert.True(exit == 1, output);
        Assert.Contains($"::error::{Ui}: 1 test methods have {message}: Nx.UI.Tests.Shell.BTests.Two\n", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Nx.UI.Tests.Shell.ATests.One")]
    public async Task AListThatIsEmptyFailsBeforeATestRuns(string only)
    {
        ArgumentNullException.ThrowIfNull(only);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", only.Length == 0 ? [] : [only]);
        this.Tests("A", ["A.One"]);

        (int exit, string output) = await this.RunAsync(Path.Combine(RepositoryLayout.Root, Script), ["tests/A.csproj", Ui]).ConfigureAwait(true);

        // With one class there is one part: the empty ones are not started.
        if (only.Length == 0)
        {
            Assert.True(exit == 1, output);
            Assert.Contains($"::error::{Ui}: the tests could not be listed\n", output, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(_folder, "started")), output);
        }
        else
        {
            Assert.True(exit == 0, output);
            _ = Assert.Single(Filters(output));
        }
    }

    [Fact]
    public async Task WithoutTheIntegrationTestsEveryPartCarriesThatFilter()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", [.. ClientTests(), "Nx.UI.Tests.Shell.NeedsIntegrationTests.One"]);

        (int exit, string output) = await this.RunAsync(Path.Combine(RepositoryLayout.Root, Script), ["--without-integration", Ui]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        Assert.Contains($"\n{Ui}: {ClientTests().Length} tests\n", output, StringComparison.Ordinal);
        string[] filters = Filters(output);
        Assert.Equal(4, filters.Length);
        Assert.All(filters, static filter =>
        {
            Assert.StartsWith("(FullyQualifiedName~", filter, StringComparison.Ordinal);
            Assert.EndsWith(")&Category!=Integration", filter, StringComparison.Ordinal);
        });
        Assert.DoesNotContain("NeedsIntegrationTests", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoTwoProcessesShareAFolder_AndOverOneServerTheyRunOneByOne(bool external)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.UI.Tests", ClientTests());
        this.Tests("A", ["A.One"]);
        (string, string)[] variables = [("STUB_SECONDS", "0.5"), ("NX_TEST_POSTGRES_ADMIN_CONNECTION", external ? "Host=db.test" : string.Empty)];

        (int exit, string output) = await this.RunAsync(Path.Combine(RepositoryLayout.Root, Script), [Ui, "tests/A.csproj"], variables).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        string[] folders = [.. output.Split('\n').Where(static line => line.StartsWith("folders ", StringComparison.Ordinal)).SelectMany(static line => line.Split(' ')[1..])];
        Assert.Equal(5 * 3, folders.Length);
        Assert.Equal(folders.Length, folders.Distinct(StringComparer.Ordinal).Count());
        if (external)
        {
            double[][] spans =
            [
                .. (await File.ReadAllLinesAsync(Path.Combine(_folder, "spans")).ConfigureAwait(true))
                    .Select(static line => line.Split(' ')[..2].Select(static time => double.Parse(time, CultureInfo.InvariantCulture)).ToArray())
                    .OrderBy(static span => span[0]),
            ];
            Assert.Equal(5, spans.Length);
            Assert.All(spans.Zip(spans.Skip(1)), static pair => Assert.True(pair.First[1] <= pair.Second[0], "Two processes overlap."));
        }
    }

    [Fact]
    public async Task OnWindowsTheHostTestsRunWholeAndOneProjectAfterAnother()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const string Host = "tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj";
        this.Tests("Nx.UI.Tests", ClientTests());
        this.Tests("Nx.Host.Tests", ["H.ATests.One", "H.BTests.One", "H.CTests.One"]);
        this.Tests("A", ["A.One"]);
        string windows = await this.CopyAsync(null, ("WINDOWS = os.name == \"nt\"", "WINDOWS = True")).ConfigureAwait(true);

        (int exit, string output) = await this.RunAsync(windows, [Ui, Host, "tests/A.csproj"], ("STUB_SECONDS", "0.5")).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        Assert.Contains($"\n{Host}: 3 tests\n", output, StringComparison.Ordinal);
        string host = Assert.Single(output.Split('\n'), static line => line.StartsWith("args Nx.Host.Tests ", StringComparison.Ordinal));
        Assert.DoesNotContain("--filter", host, StringComparison.Ordinal);
        Assert.Equal(4, Filters(output).Length);
        string[][] spans =
        [
            .. (await File.ReadAllLinesAsync(Path.Combine(_folder, "spans")).ConfigureAwait(true))
                .Select(static line => line.Split(' '))
                .OrderBy(static span => double.Parse(span[0], CultureInfo.InvariantCulture)),
        ];
        Assert.Equal(6, spans.Length);
        Assert.All(
            spans.SelectMany((first, index) => spans.Skip(index + 1).Select(second => (first, second))),
            static pair => Assert.True(
                pair.first[2] == pair.second[2]
                    || double.Parse(pair.first[1], CultureInfo.InvariantCulture) <= double.Parse(pair.second[0], CultureInfo.InvariantCulture),
                $"{pair.first[2]} and {pair.second[2]} run beside each other."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EightThreadsReachTheApplicationTestsAlone_AndOnlyWithTheirIntegrationTests(bool without)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        this.Tests("Nx.Application.Tests", ["A.One"]);
        this.Tests("Nx.Contracts.Tests", ["C.One"]);
        this.Tests("Nx.Host.Tests", ["H.One"]);
        string[] projects =
        [
            "tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj",
            "tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj",
            "tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj",
        ];

        (int exit, string output) = await this.RunAsync(
            Path.Combine(RepositoryLayout.Root, Script),
            without ? ["--without-integration", .. projects] : projects).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        string[] threaded = [.. output.Split('\n').Where(static line => line.Contains("MaxParallelThreads", StringComparison.Ordinal))];
        if (without)
        {
            Assert.Empty(threaded);
        }
        else
        {
            string line = Assert.Single(threaded);
            Assert.StartsWith("args Nx.Application.Tests ", line, StringComparison.Ordinal);
            Assert.EndsWith(" -- xUnit.MaxParallelThreads=8", line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheTableCountsSetUpTime_AndIsReadFromTrxFilesAndJobLogs()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // 4 s between start and end, of which `duration` names none: the set-up and tear-down of the test.
        await File.WriteAllTextAsync(
            Path.Combine(_folder, "run.trx"),
            """
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results><UnitTestResult testId="1" duration="00:00:00.0001000" startTime="2030-01-01T00:00:00.0000000+00:00" endTime="2030-01-01T00:00:04.0000000+00:00"/></Results>
              <TestDefinitions><UnitTest id="1" storage="/x/nx.host.tests.dll"><TestMethod className="H.SlowTests" name="One"/></UnitTest></TestDefinitions>
            </TestRun>
            """).ConfigureAwait(true);
        await File.WriteAllTextAsync(
            Path.Combine(_folder, "downloaded.log"),
            "2030-01-01T00:00:00.0000000Z [nx-class] Nx.Host.Tests 5.00 1 H.SlowTests\n"
            + "2030-01-01T00:00:00.0000000Z [nx-class] Nx.Application.Tests 9.00 1 A.WholeTests\n").ConfigureAwait(true);
        await File.WriteAllTextAsync(
            Path.Combine(_folder, "viewed.log"),
            "Test (server)\tRun tests\t\ufeff2030-01-01T00:00:00.0000000Z [nx-class] Nx.Host.Tests 3.00 1 H.SlowTests\n"
            + "Test (server)\tRun tests\t2030-01-01T00:00:00.0000000Z [nx-class] Nx.Host.Tests 2.00 1 H.FastTests\n").ConfigureAwait(true);
        string sources = Directory.CreateDirectory(Path.Combine(_folder, "tests", "server", "Nx.Host.Tests", "Deep")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(sources, "SlowTests.cs"),
            "namespace H;\n\n[Collection(\"One\")]\n[Trait(\"Category\", \"Integration\")]\npublic sealed class SlowTests\n{\n}\n").ConfigureAwait(true);
        string copy = await this.CopyAsync(null).ConfigureAwait(true);

        (int exit, string output) = await this.RunAsync(copy, ["--weigh", "run.trx", "downloaded.log", "viewed.log"]).ConfigureAwait(true);

        Assert.True(exit == 0, output);
        string table = await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(copy)!, "test-seconds.json")).ConfigureAwait(true);
        // The median of 4, 5 and 3, so the .trx file decides it; a project that runs whole has no line.
        Assert.Equal(
            "{\n \"tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj\": {\n  \"H.FastTests\": 2.0,\n  \"H.SlowTests\": {\"seconds\": 4.0, \"serial\": true}\n }\n}\n",
            table);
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

    private static string[] ClientClasses()
        =>
        [
            "Nx.UI.Tests.Rooms.ATests", "Nx.UI.Tests.Rooms.BTests", "Nx.UI.Tests.Shell.ATests", "Nx.UI.Tests.Shell.BTests",
            "Nx.UI.Tests.Timeline.ATests", "Nx.UI.Tests.Timeline.BTests", "Nx.UI.Tests.Workspace.ATests", "Nx.UI.Tests.Workspace.BTests",
        ];

    private static string[] ClientTests()
        => [.. ClientClasses().SelectMany(static name => new[] { $"{name}.One", $"{name}.Two" })];

    private static string Table(string project, IEnumerable<(string Name, double Seconds)> classes)
    {
        string lines = string.Join(",", classes.Select(static c => string.Create(CultureInfo.InvariantCulture, $"\"{c.Name}\": {c.Seconds}")));
        return $"{{\"{project}\": {{{lines}}}}}";
    }

    // The --filter of every process that ran.
    private static string[] Filters(string output)
        => [.. FilterArgument().Matches(output).Select(static m => m.Groups["filter"].Value)];

    /// <summary>A copy of the script in a folder of its own, with the table given or none beside it.</summary>
    private async Task<string> CopyAsync(string? table, (string From, string To)? change = null)
    {
        string source = await File.ReadAllTextAsync(Path.Combine(RepositoryLayout.Root, Script)).ConfigureAwait(false);
        if (change is var (from, to))
        {
            Assert.Contains(from, source, StringComparison.Ordinal);
            source = source.Replace(from, to, StringComparison.Ordinal);
        }

        string folder = Directory.CreateDirectory(Path.Combine(_folder, Path.GetRandomFileName())).FullName;
        if (table is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "test-seconds.json"), table).ConfigureAwait(false);
        }

        string copy = Path.Combine(folder, "copy.py");
        await File.WriteAllTextAsync(copy, source).ConfigureAwait(false);
        return copy;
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

    private async Task<(int Exit, string Output)> RunAsync(string script, string[] arguments, params (string Name, string Value)[] variables)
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
        // Only the case that asks for an external server has one, whatever the machine of the tests has.
        _ = start.Environment.Remove("NX_TEST_POSTGRES_ADMIN_CONNECTION");
        foreach ((string name, string value) in variables)
        {
            start.Environment[name] = value;
        }

        return await CaptureAsync(start).ConfigureAwait(false);
    }

    [GeneratedRegex(@" --filter (?<filter>\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex FilterArgument();

    [GeneratedRegex(@"^TIMEOUT_SECONDS = (?<seconds>\d+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Timeout();

    [GeneratedRegex(@"^  (?=[a-z0-9-]+:$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobStart();

    [GeneratedRegex(@"^    timeout-minutes: (?<minutes>\d+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobTimeout();
}
