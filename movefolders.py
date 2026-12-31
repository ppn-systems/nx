#!/usr/bin/env python3
"""Moves source files into other folders and makes namespaces and usings follow. Standard library only.

  movefolders.py --repo R check MAP.tsv         writes nothing; prints ERROR (exit 1) and WARN lines
  movefolders.py --repo R move  MAP.tsv         only `git mv` (commit this alone: every file is a 100% rename)
  movefolders.py --repo R edit  MAP.tsv         namespaces, usings, xmlns, names, paths (the second commit)
  movefolders.py --repo R fix   build.log ...   after a failed `dotnet build`: removes the usings it calls unnecessary
                                                and adds the ones it misses; repeat build + fix until green
  movefolders.py --repo R folders [N]           folders with more than N (default 20) source files

MAP.tsv: old path <TAB> new folder or new path, from the repository root; '#' starts a comment. Companions (.axaml.cs,
.razor.cs, .razor.css ...) follow their main file when the map does not name them.
"""

import argparse
import os
import re
import subprocess
import sys
from collections import Counter, defaultdict

KEYWORDS = set("""abstract as base bool break byte case catch char checked class const continue decimal default delegate do
double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is
lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed
short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using
virtual void volatile while and or not when with where async await yield file required partial var get set init nameof
""".split())
# After one of these a name is a type or an expression, never the name that is being declared.
NOT_A_TYPE_BEFORE = KEYWORDS - set("bool byte char decimal double float int long object sbyte short string uint ulong ushort void var".split())
ID = re.compile(r"[A-Za-z_]\w*")
DOTTED = re.compile(r"(?<![\w.])[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+")
NAMESPACE = re.compile(r"^namespace\s+([\w.]+)\s*;", re.M)
USING = re.compile(r"^using[ \t]+([\w.]+);[^\n]*\n", re.M)
TYPE = re.compile(r"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+([A-Za-z_]\w*)|\bdelegate\s+[\w.<>?,\[\]\s]+?\s([A-Za-z_]\w*)\s*(?:<[^>]*>)?\s*\(")
EXTENSION = re.compile(r"\b([A-Za-z_]\w*)\s*(?:<[^>()]*>)?\s*\(\s*(?:\[[^\]]*\]\s*)?this\s")
TEXT = (".cs .razor .axaml .md .csproj .props .targets .xml .json .yml .yaml .py .sh .ps1 .slnx .txt .mjs .js .css "
        ".html .Dockerfile .editorconfig .conf .template").split()
SOURCE = (".cs", ".razor", ".axaml")
SKIPPED = ("docs/execution/",)  # frozen history of prompts
FROZEN = (("contracts/", "the golden wire files, the C2S bounds file and the namespace test name every type"),
          ("server/Nx.Infrastructure/Migrations/Scripts/", "the folder is part of the resource name, the order and the recorded version"))


# ------------------------------------------------------------------------------------------------ reading C#

LEX = re.compile(r'//[^\n]*|/\*.*?\*/|(?P<raw>(?P<d1>\$*)(?P<q>"{3,}))|(?P<str>(?P<p>\$@|@\$|\$|@)?")|\'(?:\\.|[^\'\\\n])+\'', re.S)
CREF = re.compile(r'(?:cref|langword)="([^"]*)"')


def blank(text):
    return re.sub(r"[^\n]", " ", text)


def holes(text, width):
    """An interpolated string's text with everything but the holes blanked."""
    out, at, depth, start = [], 0, 0, 0
    opened, closed = "{" * width, "}" * width
    while at < len(text):
        if depth == 0:
            if width == 1 and text.startswith("{{", at):
                out.append("  "); at += 2
            elif text.startswith(opened, at) and not text.startswith(opened + "{", at):
                depth, start = 1, at + width; out.append(" " * width); at += width
            else:
                out.append("\n" if text[at] == "\n" else " "); at += 1
        else:
            if text[at] == "{": depth += 1
            elif text[at] == "}":
                depth -= 1
                if depth == 0:
                    out.append(masked(text[start:at])); out.append(" " * min(width, len(text) - at)); at += width
                    continue
            at += 1
    if depth:
        out.append(blank(text[start:]))
    return "".join(out)[:len(text)].ljust(len(text))


