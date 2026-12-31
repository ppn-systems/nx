#!/usr/bin/env python3
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
"""Runs the tests of several built projects at once, some of them in parts. CI uses it on Linux and on Windows.

Usage: python3 -I scripts/test-in-parts.py [--without-integration] [--results <folder>] <project.csproj> ...
       python3 -I scripts/test-in-parts.py --weigh <.trx file, --results folder or job log> ...

With NX_SELECTED_TESTS set, "all", "none" or project files (scripts/ci-select.py), only those of the given projects run,
each of them whole.

At most as many test processes run at once as the machine has cores, the longest first (on Windows the projects of
WHOLE_ON_WINDOWS run whole). A project of PARTS runs in
several processes: its classes are read from the built assembly and dealt by the seconds in test-seconds.json, the
heaviest first, each to the lightest part; the classes of serial collections, which run one after another, are dealt
first, each to the part with the least of them. The step fails before a test runs unless every class is in one part, and
after the run unless every listed test method has a result in its own part and in no other. Each process has its own
temporary and Nalix folders. While they run, on Linux, the machine's free memory is written now and then, so that a
runner that was shut down for lack of it says so in its log. Each log is printed whole, one after another, and after it
the seconds of its classes and the line of its test database cluster. A process that runs too long is killed with its
children, and what it wrote until then is printed.

--weigh writes test-seconds.json from the runs it is given, the median of each class, and marks the classes that the
sources of their project put into a collection. Each argument is one run.
"""

import concurrent.futures
import glob
import json
import os
import re
import signal
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import xml.etree.ElementTree
from datetime import datetime

# The number of parts of each project that runs in several processes.
PARTS = {
    "tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj": 4,
    "tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj": 2,
}
# On a Windows runner, the parts of these projects made every process slower and starved waits (#966): there they run whole.
WINDOWS = os.name == "nt"
WHOLE_ON_WINDOWS = {"tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj"}
# xunit's threads of a project that gets more than one for each core: its tests wait for PostgreSQL, not for a core.
# Only when its integration tests run.
THREADS = {"tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj": 8}
# Seconds of a long project that runs whole, with and without its integration tests: only the order of starting.
LONG_WHOLE = {"tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj": (250, 30)}

# A test that crashes its host or hangs is named in the log instead of running until the job is cancelled.
BLAME = ["--blame-crash", "--blame-crash-dump-type", "mini", "--blame-hang-timeout", "5m", "--blame-hang-dump-type", "none"]
WITHOUT_INTEGRATION = "Category!=Integration"
# For one `dotnet test`. Below the 20 minutes of the jobs that run this script, so that a hung one still leaves its log.
TIMEOUT_SECONDS = 600
SUMMARY = re.compile(r"^(?:Passed|Failed|Skipped)!\s+-\s+Failed:\s*\d+, Passed:\s*\d+, Skipped:\s*\d+, Total:\s*(\d+),", re.MULTILINE)
# The test database cluster of a process appends its line to the file this variable names (PostgresTestCluster).
REPORT_VARIABLE = "NX_TEST_REPORT_FILE"
# An existing server of one's own, which a starting process sweeps of the databases of every other.
EXTERNAL_VARIABLE = "NX_TEST_POSTGRES_ADMIN_CONNECTION"
TRX = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
# How often the machine's free memory is written while the processes run. A whole run takes a few minutes.
MEMORY_SECONDS = 15
PRINTING = threading.Lock()
# A project that runs whole prints only its slowest classes; one that runs in parts prints all, to deal them by.
SLOWEST = 10
TABLE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "test-seconds.json")
# A line of a downloaded job log may start with GitHub's time stamp, or with the job and step `gh run view --log` adds.
CLASS_LINE = re.compile(r"^(?:[^\t]*\t)*\ufeff?(?:\d{4}-\d\d-\d\dT[\d:.]+Z )?\[nx-class\] (\S+) (\d+\.\d+) \d+ (\S+)\s*$")
NAMESPACE = re.compile(r"^namespace ([\w.]+)", re.MULTILINE)
# The class that follows the attribute, whatever other attributes, on several lines too, stand between.
IN_COLLECTION = re.compile(r"^\[Collection\(.*?^(?:(?:public|internal|sealed|partial|abstract) )*class (\w+)", re.MULTILINE | re.DOTALL)


