#!/usr/bin/env python3
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
"""Says which tests a change can break, from the references and linked files of the project files. CI uses it.

Usage (from the root of the repository; changed or asked files on stdin, one a line):
  python3 -I scripts/ci-select.py --ignore <pattern of documentation>    tests=, shell= and analyze= for a change
  python3 -I scripts/ci-select.py --explain --ignore <pattern>           the rule each file falls under
  python3 -I scripts/ci-select.py --graph                                what each project references and links, as JSON
  python3 -I scripts/ci-select.py --reads <project.csproj>               what the tests of a project may read

A changed file belongs to the project with the longest folder prefix and to every project that links it, by an item, an
import or <ReadsAtRunTime>. Selected are the test projects among everything that references such a project, and always
the architecture tests. Everything runs for a shared build file, the CI workflow, its actions and scripts, a file that
no project owns or declares and no rule covers, a deleted project and an empty list. A caller runs everything too when
this script fails.

tests= is "all", "none" or project files; shell= the shell tests of the satellites job between commas; analyze= the
projects whose build analyzes, between semicolons, or nothing for all of them.
"""

import json
import os
import re
import sys
import xml.etree.ElementTree

ARCHITECTURE = "tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj"
SHARED = re.compile(
    r"(^|/)Directory\.[^/]*\.(props|targets)$|(^|/)\.editorconfig$|^(nuget\.config|global\.json)$|\.slnx?$|"
    r"^\.github/(actions/|workflows/ci\.yml$)|^scripts/(ci-select\.py|ci-proof\.py|test-in-parts\.py|test-seconds\.json)$")
# The shell tests of the satellites job, and what each reads.
SHELL = {
    "remote-deploy": r"^(deploy/|\.github/workflows/deploy\.yml$)",
    "resolve-features": r"^deploy/",
    "release": r"^scripts/(release(\.test)?\.sh|build-release-manifest\.py)$",
    "ios": r"^scripts/ios(\.test)?\.sh$",
    # tests/deploy/run.sh: of the portal, what the deployment renders and checks.
    "deploy": r"^(deploy/|tests/deploy/|\.github/workflows/deploy-admin\.yml$|scripts/gh-bootstrap-environments\.sh$|"
              r"wasm/Nx\.Web/deploy/|wasm/Nx\.Web/wwwroot/([^/]+$|(.*/)?index\.html$))",
}
# The items whose paths are files a build takes; ReadsAtRunTime is what a test reads without them.
BUILD_ITEMS = {"Compile", "Content", "None", "EmbeddedResource", "AvaloniaResource", "AdditionalFiles", "AndroidResource",
               "ImageAsset"}


def projects_in(root):
    found = []
    for folder, folders, files in os.walk(root):
        folders[:] = [name for name in folders if name not in ("artifacts", "bin", "obj", ".git", "node_modules")]
        found += [os.path.relpath(os.path.join(folder, name), root).replace(os.sep, "/") for name in files
                  if name.endswith(".csproj")]
    return sorted(found)


def folder_of(path):
    return path[:path.rfind("/") + 1]


def brand_values(root):
    """$(Brand...) to every value the files of brands/ give it, for whichever brand is built."""
    brands = os.path.join(root, "brands")
    slugs = sorted(name for name in os.listdir(brands) if os.path.isdir(os.path.join(brands, name))) if os.path.isdir(brands) else []
    values = {"BrandSlug": slugs}
    for folder, _, files in os.walk(brands):
        for name in files:
            if not name.endswith(".props"):
                continue
            for element in xml.etree.ElementTree.parse(os.path.join(folder, name)).iter():
                if element.tag.startswith("Brand") and element.tag != "BrandSlug" and element.text:
                    value = element.text.replace("$(MSBuildThisFileDirectory)", folder + "/")
                    for slug in slugs if "$(BrandSlug)" in value else [""]:
                        values.setdefault(element.tag, []).append(value.replace("$(BrandSlug)", slug))
    return values


