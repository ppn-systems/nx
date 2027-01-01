#!/usr/bin/env python3
"""Checks that the agent instruction files name only things that exist.

Run from anywhere:  python3 .agents/check_instructions.py

It verifies, for AGENTS.md, CLAUDE.md, every file under .agents/skills and the
documents they moved content into:
  1. every path written in backticks or used as a markdown link exists;
  2. every identifier written in backticks (type, member, attribute, SQL
     object, environment variable, job name) occurs somewhere in the
     repository outside the instruction files; of a Python script under
     scripts/, the names it assigns or defines at its top level count;
  3. every project or script named in a fenced command exists;
  4. every skill has valid front matter, and AGENTS.md lists exactly the
     skills that exist.
A file name also counts as existing when it is, whole, a quoted string in C# code
(a file the program writes, such as an entry of an export). Comments do not count.
Exit code 0 means no finding. The script reads only; it changes nothing.
"""
import ast
import fnmatch
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SKILLS = os.path.join(ROOT, ".agents", "skills")
EXTRA_DOCS = ["AGENTS.md", "CLAUDE.md", "docs/pdp-compliance.md"]

# Directories that are never evidence that something exists.
SKIP_DIRS = {".git", "artifacts", "bin", "obj", "node_modules", "TestResults", ".agents", ".claude"}
SKIP_FILES = {"AGENTS.md", "CLAUDE.md"}
SKIP_PREFIXES = ("docs/execution/", "docs/pdp-compliance.md")
TEXT_EXT = {
    ".cs", ".csproj", ".props", ".targets", ".sln", ".slnx", ".axaml", ".razor", ".resx", ".json", ".yml", ".yaml",
    ".sql", ".sh", ".md", ".txt", ".js", ".mjs", ".css", ".html", ".config", ".editorconfig", ".example", ".Dockerfile",
    ".webmanifest", ".xml", "",
}

# Words that are placeholders, shell or git vocabulary, or names of things outside this repository.
# Every entry is something the files may say without the repository containing it.
ALLOWED = {
    # placeholders used in command and path templates
    "path", "project", "tests", "slug", "type", "scope", "subject", "branch", "table", "name", "reason", "Feature",
    "Module", "Area", "Platform", "Property", "Class", "Method", "Node", "XHandlers", "TPacket", "head", "sha", "base",
    "title", "body", "labels", "blocked", "none", "pass", "changes", "review", "event", "comments", "COMMENT",
    "merge_method", "squash", "draft", "master", "origin", "input",
    # shell, git and GitHub CLI vocabulary
    "dotnet", "build", "test", "publish", "restore", "bash", "node", "python3", "git", "fetch", "unshallow", "merge",
    "checkout", "diff", "log", "grep", "oneline", "ls-tree", "ls-remote", "name-only", "refs", "heads", "repos",
    "pulls", "issues", "files", "reviews", "verbosity", "minimal", "no-build", "no-restore", "filter", "Release",
    "linux-x64", "run", "exec", "EXEC-PR", "EXEC-HEAD", "EXEC-ISSUES", "REVIEW-URL", "REVIEW-VERDICT",
    "FullyQualifiedName", "Category", "Integration", "EnableSourceLink", "false",
    "true", "var", "this", "using", "static", "await", "const", "string", "long", "ushort", "uuid", "smallint",
    "timestamptz", "nullable", "disable", "NoWarn", "Version", "never", "http", "https", "mailto", "style",
    # web platform and SQL keywords
    "localStorage", "sessionStorage", "connect-src", "self", "wss", "localhost", "no-cache", "OFFSET", "NOT", "NULL",
    "ENABLE", "FORCE", "ROW", "LEVEL", "SECURITY", "DEFINER", "GRANT", "SELECT", "INSERT", "UPDATE", "DELETE", "DROP",
    "POLICY", "EXISTS", "LISTEN", "NOTIFY",
    # front matter keys and file names described in prose
    "description", "SKILL", "reference", "CLAUDE", "AGENTS", "feat", "fix", "refactor", "perf", "docs", "chore",
    "act-",
    # the header field of a numbered prompt, and BCL types the instructions forbid
    "Depends", "IConfiguration", "IOptions",
    # the worker model parameter of a session, and a provider tag the code does not send yet
    "sonnet", "HUMAN_AGENT",
}

# File names the instructions name although the tree does not hold them: build output, a file that is
# never committed by design, and the skill file itself.
ALLOWED_FILES = {"*.g.cs", "*.Designer.cs", "google-services.json", "SKILL.md"}