def stem(project):
    return os.path.splitext(os.path.basename(project))[0]


def kill_tree(process):
    """Ends a `dotnet test` and the test hosts under it."""
    if os.name == "nt":
        subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], stdout=subprocess.DEVNULL, check=False)
    else:
        os.killpg(process.pid, signal.SIGKILL)  # it leads a session, and so a group, of its own


def dotnet(arguments, environment):
    """The exit code (None when it was killed for running too long), the output and the seconds."""
    started = time.monotonic()
    with tempfile.TemporaryFile() as log:
        process = subprocess.Popen(["dotnet", *arguments], stdout=log, stderr=subprocess.STDOUT, start_new_session=True,
                                   env={**os.environ, **environment})
        try:
            code = process.wait(TIMEOUT_SECONDS)
        except subprocess.TimeoutExpired:
            code = None
            kill_tree(process)
            process.wait()
        log.seek(0)
        return code, log.read(), time.monotonic() - started


def own_folders(folder):
    """The environment of one process: nothing it writes is shared with a process beside it. The names are short,
    because a named pipe is a socket file in the temporary folder, and its path has a limit of about 100 characters."""
    temporary, nalix, data = (os.path.join(folder, name) for name in ("t", "n", "d"))
    for path in (temporary, nalix, data):
        os.makedirs(path)
    # A build server that outlives its process would keep the folder that is removed after it.
    environment = {"TMPDIR": temporary, "TMP": temporary, "TEMP": temporary, "NALIX_BASE_PATH": nalix,
                   "MSBUILDDISABLENODEREUSE": "1"}
    if os.name != "nt":
        environment["XDG_DATA_HOME"] = data
    return environment


def write_memory():
    """One line with the machine's free memory, or nothing where /proc/meminfo is not there to read it."""
    try:
        with open("/proc/meminfo", encoding="ascii") as file:
            kilobytes = {name: int(value.split()[0]) for name, value in (line.split(":", 1) for line in file)}
        with PRINTING:
            print(f"[nx-memory] {kilobytes['MemAvailable'] // 1024} MB free of {kilobytes['MemTotal'] // 1024} MB", flush=True)
    except (OSError, KeyError, ValueError):
        pass


def watch_memory(ended):
    write_memory()
    while not ended.wait(MEMORY_SECONDS):
        write_memory()


def list_methods(project, without_integration, folder):
    """The test methods of the built assembly, or None and the output when they could not be listed."""
    name = stem(project)
    target = os.path.join(folder, name + ".list")
    arguments = ["vstest", os.path.join("artifacts", "bin", name, "release", name + ".dll"),
                 "--ListFullyQualifiedTests", f"--ListTestsTargetPath:{target}"]
    if without_integration:
        arguments.append(f"--TestCaseFilter:{WITHOUT_INTEGRATION}")
    code, output, _ = dotnet(arguments, {})
    methods = set()
    if code == 0 and os.path.isfile(target):
        with open(target, encoding="utf-8-sig") as file:
            methods = {line.strip() for line in file if line.strip()}
    return (methods, output) if methods else (None, output)


def class_of(method):
    return method.rsplit(".", 1)[0]


def read_table():
    if not os.path.isfile(TABLE):
        return {}
    with open(TABLE, encoding="utf-8") as file:
        return json.load(file)


def part_count(project):
    """The number of parts the project runs in here, or None when it runs whole."""
    return None if WINDOWS and project in WHOLE_ON_WINDOWS else PARTS.get(project)