def end_of_string(text, at, prefix):
    verbatim, interpolated, depth = "@" in prefix, "$" in prefix, 0
    while at < len(text):
        char = text[at]
        if depth == 0:
            if char == "\\" and not verbatim: at += 2; continue
            if char == '"':
                if verbatim and text.startswith('""', at): at += 2; continue
                return at
            if interpolated and char == "{":
                if text.startswith("{{", at): at += 2; continue
                depth = 1
        elif char == "{": depth += 1
        elif char == "}": depth -= 1
        elif char == '"':
            inner = re.search(r"[$@]*$", text[max(0, at - 2):at])[0]
            at = end_of_string(text, at + 1, inner)
        at += 1
    return len(text)


def masked(text):
    """The same length with comments and strings blanked; the holes of $"" and the cref of doc comments stay."""
    out, at = [], 0
    while True:
        found = LEX.search(text, at)
        if not found:
            out.append(text[at:]); return "".join(out)
        out.append(text[at:found.start()])
        whole = found[0]
        if found["raw"]:
            end = text.find(found["q"], found.end())
            end = len(text) if end < 0 else end
            body, stop = text[found.end():end], min(len(text), end + len(found["q"]))
            out.append(blank(whole)); out.append(holes(body, len(found["d1"])) if found["d1"] else blank(body)); out.append(" " * (stop - end))
            at = stop
        elif found["str"]:
            end = end_of_string(text, found.end(), found["p"] or "")
            body = text[found.end():end]
            out.append(blank(whole)); out.append(holes(body, 1) if "$" in (found["p"] or "") else blank(body)); out.append(" " if end < len(text) else "")
            at = end + 1
        else:
            if whole.startswith("///"):
                kept = list(blank(whole))
                for cref in CREF.finditer(whole):
                    kept[cref.start(1):cref.end(1)] = re.sub(r"[{}]", " ", cref[1])
                whole = "".join(kept)
                out.append(whole)
            else:
                out.append(blank(whole))
            at = found.end()


def uses(code):
    """(simple names used where a type can stand, names used after a dot, simple names followed by a dot)"""
    names, members, roots = set(), set(), set()
    for found in ID.finditer(code):
        name = found[0]
        if name in KEYWORDS: continue
        before = code[max(0, found.start() - 40):found.start()].rstrip()
        after = code[found.end():found.end() + 40].lstrip()
        if before.endswith(".") and not before.endswith(".."):
            members.add(name); continue
        if after.startswith(":") and not after.startswith("::"):
            word = re.search(r"\w+$", before)  # a named argument or a label, unless a pattern
            if not word or word[0] not in ("case", "or", "and", "is", "not"): continue
        if after.startswith("=") and not after.startswith(("==", "=>")): continue
        if re.match(r"[({;,)=]", after):
            word = re.search(r"(\w+)$|[>?\]]$", before)
            if word and (not word[1] or word[1] not in NOT_A_TYPE_BEFORE) and not (before.endswith("?") and after[0] in "(,)"): continue
        names.add(name)
        if after.startswith("."): roots.add(name)
    return names, members, roots


def declared(code):
    """Top-level type names of a file with a file-scoped namespace."""
    out, depth, at = [], 0, 0
    for found in re.finditer(r"[{}]|" + TYPE.pattern, code):
        if found[0] == "{": depth += 1
        elif found[0] == "}": depth -= 1
        elif depth == 0:
            name = found[1] or found[2]
            if name and name not in KEYWORDS: out.append(name)
    return list(dict.fromkeys(out))


# ------------------------------------------------------------------------------------------------ the repository

class File:
    def __init__(self, repo, old, new):
        self.old, self.new = old, new
        self.at = new if os.path.isfile(os.path.join(repo, new)) else old
        with open(os.path.join(repo, self.at), encoding="utf-8", newline="") as file:
            self.text = file.read()
        self.first = self.text
        self.kind = os.path.splitext(new)[1]
        self.types, self.extensions, self.old_ns, self.new_ns = [], set(), None, None


