#!/usr/bin/env python3
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
"""Runs the tests of several built projects at once, some of them in parts. CI uses it on Linux and on Windows.

Usage: python3 -I scripts/test-in-parts.py [--without-integration] <project.csproj> ...
       python3 -I scripts/test-in-parts.py --print-filters <project.csproj>

Each process writes a .trx file; the seconds of its classes and the line of its test database cluster are printed
after its log.

At most as many test processes run at once as the machine has cores. A project of PARTS runs in several processes,
one for each part; the step fails when the parts together ran another number of tests than the project lists, so a
test that no part takes, or that two take, is seen. Each log is printed whole, one after another. A process that runs
too long is killed with its children, and what it wrote until then is printed.
"""

import concurrent.futures
import os
import re
import signal
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree
from datetime import datetime

# The one list the parts are made from: for each project, the namespaces of every part but the last. The last part
# takes every test that no other part takes, so a new namespace is in it without a change here.
PARTS = {
    "tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj": [
        ["Nx.UI.Tests.Shell", "Nx.UI.Tests.Omnichannel", "Nx.UI.Tests.Rooms"],
        ["Nx.UI.Tests.Timeline", "Nx.UI.Tests.Workspace", "Nx.UI.Tests.SharedMedia"],
    ],
}

# A test that crashes its host or hangs is named in the log instead of running until the job is cancelled.
BLAME = ["--blame-crash", "--blame-crash-dump-type", "mini", "--blame-hang-timeout", "5m", "--blame-hang-dump-type", "none"]
WITHOUT_INTEGRATION = "Category!=Integration"
# For one `dotnet test`. Below the 20 minutes of the jobs that run this script, so that a hung one still leaves its log.
TIMEOUT_SECONDS = 600
SUMMARY = re.compile(r"^(?:Passed|Failed|Skipped)!\s+-\s+Failed:\s*\d+, Passed:\s*\d+, Skipped:\s*\d+, Total:\s*(\d+),", re.MULTILINE)
LISTED = "The following Tests are available:"
# The test database cluster of a process appends its line to the file this variable names (PostgresTestCluster).
REPORT_VARIABLE = "NX_TEST_REPORT_FILE"
TRX = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
# A project that runs whole prints only its slowest classes; one that runs in parts prints all, to deal them by.
SLOWEST = 10


def filters(project):
    """The --filter of each part, or [None] for a project that runs whole."""
    groups = PARTS.get(project)
    if not groups:
        return [None]
    # The dot ends the namespace: Nx.UI.Tests.Shell does not take Nx.UI.Tests.ShellOther.
    taken = ["|".join(f"FullyQualifiedName~{name}." for name in group) for group in groups]
    rest = "&".join(f"FullyQualifiedName!~{name}." for group in groups for name in group)
    return taken + [rest]


def kill_tree(process):
    """Ends a `dotnet test` and the test hosts under it."""
    if os.name == "nt":
        subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], stdout=subprocess.DEVNULL, check=False)
    else:
        os.killpg(process.pid, signal.SIGKILL)  # it leads a session, and so a group, of its own


def dotnet_test(project, arguments, environment=None):
    """The exit code (None when it was killed for running too long), the output and the seconds."""
    command = ["dotnet", "test", project, "-c", "Release", "--no-build", "--verbosity", "minimal", *arguments]
    started = time.monotonic()
    with tempfile.TemporaryFile() as log:
        process = subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT, start_new_session=True,
                                   env=None if environment is None else {**os.environ, **environment})
        try:
            code = process.wait(TIMEOUT_SECONDS)
        except subprocess.TimeoutExpired:
            code = None
            kill_tree(process)
            process.wait()
        log.seek(0)
        return code, log.read(), time.monotonic() - started


def listed_tests(output):
    """The number of tests `dotnet test --list-tests` names: one indented line each, after its heading."""
    lines = output.splitlines()
    start = next((index for index, line in enumerate(lines) if line.strip() == LISTED), None)
    return 0 if start is None else sum(1 for line in lines[start + 1:] if line.startswith("    "))


def class_seconds(trx):
    """[seconds, tests] of each class in a .trx file. A test lasts from its start to its end: unlike its `duration`,
    that holds the time of InitializeAsync and DisposeAsync."""
    root = xml.etree.ElementTree.parse(trx).getroot()
    names = {unit.get("id"): unit.find(f"{TRX}TestMethod").get("className") for unit in root.iter(f"{TRX}UnitTest")}
    classes = {}
    for result in root.iter(f"{TRX}UnitTestResult"):
        name = names.get(result.get("testId"))
        start, end = result.get("startTime"), result.get("endTime")
        if name and start and end:
            entry = classes.setdefault(name, [0.0, 0])
            entry[0] += max(0.0, (datetime.fromisoformat(end) - datetime.fromisoformat(start)).total_seconds())
            entry[1] += 1
    return classes