def deal(methods, table, count):
    """The classes of each part and the weight of each part. A class without seconds weighs by its number of tests."""
    seconds = {name: entry["seconds"] if isinstance(entry, dict) else entry for name, entry in table.items()}
    serial = {name for name, entry in table.items() if isinstance(entry, dict) and entry.get("serial")}
    tests = {}
    for method in methods:
        tests[class_of(method)] = tests.get(class_of(method), 0) + 1
    known = [name for name in tests if name in seconds]
    each = sum(seconds[name] for name in known) / sum(tests[name] for name in known) if known else 1.0
    weights = {name: seconds[name] if name in seconds else tests[name] * (each or 1.0) for name in tests}
    parts, loads, queues = [[] for _ in range(count)], [0.0] * count, [0.0] * count
    for name in sorted(weights, key=lambda item: (item not in serial, -weights[item], item)):
        # A serial class by what the parts hold of such, then by all they hold; any other by all they hold.
        lightest = min(range(count), key=lambda part: (queues[part] if name in serial else 0.0, loads[part], part))
        parts[lightest].append(name)
        loads[lightest] += weights[name]
        queues[lightest] += weights[name] if name in serial else 0.0
    return parts, loads


def part_filter(classes, without_integration):
    # The dot ends the class: Tests.Shell. does not take Tests.ShellOther. The part's classes are named, never
    # "all but": a Windows command line ends at 32,767 characters.
    named = "|".join(f"FullyQualifiedName~{name}." for name in classes)
    return f"({named})&{WITHOUT_INTEGRATION}" if without_integration else named


def read_trx(trx):
    """(assembly, class, method, seconds) of each result. A test lasts from its start to its end: unlike its
    `duration`, that holds the time of InitializeAsync and DisposeAsync."""
    root = xml.etree.ElementTree.parse(trx).getroot()
    units = {}
    for unit in root.iter(f"{TRX}UnitTest"):
        method = unit.find(f"{TRX}TestMethod")
        assembly = os.path.splitext(os.path.basename(unit.get("storage", "").replace("\\", "/")))[0]
        units[unit.get("id")] = (assembly, method.get("className"), method.get("name"))
    results = []
    for result in root.iter(f"{TRX}UnitTestResult"):
        unit = units.get(result.get("testId"))
        start, end = result.get("startTime"), result.get("endTime")
        if unit and start and end:
            seconds = max(0.0, (datetime.fromisoformat(end) - datetime.fromisoformat(start)).total_seconds())
            results.append((*unit, seconds))
    return results


def show_measures(project, trx, report):
    """Prints what the process wrote beside its log, and returns the methods that have a result. A killed process
    leaves no .trx file."""
    if os.path.isfile(report):
        with open(report, encoding="utf-8", errors="replace") as file:
            for line in file:
                if line.strip():
                    print(line.strip())
    if not os.path.isfile(trx):
        return set()
    try:
        results = read_trx(trx)
    except (xml.etree.ElementTree.ParseError, ValueError, AttributeError) as error:
        print(f"::warning::{trx} could not be read: {error}")
        return set()
    classes = {}
    for _, name, _, seconds in results:
        entry = classes.setdefault(name, [0.0, 0])
        entry[0] += seconds
        entry[1] += 1
    ordered = sorted(classes.items(), key=lambda item: (-item[1][0], item[0]))
    for name, (seconds, tests) in ordered if project in PARTS else ordered[:SLOWEST]:
        print(f"[nx-class] {stem(project)} {seconds:.2f} {tests} {name}")
    sys.stdout.flush()
    return {f"{name}.{method}" for _, name, method, _ in results}


def show(title, output):
    sys.stdout.write(f"===== {title} =====\n")
    sys.stdout.flush()
    # The bytes as dotnet wrote them: the console of a Windows runner cannot encode every character of them.
    sys.stdout.buffer.write(output if output.endswith(b"\n") else output + b"\n")
    sys.stdout.flush()