class Repo:
    def __init__(self, root, moves):
        self.root = root
        listed = subprocess.run(["git", "-C", root, "ls-files", "-co", "--exclude-standard", "-z"], capture_output=True, check=True).stdout.decode()
        paths = {path for path in listed.split("\0") if path and os.path.isfile(os.path.join(root, path))}
        self.back = {new: old for old, new in moves.items()}
        self.moves = moves
        self.projects = sorted((p for p in paths if p.endswith(".csproj")), key=len, reverse=True)
        self.files = {}
        for path in sorted(paths):
            if not (path.endswith(tuple(TEXT)) or "/" not in path or "Dockerfile" in path) or path.endswith((".slnx", ".sln")): continue
            old = self.back.get(path, path)
            try:
                self.files[old] = File(root, old, moves.get(old, path))
            except UnicodeDecodeError:
                continue
        self.index()

    def project(self, path):
        return next((p for p in self.projects if path.startswith(os.path.dirname(p) + "/")), None)

    def folder_ns(self, path):
        project = self.project(path)
        if not project: return None
        inner = os.path.dirname(path)[len(os.path.dirname(project)) + 1:]
        return ".".join([os.path.basename(project)[:-7]] + [part for part in inner.split("/") if part])

    def index(self):
        self.types = defaultdict(list)        # simple name -> [(old ns, new ns, file)]
        self.ext = defaultdict(list)
        for file in self.files.values():
            if file.kind == ".cs":
                file.code = masked(file.text)
                found = NAMESPACE.search(file.code)
                file.old_ns = file.new_ns = found[1] if found else None
                if found:
                    file.types = declared(file.code[found.end():])
                    file.extensions = set(EXTENSION.findall(file.code))
                moved = file.old != file.new
                if moved and found:
                    was, now = self.folder_ns(file.old), self.folder_ns(file.new)
                    # A namespace deeper than the folder (…Abstractions) keeps its tail.
                    file.new_ns = now + file.old_ns[len(was):] if file.old_ns == was or file.old_ns.startswith(was + ".") else file.old_ns
            elif file.kind == ".razor" and not os.path.basename(file.old).startswith("_"):
                file.old_ns, file.new_ns = self.folder_ns(file.old), self.folder_ns(file.new)
                file.types = [os.path.basename(file.old)[:-6]]
            elif file.kind == ".axaml":
                found = re.search(r'x:Class="([\w.]+)\.(\w+)"', file.text)
                if found:
                    file.old_ns = found[1]
                    file.new_ns = self.folder_ns(file.new) if file.old != file.new else found[1]
            for name in file.types: self.types[name].append((file.old_ns, file.new_ns, file))
            for name in file.extensions: self.ext[name].append((file.old_ns, file.new_ns, file))
        self.full = {}                        # old full name -> new full name, moved types only
        for name, entries in self.types.items():
            for old, new, _ in entries:
                if old and old != new: self.full[f"{old}.{name}"] = f"{new}.{name}"
        self.old_ns = {f.old_ns for f in self.files.values() if f.old_ns}
        self.new_ns = {f.new_ns for f in self.files.values() if f.new_ns}

    def imports(self, file):
        """The @using of the _Imports.razor files that a .razor file sees."""
        found, folder, stop = set(), os.path.dirname(file.old), os.path.dirname(self.project(file.old) or "")
        while folder.startswith(stop) and stop:
            above = self.files.get(folder + "/_Imports.razor")
            if above: found |= set(re.findall(r"^@using\s+([\w.]+)\s*$", above.first, re.M))
            folder = os.path.dirname(folder)
        return found


def chain(namespace):
    parts = (namespace or "").split(".")
    return [".".join(parts[:end]) for end in range(len(parts), 0, -1)] if namespace else []


# ------------------------------------------------------------------------------------------------ the map