def show_measures(project, trx, report):
    """What the process wrote beside its log. A killed process leaves no .trx file."""
    if os.path.isfile(report):
        with open(report, encoding="utf-8", errors="replace") as file:
            for line in file:
                if line.strip():
                    print(line.strip())
    if not os.path.isfile(trx):
        return
    try:
        classes = class_seconds(trx)
    except (xml.etree.ElementTree.ParseError, ValueError, AttributeError) as error:
        print(f"::warning::{trx} could not be read: {error}")
        return
    ordered = sorted(classes.items(), key=lambda item: (-item[1][0], item[0]))
    project_name = os.path.splitext(os.path.basename(project))[0]
    for name, (seconds, tests) in ordered if project in PARTS else ordered[:SLOWEST]:
        print(f"[nx-class] {project_name} {seconds:.2f} {tests} {name}")
    sys.stdout.flush()


def show(title, output):
    sys.stdout.write(f"===== {title} =====\n")
    sys.stdout.flush()
    # The bytes as dotnet wrote them: the console of a Windows runner cannot encode every character of them.
    sys.stdout.buffer.write(output if output.endswith(b"\n") else output + b"\n")
    sys.stdout.flush()


def run(projects, without_integration):
    work = []  # (project, name of the part or the project, arguments)
    for project in projects:
        parts = filters(project)
        if len(parts) > 1 and without_integration:
            sys.exit(f"::error::{project} runs in parts and takes no other filter")
        for number, part in enumerate(parts, 1):
            arguments = list(BLAME)
            if part is not None:
                arguments += ["--filter", part]
            elif without_integration:
                arguments += ["--filter", WITHOUT_INTEGRATION]
            name = project if part is None else f"{project} (part {number} of {len(parts)})"
            work.append((project, name, arguments))

    failures = []
    ran = {project: 0 for project in projects}
    with tempfile.TemporaryDirectory(prefix="nx-", ignore_cleanup_errors=True) as folder, \
            concurrent.futures.ThreadPoolExecutor(max_workers=os.cpu_count() or 1) as pool:
        lists = {project: pool.submit(dotnet_test, project, ["--list-tests"]) for project in projects if project in PARTS}
        runs = []
        for number, (project, name, arguments) in enumerate(work, 1):
            stem = f"{os.path.splitext(os.path.basename(project))[0]}-{number}"
            trx, report = os.path.join(folder, stem + ".trx"), os.path.join(folder, stem + ".txt")
            arguments = ["--logger", f"trx;LogFileName={stem}.trx", "--results-directory", folder, *arguments]
            runs.append((project, name, trx, report, pool.submit(dotnet_test, project, arguments, {REPORT_VARIABLE: report})))
        for project, name, trx, report, future in runs:
            code, output, seconds = future.result()
            show(f"{name}, {seconds:.0f} s", output)
            show_measures(project, trx, report)
            total = SUMMARY.search(output.decode("utf-8", "replace"))
            if code is None:
                failures.append(f"{name}: still running after {TIMEOUT_SECONDS} s, killed with its children")
            elif total is None or int(total.group(1)) == 0:
                failures.append(f"{name}: no test ran (exit {code})")
            else:
                ran[project] += int(total.group(1))
            if code not in (0, None):
                failures.append(f"{name}: dotnet test ended with {code}")

        for project, future in lists.items():
            code, output, _ = future.result()
            listed = listed_tests(output.decode("utf-8", "replace"))
            if code != 0 or listed == 0:
                show(f"{project}, list of tests", output)
                failures.append(f"{project}: the tests could not be listed (exit {code})")
            elif ran[project] != listed:
                failures.append(f"{project}: the parts ran {ran[project]} tests, the project has {listed}")

    for project in projects:
        print(f"{project}: {ran[project]} tests")
    for failure in failures:
        print(f"::error::{failure}")
    return 1 if failures else 0


def main(arguments):
    flags = [argument for argument in arguments if argument.startswith("--")]
    projects = [argument for argument in arguments if not argument.startswith("--")]
    unknown = [flag for flag in flags if flag not in ("--without-integration", "--print-filters")]
    if unknown or not projects or len(set(projects)) != len(projects):
        sys.exit(f"::error::usage: test-in-parts.py [--without-integration | --print-filters] <project> ... (got: {' '.join(arguments)})")
    if "--print-filters" in flags:
        for project in projects:
            for part in filters(project):
                print(part or "")
        return 0
    return run(projects, "--without-integration" in flags)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