class Project:
    """What one project file says: references, the files its build takes from outside its folder, and its reads."""

    def __init__(self, root, path, project_folders, brands):
        self.path, self.folder, self.brands = path, folder_of(path), brands
        self.references, self.links, self.reads = set(), set(), set()
        self.test = False
        seen, files = set(), [path]
        while files:
            file = files.pop()
            if file in seen:
                continue
            seen.add(file)
            for element in xml.etree.ElementTree.parse(os.path.join(root, file)).iter():
                tag = element.tag.rsplit("}", 1)[-1]
                if tag == "PackageReference" and element.get("Include") == "Microsoft.NET.Test.Sdk":
                    self.test = True
                if tag == "Import":
                    # An import starts at the folder of the file that imports; an item at the project's folder.
                    for target in self.resolve(root, folder_of(file), folder_of(file), element.get("Project", "")):
                        if not os.path.isfile(os.path.join(root, target)):
                            continue  # a brand with no file of its own, which the import's condition skips
                        self.links.add(target)
                        files.append(target)
                        # A shared folder that holds no project, such as brands/, comes as a whole.
                        above = folder_of(target)
                        if not target.startswith(self.folder) and above and not any(p.startswith(above) for p in project_folders):
                            self.links.add(above)
                elif tag == "ProjectReference" and element.get("Include"):
                    for target in self.resolve(root, self.folder, folder_of(file), element.get("Include")):
                        if not os.path.isfile(os.path.join(root, target)):
                            raise ValueError(f"{path}: there is no {target}")
                        self.references.add(target)
                elif tag in BUILD_ITEMS or tag in ("ApplicationIcon", "ReadsAtRunTime"):
                    # The one property that is a file of the build: Avalonia takes it in as a resource too.
                    named = element.text or "" if tag == "ApplicationIcon" else element.get("Include", "")
                    for target in self.resolve(root, self.folder, folder_of(file), named):
                        if not target.startswith(self.folder):
                            (self.reads if tag == "ReadsAtRunTime" else self.links).add(target)

    def resolve(self, root, start, this_folder, value):
        """The paths from the root that a value of a project file names; a folder ends with a slash."""
        for one in value.split(";"):
            one = one.strip()
            # The generated source is build output, and the search for the Directory.Build.props above is a shared build file.
            if (not one or one == "$(_ClientBrandGeneratedFile)" or one.startswith("$(IntermediateOutputPath)")
                    or one.startswith("$([MSBuild]::GetPathOfFileAbove(")):
                continue
            brand = re.search(r"\$\((Brand\w+)\)", one)
            if brand and brand[1] in self.brands:
                for of in self.brands[brand[1]]:
                    yield from self.resolve(root, start, this_folder, one.replace(brand[0], of))
                continue
            one = one.replace("$(MSBuildThisFileDirectory)", os.path.abspath(os.path.join(root, this_folder)) + "/")
            if "$(" in one or "@(" in one:
                raise ValueError(f"{self.path}: cannot resolve {value}")
            one = one.replace("\\", "/")
            folder = one.endswith("/")
            if "*" in one:
                one, folder = one[:one.index("*")], True
                one = one[:one.rfind("/") + 1]
            relative = os.path.relpath(os.path.join(root, start, one), root).replace(os.sep, "/")
            if relative == "." or relative.startswith(".."):
                raise ValueError(f"{self.path}: {value} is not inside the repository")
            yield relative + "/" if folder or os.path.isdir(os.path.join(root, relative)) else relative