def read_map(repo, path):
    listed = subprocess.run(["git", "-C", repo, "ls-files", "-z"], capture_output=True, check=True).stdout.decode().split("\0")
    known, moves, errors = set(listed), {}, []
    with open(path, encoding="utf-8") as file:
        for number, line in enumerate(file, 1):
            line = line.split("#")[0].rstrip("\n")
            if not line.strip(): continue
            cells = [cell.strip().strip("/") for cell in line.split("\t")]
            if len(cells) < 2: errors.append(f"{path}:{number}: no tab"); continue
            old, new = cells[0], cells[1]
            if os.path.basename(new) != os.path.basename(old): new = new + "/" + os.path.basename(old)
            if old in moves: errors.append(f"{path}:{number}: {old} is named twice")
            if old not in known and new not in known: errors.append(f"{path}:{number}: there is no {old}"); continue
            if old != new: moves[old] = new
    for old, new in list(moves.items()):      # companions
        stem = old.rsplit(".", 1)[0] if old.endswith((".axaml", ".razor")) else None
        for path in known if stem else ():
            if path.startswith(old + ".") and path not in moves: moves[path] = os.path.dirname(new) + "/" + os.path.basename(path)
    twice = [new for new, count in Counter(moves.values()).items() if count > 1]
    errors += [f"two files go to {new}" for new in twice]
    errors += [f"{new} exists already" for old, new in moves.items() if new in known and old in known and new not in moves]
    return moves, errors


def check(repo, moves):
    errors, warnings = [], []
    for old, new in moves.items():
        errors += [f"{old}: frozen, {why}" for prefix, why in FROZEN if old.startswith(prefix)]
        if repo.project(old) != repo.project(new): errors.append(f"{old}: goes to another project")
        if old.endswith("_Imports.razor") or old.endswith(".csproj"): errors.append(f"{old}: moves the meaning of its folder")
        for main in (old[:-3], ) if old.endswith((".axaml.cs", ".razor.cs")) else ():
            if main in repo.files and os.path.dirname(moves.get(main, main)) != os.path.dirname(new): errors.append(f"{old}: apart from {main}")
    for file in repo.files.values():          # LayerDependencyTests.AllClientInterfaces_LiveStrictlyInAbstractionsNamespaces
        if file.kind == ".cs" and file.old_ns != file.new_ns and file.old.split("/")[0] in ("socket", "ui", "app", "installer", "wasm"):
            if file.new_ns and not file.new_ns.endswith(".Abstractions") and any(re.search(rf"\binterface\s+{name}\b", file.code) for name in file.types):
                errors.append(f"{file.old}: a client interface must stay in a namespace that ends with .Abstractions, not {file.new_ns}")
    # A partial type has one namespace; two types cannot meet.
    for name, entries in repo.types.items():
        by_old, by_new = defaultdict(set), defaultdict(set)
        for old, new, file in entries:
            by_old[old, repo.project(file.old)].add(new); by_new[new, repo.project(file.old)].add(old)
        errors += [f"{old}.{name}: its parts go to {', '.join(sorted(map(str, to)))}" for (old, _), to in by_old.items() if len(to) > 1]
        errors += [f"{new}.{name}: two types of this name meet" for (new, _), of in by_new.items() if len(of) > 1]
    changed = {f.new_ns for f in repo.files.values() if f.new_ns and f.new_ns != f.old_ns}
    fulls = {f"{new}.{name}" for name, entries in repo.types.items() for _, new, _ in entries}
    every = {part for ns in repo.new_ns for part in chain(ns)}
    before = {part for ns in repo.old_ns for part in chain(ns)}
    errors += [f"namespace {ns} is also a type" for ns in sorted(every & fulls)]
    for ns in sorted(changed):
        if ns.rsplit(".", 1)[-1] in ("System", "Nx", "Microsoft", "Avalonia", "Nalix", "Npgsql", "Xunit"): errors.append(f"namespace {ns}: hides a root namespace")
        if not re.fullmatch(r"[A-Za-z_]\w*(\.[A-Za-z_]\w*)*", ns): errors.append(f"namespace {ns}: not an identifier")
    # A segment of a namespace beside a file's own hides a type of that name that the file gets from a using.
    children = defaultdict(set); children_before = defaultdict(set)
    for ns in every:
        if "." in ns: children[ns.rsplit(".", 1)[0]].add(ns.rsplit(".", 1)[1])
    for ns in before:
        if "." in ns: children_before[ns.rsplit(".", 1)[0]].add(ns.rsplit(".", 1)[1])
    hidden = defaultdict(list)
    for file in repo.files.values():
        if not file.new_ns or file.kind not in (".cs", ".razor"): continue
        names, _, roots = uses(file.code if file.kind == ".cs" else file.text)
        own, seen_before = set(file.types), {(ns, s) for ns in chain(file.old_ns) for s in children_before[ns]}
        body = file.code if file.kind == ".cs" else file.text
        visible = None
        for ns in chain(file.new_ns):
            for segment in children[ns] & names - own:
                if (ns, segment) in seen_before: continue
                if visible is None:
                    visible = set(re.findall(r"^@?using\s+([\w.]+)", body, re.M)) | set(chain(file.old_ns)) | (repo.imports(file) if file.kind == ".razor" else set())
                known = any(e[0] in visible for e in repo.types.get(segment, ()))
                # A property, parameter or local of the file wins over the namespace.
                if not known and re.search(rf"[\w>?\]]\s+{segment}\s*(=|;|,|\)|{{|=>)", body): continue
                hidden[f"{ns}.{segment}", known].append((file.new, segment in roots))
    for (ns, known), places in sorted(hidden.items()):
        text = f"namespace {ns} {'hides a type that is in use' if known else 'may hide a name'} in {len(places)} file(s), first {places[0][0]}"
        (errors if known else warnings).append(text)
    split = {os.path.dirname(old) for old in moves}
    for folder in sorted(split):
        stay = [p for p in repo.files if os.path.dirname(p) == folder and p not in moves and p.endswith(SOURCE)]
        if stay: warnings.append(f"{folder}: {len(stay)} file(s) stay: {', '.join(os.path.basename(p) for p in stay[:6])}{' ...' if len(stay) > 6 else ''}")
    sizes = Counter(os.path.dirname(f.new) for f in repo.files.values() if f.new.endswith(SOURCE))
    warnings += [f"{folder}: {sizes[folder]} files" for folder in sorted({os.path.dirname(new) for new in moves.values()}) if sizes[folder] > 20]
    return errors, warnings