FILE_NAME = re.compile(r"\.(md|cs|csproj|sln|slnx|props|yml|sh|txt|resx|json|sql|mjs|js|html|py|config|editorconfig|dockerignore|webmanifest)$")
COMMAND = re.compile(r"(^|[\s;&|(])(dotnet|bash|node|python3)\s")
PROJECT = re.compile(r"^Nx(\.[A-Za-z0-9]+)+$")
IDENT = re.compile(r"[A-Za-z_][A-Za-z0-9_]*(?:-[A-Za-z0-9_]+)*")
HEX = re.compile(r"^0x[0-9A-Fa-f]{4}$")
# Comments, raw strings and character literals are matched so that a quote inside one does not start a string.
CSHARP_TOKEN = re.compile(
    r'//[^\n]*|/\*.*?\*/|("{3,}).*?\1|@"(?:[^"]|"")*"|"((?:\\.|[^"\\\n])*)"|\'(?:\\.|[^\'\\\n])+\'', re.S)


def read(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read()


def instruction_files():
    found = [os.path.join(ROOT, rel) for rel in EXTRA_DOCS if os.path.exists(os.path.join(ROOT, rel))]
    for folder, _, names in os.walk(SKILLS):
        found.extend(os.path.join(folder, name) for name in sorted(names) if name.endswith(".md"))
    return found


def python_definitions(source):
    """The names a Python script assigns or defines at its top level."""
    defined = set()
    for node in ast.parse(source).body:
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            defined.add(node.name)
        elif isinstance(node, (ast.Assign, ast.AnnAssign)):
            targets = node.targets if isinstance(node, ast.Assign) else [node.target]
            defined.update(leaf.id for target in targets for leaf in ast.walk(target)
                           if isinstance(leaf, ast.Name) and isinstance(leaf.ctx, ast.Store))
    return defined


def quoted_file_names(source):
    """The file names that stand as a whole string literal in C# code."""
    literals = (match.group(2) for match in CSHARP_TOKEN.finditer(source))
    return {text for text in literals if text and FILE_NAME.search(text)}


def repository_words():
    """Every identifier-like word and every file or folder name in the tree, outside the instruction files,
    and the file names that C# code writes as strings."""
    words = set()
    names = set()
    namespaces = set()
    quoted = set()
    for folder, dirs, files in os.walk(ROOT):
        dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
        rel_folder = os.path.relpath(folder, ROOT).replace(os.sep, "/")
        names.update(part for part in rel_folder.split("/"))
        for name in files:
            rel = (rel_folder + "/" + name).lstrip("./")
            names.add(name)
            if name in SKIP_FILES or rel.startswith(SKIP_PREFIXES):
                continue
            ext = os.path.splitext(name)[1]
            if ext == ".py" and rel.startswith("scripts/"):
                words.update(python_definitions(read(os.path.join(folder, name))))
            if ext not in TEXT_EXT and not name.startswith("."):
                continue
            try:
                text = read(os.path.join(folder, name))
            except (UnicodeDecodeError, OSError):
                continue
            if ext == ".cs":
                quoted.update(quoted_file_names(text))
            words.update(IDENT.findall(text))
            words.update(re.findall(r"0x[0-9A-Fa-f]{4}", text))
            namespaces.update(re.findall(r"\bNx(?:\.[A-Za-z0-9]+)+", text))
    return words, names, namespaces, quoted


def expand(pattern):
    """Expands {a,b} groups; returns None when the pattern holds a placeholder that cannot be checked."""
    if "<" in pattern or "…" in pattern or "..." in pattern:
        return None
    results = [pattern]
    while any("{" in item for item in results):
        grown = []
        for item in results:
            match = re.search(r"\{([^{}]*)\}", item)
            if not match:
                grown.append(item)
                continue
            for option in match.group(1).split(","):
                grown.append(item[: match.start()] + option + item[match.end():])
        results = grown
    return results


def path_exists(candidate, base):
    import glob
    candidate = candidate.rstrip("/")
    for origin in (ROOT, base):
        full = os.path.join(origin, candidate)
        if os.path.lexists(full) or glob.glob(full, recursive=True):
            return True
    # A path given relative to "its project" (`Internal/Logging.cs`) must exist under some folder.
    if not candidate.startswith((".", "/")) and "*" not in candidate:
        return bool(glob.glob(os.path.join(ROOT, "*", "**", candidate), recursive=True))
    return False


def main():
    words, names, namespaces, quoted = repository_words()
    findings = []
    checked = {"paths": 0, "identifiers": 0, "commands": 0, "links": 0, "skills": 0}

    def word_known(word):
        if word in ALLOWED or word in words or word in names:
            return True
        return len(word) < 4 or word.isdigit()

    for file in instruction_files():
        rel = os.path.relpath(file, ROOT).replace(os.sep, "/")
        base = os.path.dirname(file)
        text = read(file)

        for target in re.findall(r"\]\(([^)#]+)(?:#[^)]*)?\)", text):
            if "://" in target:
                continue
            checked["links"] += 1
            if not path_exists(target, base):
                findings.append(f"{rel}: link target does not exist: {target}")

        in_fence = False
        skill_names = set(os.listdir(SKILLS))
        for number, line in enumerate(text.splitlines(), 1):
            if line.lstrip().startswith("```"):
                in_fence = not in_fence
                continue
            if in_fence:
                spans = [line.strip()] if COMMAND.search(line) else []
                for span in spans:
                    checked["commands"] += 1
                    for token in span.split():
                        if re.search(r"\.(csproj|sh|mjs|py|slnx|sln)$", token) and "<" not in token:
                            if not path_exists(token, base):
                                findings.append(f"{rel}:{number}: command names a missing file: {token}")
                continue

            for span in re.findall(r"`([^`]+)`", line):
                span = span.strip()
                if HEX.match(span):
                    checked["identifiers"] += 1
                    if span not in words:
                        findings.append(f"{rel}:{number}: opcode value not found in the tree: {span}")
                    continue
                if " " in span and COMMAND.search(span):
                    checked["commands"] += 1
                    for token in span.split():
                        if re.search(r"\.(csproj|sh|mjs|py|slnx|sln)$", token) and "<" not in token:
                            if not path_exists(token, base):
                                findings.append(f"{rel}:{number}: command names a missing file: {token}")
                    continue
                if " " not in span and PROJECT.match(span):
                    checked["identifiers"] += 1
                    if span not in names and span not in namespaces:
                        findings.append(f"{rel}:{number}: no project, folder or namespace of this name: {span}")
                    continue
                if " " not in span and not span.startswith(("-", "@", "http", "/")):
                    first = span.split("/")[0]
                    if "/" in span and (FILE_NAME.search(span) or os.path.lexists(os.path.join(ROOT, first)) or os.path.lexists(os.path.join(base, first))):
                        options = expand(span)
                        for option in options or []:
                            checked["paths"] += 1
                            if not path_exists(option, base):
                                findings.append(f"{rel}:{number}: path does not exist: {option}")
                        continue
                    if "/" not in span and FILE_NAME.search(span) and "<" not in span:
                        checked["paths"] += 1
                        pattern = "*" + span if span.startswith(".") and span not in names else span
                        if span not in ALLOWED_FILES and span not in quoted and not any(fnmatch.fnmatch(name, pattern) for name in names):
                            findings.append(f"{rel}:{number}: no file of this name in the tree: {span}")
                        continue
                partial = bool(re.search(r"<[^>]*>|\*|\.\.\.", span))
                for word in IDENT.findall(re.sub(r"<[^>]*>", " ", span)):
                    checked["identifiers"] += 1
                    if word in skill_names or (partial and any(word in known for known in words)):
                        continue
                    if not word_known(word) and not all(word_known(part) for part in word.split("-")):
                        findings.append(f"{rel}:{number}: `{span}` names something not found in the tree: {word}")

    listed = set(re.findall(r"\| `([a-z0-9-]+)` \|", read(os.path.join(ROOT, "AGENTS.md"))))
    present = set()
    for name in sorted(os.listdir(SKILLS)):
        skill = os.path.join(SKILLS, name, "SKILL.md")
        if not os.path.isfile(skill):
            findings.append(f".agents/skills/{name}: no SKILL.md")
            continue
        present.add(name)
        checked["skills"] += 1
        text = read(skill)
        match = re.match(r"---\n(.*?)\n---\n", text, re.S)
        if not match:
            findings.append(f".agents/skills/{name}/SKILL.md: no front matter")
            continue
        front = match.group(1)
        declared = re.search(r"^name:\s*(\S+)\s*$", front, re.M)
        if not declared or declared.group(1) != name or not re.fullmatch(r"[a-z0-9]+(-[a-z0-9]+)*", name) or len(name) > 64:
            findings.append(f".agents/skills/{name}/SKILL.md: name must equal the folder name")
        described = re.search(r"^description:\s*>-\n((?:[ \t]+.*\n?)+)", front + "\n", re.M)
        description = " ".join(part.strip() for part in described.group(1).splitlines()) if described else ""
        if not 40 <= len(description) <= 1024:
            findings.append(f".agents/skills/{name}/SKILL.md: description length {len(description)} is outside 40..1024")
        if "<" in description or ">" in description:
            findings.append(f".agents/skills/{name}/SKILL.md: description contains an angle bracket")
        if text.count("\n") > 500:
            findings.append(f".agents/skills/{name}/SKILL.md: longer than 500 lines")
    for name in sorted(present - listed):
        findings.append(f"AGENTS.md: skill `{name}` has no row in the skills table")
    for name in sorted(listed - present):
        findings.append(f"AGENTS.md: the skills table names `{name}`, which does not exist")

    link = os.path.join(ROOT, ".claude", "skills")
    if os.path.islink(link) and os.path.realpath(link) != os.path.realpath(SKILLS):
        findings.append(".claude/skills does not point to .agents/skills")

    # A checker that scanned nothing proves nothing.
    for kind in ("skills", "paths", "identifiers", "commands"):
        if checked[kind] == 0:
            findings.append(f"nothing to check: 0 {kind} found, so the instruction files are missing or empty")

    for finding in findings:
        print(finding)
    summary = ", ".join(f"{count} {kind}" for kind, count in checked.items())
    print(f"checked {len(instruction_files())} files: {summary}; {len(findings)} finding(s)")
    return 1 if findings else 0


if __name__ == "__main__":
    sys.exit(main())