def plan(projects, without_integration, folder, pool):
    """The processes to start, the longest first, and the listed methods of each project in parts with their part."""
    table = read_table()
    lists = {project: pool.submit(list_methods, project, without_integration, folder)
             for project in projects if part_count(project)}
    work, listed, problems = [], {}, []  # work: (expected seconds, project, name, part, arguments)
    for project in projects:
        if not part_count(project):
            arguments = ["--filter", WITHOUT_INTEGRATION] if without_integration else []
            if project in THREADS and not without_integration:
                arguments += ["--", f"xUnit.MaxParallelThreads={THREADS[project]}"]
            seconds = LONG_WHOLE.get(project, (0, 0))[1 if without_integration else 0]
            work.append((seconds, project, project, None, arguments))
            continue
        methods, output = lists[project].result()
        if methods is None:
            show(f"{project}, list of tests", output)
            problems.append(f"{project}: the tests could not be listed")
            continue
        parts, loads = deal(methods, table.get(project, {}), part_count(project))
        dealt = [name for part in parts for name in part]
        classes = {class_of(method) for method in methods}
        for name in sorted(classes):
            if dealt.count(name) != 1:
                problems.append(f"{project}: the class {name} is in {dealt.count(name)} parts")
        listed[project] = {method: number for number, part in enumerate(parts, 1)
                           for method in methods if class_of(method) in set(part)}
        for number, (part, load) in enumerate(zip(parts, loads), 1):
            if part:
                name = f"{project} (part {number} of {len(parts)})"
                work.append((load, project, name, number, ["--filter", part_filter(part, without_integration)]))
    work.sort(key=lambda item: -item[0])
    return work, listed, problems


def run(projects, without_integration, results):
    with tempfile.TemporaryDirectory(prefix="nx-", ignore_cleanup_errors=True) as folder:
        results = os.path.abspath(results or folder)
        os.makedirs(results, exist_ok=True)
        workers = 1 if os.environ.get(EXTERNAL_VARIABLE) else os.cpu_count() or 1
        failures, ran = [], {project: 0 for project in projects}
        seen = {}  # (project, part) to the methods with a result
        with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
            work, listed, problems = plan(projects, without_integration, folder, pool)
            if problems:
                for problem in problems:
                    print(f"::error::{problem}")
                return 1
            runs = []
            for number, (_, project, name, part, arguments) in enumerate(work, 1):
                file = stem(project) + (f"-part{part}" if part else "")
                trx, report = os.path.join(results, file + ".trx"), os.path.join(folder, file + ".txt")
                if os.path.exists(trx):
                    os.remove(trx)  # of an earlier run in the same --results folder
                command = ["test", project, "-c", "Release", "--no-build", "--verbosity", "minimal", *BLAME,
                           "--logger", f"trx;LogFileName={file}.trx", "--results-directory", results, *arguments]
                environment = {**own_folders(os.path.join(folder, str(number))), REPORT_VARIABLE: report}
                runs.append((project, name, part, trx, report, pool.submit(dotnet, command, environment)))
            ended = threading.Event()
            watcher = threading.Thread(target=watch_memory, args=(ended,), daemon=True)
            watcher.start()
            for project, name, part, trx, report, future in runs:
                code, output, seconds = future.result()
                with PRINTING:  # no line of the watcher splits a log
                    show(f"{name}, {seconds:.0f} s", output)
                    seen[(project, part)] = show_measures(project, trx, report)
                total = SUMMARY.search(output.decode("utf-8", "replace"))
                if code is None:
                    failures.append(f"{name}: still running after {TIMEOUT_SECONDS} s, killed with its children")
                elif total is None or int(total.group(1)) == 0:
                    failures.append(f"{name}: no test ran (exit {code})")
                else:
                    ran[project] += int(total.group(1))
                if code not in (0, None):
                    failures.append(f"{name}: dotnet test ended with {code}")
            ended.set()
            watcher.join()

        for project, methods in listed.items():
            missing = sorted(method for method, part in methods.items() if method not in seen.get((project, part), ()))
            elsewhere = sorted({method for (other, part), found in seen.items() if other == project
                                for method in found if methods.get(method, part) != part})
            for names, what in ((missing, "no result in their part"), (elsewhere, "a result in another part")):
                if names:
                    failures.append(f"{project}: {len(names)} test methods have {what}: {', '.join(names[:10])}")

        for project in projects:
            print(f"{project}: {ran[project]} tests")
        for failure in failures:
            print(f"::error::{failure}")
        return 1 if failures else 0