# ------------------------------------------------------------------------------------------------ editing

def order(name):
    return (not (name == "System" or name.startswith("System.")), name.lower(), name)


def add_using(text, namespace):
    line = f"using {namespace};\n"
    first = NAMESPACE.search(text)
    head = text[:first.start()] if first else text
    plain = list(USING.finditer(head))
    if any(found[1] == namespace for found in plain): return text
    if not plain:
        at = re.search(r"^(using |\[assembly|namespace )", text, re.M)
        at = at.start() if at else 0
        return text[:at] + line + ("" if text.startswith("using ", at) else "\n") + text[at:]
    after = next((found.start() for found in plain if order(found[1]) > order(namespace)), plain[-1].end())
    return text[:after] + line + text[after:]


def drop_using(text, namespace):
    first = NAMESPACE.search(text)
    end = first.start() if first else len(text)
    head = re.sub(rf"^using[ \t]+{re.escape(namespace)};[^\n]*\n", "", text[:end], flags=re.M)
    if head != text[:end] and not re.search(r"^using ", head, re.M): head = re.sub(r"\n{3,}", "\n\n", head)
    return head + text[end:]


def replace_names(repo, text, own_old_ns):
    """Full names of moved types, and names qualified by the end of a namespace (Models.Thing)."""
    def one(found):
        parts = found[0].split(".")
        for end in range(len(parts), 1, -1):
            new = repo.full.get(".".join(parts[:end]))
            if new: return ".".join([new, *parts[end:]])
        for end in range(1, len(parts)):      # Components.Thing seen from Nx.Web
            if parts[end] in repo.types and own_old_ns:
                for above in chain(own_old_ns):
                    new = repo.full.get(".".join([above, *parts[:end + 1]]))
                    if new:
                        short = new[len(above) + 1:] if new.startswith(above + ".") else new
                        return ".".join([short, *parts[end + 1:]])
        return found[0]
    return DOTTED.sub(one, text)


PATHLIKE = re.compile(r"[\w.\-/\\]+\.\w+")


def path_table(moves):
    table = defaultdict(set)
    for old, new in moves.items():
        parts, now = old.split("/"), new.split("/")
        for skip in range(len(parts) - 1):
            if parts[:skip] == now[:skip]: table["/".join(parts[skip:])].add("/".join(now[skip:]))
    return {old: new.pop() for old, new in table.items() if len(new) == 1}