class Repository:
    def __init__(self, root):
        paths = projects_in(root)
        folders = [folder_of(path) for path in paths]
        self.root = root
        brands = brand_values(root)
        self.projects = {path: Project(root, path, folders, brands) for path in paths}

    def linkers(self, file, runtime=True):
        return {project.path for project in self.projects.values()
                for link in (project.links | project.reads if runtime else project.links)
                if file == link or (link.endswith("/") and file.startswith(link))}

    def owner(self, file):
        owners = [project for project in self.projects.values() if file.startswith(project.folder)]
        return max(owners, key=lambda project: len(project.folder)).path if owners else None

    def dependents(self, found):
        """The projects and everything that references one of them."""
        found = set(found)
        while True:
            more = {project.path for project in self.projects.values() if project.references & found} - found
            if not more:
                return found
            found |= more

    def classify(self, file, ignore):
        """(rule, projects). The rules in their order: the first that applies wins."""
        if SHARED.search(file) or (file.endswith(".csproj") and file not in self.projects):
            return "everything", set()
        owner = self.owner(file)
        linked = self.linkers(file)
        if linked:
            return "declared", linked | ({owner} if owner else set())
        if ignore.search(file):
            return "documentation", set()
        if owner:
            return "owned", {owner}
        if any(re.search(pattern, file) for pattern in SHELL.values()):
            return "shell", set()
        return "everything", set()

    def select(self, files, ignore):
        everything = ["tests=all", "shell=," + ",".join(SHELL) + ",", "analyze="]
        if not files:
            print("No changed file: everything runs.", file=sys.stderr)
            return everything
        changed, built, shell = set(), set(), set()
        for file in files:
            rule, projects = self.classify(file, ignore)
            # A shell test reads its files whatever else holds them.
            reads = {name for name, pattern in SHELL.items() if re.search(pattern, file)}
            if rule == "everything":
                print(f"{file}: everything runs.", file=sys.stderr)
                return everything
            shell |= reads
            changed |= projects
            owner = self.owner(file)
            built |= self.linkers(file, runtime=False) | ({owner} if owner and rule != "documentation" else set())

        tests = {path for path, project in self.projects.items() if project.test}
        selected = self.dependents(changed) & tests
        if changed or shell:
            selected.add(ARCHITECTURE)
        left = sorted(os.path.basename(path)[:-len(".csproj")] for path in tests - selected)
        print(f"Not selected: {', '.join(left) or 'nothing'}", file=sys.stderr)
        analyzed = sorted(os.path.basename(path)[:-len(".csproj")] for path in self.dependents(built))
        return ["tests=" + (" ".join(sorted(selected)) or "none"),
                "shell=," + "".join(name + "," for name in SHELL if name in shell),
                "analyze=;" + ";".join(analyzed or ["none"]) + ";"]

    def reads(self, project):
        closure, queue = set(), [project]
        while queue:
            path = queue.pop()
            if path not in closure:
                closure.add(path)
                queue += self.projects[path].references
        allowed = set()
        for path in closure:
            allowed |= {self.projects[path].folder} | self.projects[path].links | self.projects[path].reads
        # A folder such as contracts/, when every project under it may be read.
        for above in {folder_of(one.folder[:-1]) for one in self.projects.values()} - {""}:
            if all(one.folder in allowed for one in self.projects.values() if one.folder.startswith(above)):
                allowed.add(above)
        return sorted(allowed)


def main(arguments):
    repository = Repository(os.getcwd())
    if arguments[:1] == ["--reads"] and len(arguments) == 2:
        print("\n".join(repository.reads(arguments[1])))
        return 0
    if arguments == ["--graph"]:
        print(json.dumps({path: {"references": sorted(project.references), "links": sorted(project.links)}
                          for path, project in repository.projects.items()}))
        return 0
    explain = arguments[:1] == ["--explain"]
    arguments = arguments[1:] if explain else arguments
    if len(arguments) != 2 or arguments[0] != "--ignore":
        sys.exit(__doc__)
    ignore = re.compile(arguments[1])
    files = [line for line in sys.stdin.read().splitlines() if line]
    if explain:
        for file in files:
            print(f"{file}\t{repository.classify(file, ignore)[0]}")
        return 0
    print("\n".join(repository.select(files, ignore)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