def run_seconds(path):
    """(project, class) to its seconds in one run."""
    projects = {stem(project).lower(): project for project in PARTS}
    seconds = {}

    def add(assembly, name, value):
        project = projects.get(assembly.lower())
        if project:
            seconds[(project, name)] = seconds.get((project, name), 0.0) + value

    files = sorted(glob.glob(os.path.join(glob.escape(path), "*.trx"))) if os.path.isdir(path) else [path]
    for file in files:
        if file.lower().endswith(".trx"):
            for assembly, name, _, value in read_trx(file):
                add(assembly, name, value)
        else:
            with open(file, encoding="utf-8", errors="replace") as log:
                for line in log:
                    match = CLASS_LINE.match(line)
                    if match:
                        add(match.group(1), match.group(3), float(match.group(2)))
    return seconds


def serial_classes(project):
    """The classes the sources of a project put into a collection: xunit runs those of one collection one by one."""
    found = set()
    for source in glob.glob(os.path.join(glob.escape(os.path.dirname(project)), "**", "*.cs"), recursive=True):
        with open(source, encoding="utf-8-sig") as file:
            text = file.read()
        namespace = NAMESPACE.search(text)
        if namespace:
            found.update(f"{namespace.group(1)}.{match.group(1)}" for match in IN_COLLECTION.finditer(text))
    return found


def weigh(paths):
    runs = {}
    for path in paths:
        for key, value in run_seconds(path).items():
            runs.setdefault(key, []).append(value)
    if not runs:
        sys.exit("::error::no class of a project that runs in parts was found")
    table = {}
    for (project, name), values in runs.items():
        table.setdefault(project, {})[name] = round(statistics.median(values), 2)
    lines = []
    for project, classes in sorted(table.items()):
        serial = serial_classes(project)
        entries = ",\n".join(
            f'  {json.dumps(name)}: ' + json.dumps({"seconds": value, "serial": True} if name in serial else value)
            for name, value in sorted(classes.items()))
        lines.append(f" {json.dumps(project)}: {{\n{entries}\n }}")
        print(f"{project}: {len(classes)} classes, {len(serial & set(classes))} of them serial, {sum(classes.values()):.0f} s")
    with open(TABLE, "w", encoding="utf-8", newline="\n") as file:
        file.write("{\n" + ",\n".join(lines) + "\n}\n")
    return 0


def main(arguments):
    usage = f"::error::usage: test-in-parts.py [--without-integration] [--results <folder>] <project> ... | --weigh <path> ... (got: {' '.join(arguments)})"
    if arguments[:1] == ["--weigh"]:
        if len(arguments) == 1:
            sys.exit(usage)
        return weigh(arguments[1:])
    without_integration, results, projects = False, None, []
    rest = iter(arguments)
    for argument in rest:
        if argument == "--without-integration":
            without_integration = True
        elif argument == "--results":
            results = next(rest, None) or sys.exit(usage)
        elif argument.startswith("--"):
            sys.exit(usage)
        else:
            projects.append(argument)
    if not projects or len(set(projects)) != len(projects):
        sys.exit(usage)
    # Taken out of the environment: the tests run this script themselves.
    selected = os.environ.pop("NX_SELECTED_TESTS", "all")
    if selected != "all":
        names = [] if selected == "none" else selected.split()
        if not selected.strip() or not all(os.path.isfile(name) for name in names):
            sys.exit(f"::error::NX_SELECTED_TESTS is not all, none or project files: '{selected}'")
        print(f"Not selected for this change: {' '.join(p for p in projects if p not in names) or 'nothing'}", flush=True)
        projects = [project for project in projects if project in names]
        if not projects:
            return 0
    return run(projects, without_integration, results)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