def replace_paths(table, text):
    def one(found):
        whole = found[0]
        parts = whole.replace("\\", "/").split("/")
        for skip in range(len(parts) - 1):
            new = table.get("/".join(parts[skip:]))
            if new:
                slash = "\\" if "\\" in whole else "/"
                return slash.join(parts[:skip] + new.split("/"))
        return whole
    return PATHLIKE.sub(one, text)


def edit_axaml(repo, file, notes):
    text = file.text
    text = re.sub(r'(x:Class=")([\w.]+)(")', lambda f: f[1] + repo.full.get(f[2], f[2]) + f[3], text)
    declared_prefixes = list(re.finditer(r'xmlns:(\w+)="(clr-namespace|using):([\w.]+)((?:;assembly=[\w.]+)?)"', text))
    by_ns = {(found[3], found[4]): found[1] for found in declared_prefixes}
    taken = {found[1] for found in declared_prefixes} | {"x", "d", "mc"}
    for found in declared_prefixes:
        prefix, how, namespace, assembly = found.groups()
        pattern = re.compile(rf"(?<![\w:.]){prefix}([:|])([A-Za-z_]\w*)")
        body = re.sub(r'xmlns:\w+="[^"]*"', "", text)
        targets = {}
        for use in pattern.finditer(body):
            targets[use[2]] = repo.full.get(f"{namespace}.{use[2]}", f"{namespace}.{use[2]}").rsplit(".", 1)[0]
        spaces = sorted(set(targets.values()))
        if spaces in ([], [namespace]):
            if not spaces and namespace not in repo.new_ns and namespace in repo.old_ns:   # unused, and names nothing now
                text = re.sub(rf"\s+{re.escape(found[0])}", "", text, count=1)
            continue
        keep = namespace if namespace in spaces else Counter(targets.values()).most_common(1)[0][0]
        if keep != namespace: text = text.replace(found[0], f'xmlns:{prefix}="{how}:{keep}{assembly}"', 1)
        for other in spaces:
            if other == keep: continue
            name = by_ns.get((other, assembly))
            if not name:
                last = other.rsplit(".", 1)[-1]
                name = last[0].lower() + last[1:]
                while name in taken: name += "Parts" if not name.endswith("Parts") else "2"
                taken.add(name); by_ns[other, assembly] = name
                anchor = re.search(rf'([ \t]*)xmlns:{prefix}="[^"]*"', text)
                text = text[:anchor.end()] + "\n" + (anchor[1] or " ") + f'xmlns:{name}="{how}:{other}{assembly}"' + text[anchor.end():]
            text = pattern.sub(lambda use: f"{name}{use[1]}{use[2]}" if targets.get(use[2]) == other else use[0], text)
    return text


def edit(repo, moves):
    notes, table = [], path_table(moves)
    moved_out = {f.old_ns for f in repo.files.values() if f.old_ns and f.old_ns != f.new_ns}
    now_types, now_ext = defaultdict(set), defaultdict(set)
    for name, entries in repo.types.items():
        for _, new, _ in entries: now_types[new].add(name)
    for name, entries in repo.ext.items():
        for _, new, _ in entries: now_ext[new].add(name)
    razor_needs = defaultdict(lambda: defaultdict(set))   # project folder -> namespace -> files

    def needed(file, names, members, visible):
        out = set()
        for name in names:
            for spelled in (name, name + "Attribute"):
                entries = [e for e in repo.types.get(spelled, ()) if e[0] in visible]
                nearest = next((ns for ns in chain(file.old_ns) if any(e[0] == ns for e in entries)), None)
                out |= {e[1] for e in entries if nearest is None or e[0] == nearest}
        for name in members: out |= {e[1] for e in repo.ext.get(name, ()) if e[0] in visible}
        return out

    for file in repo.files.values():
        if file.old.startswith(SKIPPED): continue
        if file.kind == ".cs":
            names, members, _ = uses(re.sub(r"^using [^\n]*", "", file.code, flags=re.M))
            head = file.code[:NAMESPACE.search(file.code).start()] if file.old_ns else file.code
            usings = {found[1] for found in USING.finditer(head)}
            wanted = needed(file, names, members, usings | set(chain(file.old_ns)))
            text = file.text
            if file.old_ns != file.new_ns:
                text = NAMESPACE.sub(lambda f: f"namespace {file.new_ns};", text, count=1)
            text = replace_names(repo, text, file.old_ns)
            seen = set(chain(file.new_ns))
            if usings & moved_out or file.old_ns != file.new_ns or wanted - usings - seen:
                for namespace in wanted - seen - usings: text = add_using(text, namespace)
                for namespace in usings:
                    # A partially known namespace (generated types) is left to the compiler.
                    gone = namespace in moved_out and namespace not in wanted
                    if gone or (namespace in seen and file.old_ns != file.new_ns): text = drop_using(text, namespace)
        elif file.kind == ".razor":
            text = replace_names(repo, file.text, file.old_ns)
            if not os.path.basename(file.old).startswith("_"):
                stripped = re.sub(r"@\*.*?\*@", "", file.text, flags=re.S)
                names, members, _ = uses(stripped)
                own = set(re.findall(r"^@using\s+([\w.]+)\s*$", file.text, re.M))
                visible = own | repo.imports(file) | set(chain(file.old_ns))
                for namespace in needed(file, names, members, visible) - visible - set(chain(file.new_ns)):
                    razor_needs[os.path.dirname(repo.project(file.old))][namespace].add(file.new)
        elif file.kind == ".axaml":
            text = edit_axaml(repo, file, notes)
        else:
            text = replace_names(repo, file.text, None)
        file.text = replace_paths(table, text)

    for project, spaces in razor_needs.items():
        imports = repo.files.get(project + "/_Imports.razor")
        if not imports: notes.append(f"{project}: no _Imports.razor for {', '.join(spaces)}"); continue
        for namespace in sorted(spaces, reverse=True):
            line = f"@using {namespace}\n"
            above = next((ns for ns in chain(namespace)[1:] if f"@using {ns}\n" in imports.text), None)
            imports.text = imports.text.replace(f"@using {above}\n", f"@using {above}\n{line}", 1) if above else imports.text.rstrip("\n") + "\n" + line
        for namespace in re.findall(r"^@using\s+(Nx\.[\w.]+)\s*$", imports.text, re.M):
            if namespace in moved_out and namespace not in repo.new_ns: imports.text = imports.text.replace(f"@using {namespace}\n", "")

    changed = 0
    for file in repo.files.values():
        if file.text != file.first:
            changed += 1
            with open(os.path.join(repo.root, file.at), "w", encoding="utf-8", newline="") as out: out.write(file.text)
    # What only a reader can decide: a file name, a folder or a namespace that a string or a document still spells.
    folders = {os.path.dirname(old) for old in moves}
    tails = {tuple(folder.split("/")[-2:]) for folder in folders}
    bases = {os.path.basename(old) for old in moves}
    known = {f"{new}.{name}" for name, entries in repo.types.items() for _, new, _ in entries} | repo.new_ns
    arrived = {"/".join(new.split("/")[skip:]) for new in moves.values() for skip in range(new.count("/"))}
    for file in repo.files.values():
        if file.old.startswith(SKIPPED): continue
        for number, line in enumerate(file.text.split("\n"), 1):
            why = None
            if file.kind in SOURCE and '"' not in line: continue
            named = re.findall(r"[\w.\-/\\]+\.(?:axaml\.cs|razor\.cs|cs|razor|axaml)\b", line)
            if any(os.path.basename(m.replace("\\", "/")) in bases and m.replace("\\", "/") not in arrived for m in named): why = "file name"
            if any(re.search(re.escape(folder) + r"(?![\w/.])", line) for folder in folders): why = "folder"
            if "Path.Combine" in line and any(f'"{b}"' in line for _, b in tails if _): why = "Path.Combine"
            if '"' in line and "Nx." in line:
                for name in re.findall(r"(?<![\w./\\])Nx(?:\.\w+)+", line):
                    if any(ns in moved_out for ns in chain(name)) and not any(part in known for part in chain(name)): why = "namespace"
            if why: notes.append(f"look ({why}) {file.new}:{number}: {line.strip()[:170]}")
    print(f"{len(moves)} files moved, {changed} files edited")
    return notes


# ------------------------------------------------------------------------------------------------ after a build

PROBLEM = re.compile(r"^\s*(/[^()\n]+)\((\d+),(\d+)\): error (\w+): ([^\n]*)", re.M)


def fix(root, logs):
    repo = Repo(root, {})
    found = set()
    for log in logs:
        with open(log, encoding="utf-8", errors="replace") as file: found |= set(PROBLEM.findall(file.read()))
    drop, add, left = defaultdict(set), defaultdict(set), []
    for path, line, column, code, message in sorted(found):
        relative = os.path.relpath(path, root)
        file = repo.files.get(relative)
        if not file: left.append(f"{relative}({line}): {code} {message}"); continue
        lines = file.text.split("\n")
        if code == "IDE0005" and re.match(r"@?using ", lines[int(line) - 1]): drop[relative].add(int(line)); continue
        name = re.search(r"'(?:[^']*\.)?([A-Za-z_]\w*)(?:<[^']*>)?(?:\([^']*\))?'", message) if code in ("CS0246", "CS0103", "CS1574", "CS0234") else None
        if code == "CS1061": name = re.search(r"definition for '(\w+)'", message)
        if code == "RZ10012": name = re.search(r"name '(\w+)'", message)
        if name:
            table = repo.ext if code == "CS1061" else repo.types
            spaces = {e[1] for spelled in (name[1], name[1] + "Attribute") for e in table.get(spelled, ())}
            if len(spaces) == 1: add[relative].add(spaces.pop()); continue
        left.append(f"{relative}({line},{column}): {code} {message}")
    for relative in sorted(set(drop) | set(add)):
        file = repo.files[relative]
        # The analyzer names the first of a run of unnecessary usings; the next build names what is left.
        lines = file.text.split("\n")
        file.text = "\n".join(line for number, line in enumerate(lines, 1) if number not in drop[relative])
        for namespace in add[relative]:
            if file.kind == ".cs": file.text = add_using(file.text, namespace)
            else:
                imports = os.path.join(root, os.path.dirname(repo.project(relative)), "_Imports.razor")
                with open(imports, encoding="utf-8") as source: text = source.read()
                if f"@using {namespace}\n" not in text:
                    with open(imports, "w", encoding="utf-8") as out: out.write(text.rstrip("\n") + f"\n@using {namespace}\n")
        with open(os.path.join(root, relative), "w", encoding="utf-8", newline="") as out: out.write(file.text)
    print(f"removed {sum(map(len, drop.values()))} using(s), added {sum(map(len, add.values()))}, left {len(left)}")
    return left


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--repo", required=True)
    parser.add_argument("command", choices=["check", "move", "edit", "fix", "folders"])
    parser.add_argument("arguments", nargs="*")
    options = parser.parse_args()
    root = os.path.abspath(options.repo)
    if options.command == "fix":
        left = fix(root, options.arguments)
        print("\n".join(left)); return 1 if left else 0
    if options.command == "folders":
        limit = int(options.arguments[0]) if options.arguments else 20
        listed = subprocess.run(["git", "-C", root, "ls-files"], capture_output=True, text=True, check=True).stdout.splitlines()
        every = set(listed)                   # a view and its code-behind count once
        for folder, count in Counter(os.path.dirname(p) for p in listed if p.endswith(SOURCE) and p[:-3] not in every).most_common():
            if count > limit: print(count, folder, sep="\t")
        return 0
    moves, errors = read_map(root, options.arguments[0])
    repo = Repo(root, moves)
    if not errors:
        found, warnings = check(repo, moves); errors += found
        if options.command == "check": print("\n".join("WARN " + w for w in warnings))
    if errors:
        print("\n".join("ERROR " + e for e in errors)); return 1
    if options.command == "move":
        for old, new in moves.items():
            if not os.path.isfile(os.path.join(root, old)): continue
            os.makedirs(os.path.dirname(os.path.join(root, new)), exist_ok=True)
            subprocess.run(["git", "-C", root, "mv", old, new], check=True)
        print(f"{len(moves)} files moved. Commit now, before edit.")
    if options.command == "edit":
        absent = [new for new in moves.values() if not os.path.isfile(os.path.join(root, new))]
        if absent: print(f"ERROR run move first: there is no {absent[0]}"); return 1
        print("\n".join(edit(repo, moves)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
