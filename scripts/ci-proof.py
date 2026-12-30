#!/usr/bin/env python3
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
"""Says whether a push to master has to run the tests, or whether its pull requests already did.

Usage: python3 -I scripts/ci-proof.py --ignore <regex> --linked <regex> --changed <file>
       python3 -I scripts/ci-proof.py --ignore <regex> --linked <regex> --commits <sha> ...

The base of a push is the head of the newest finished, not cancelled run of ci.yml on master (push, schedule or by
hand). That run has to be green, and every commit after it documentation (only files that run no test) or proven: the
tree of the commit is the tree of a merged pull request's head, which held the commit's parent and whose own CI run is
green. GitHub's records of the pull request and of the run are asked, never anything a run wrote itself.

Prints "mode=all", "mode=documentation" or "mode=proven" (what the pushed commit is) and "deploy_workflows=true" or
"false" (a documentation commit changed a deploy workflow) on stdout, writes the files changed since the base to
--changed, and says for every commit after the base what proves it on stderr. Whatever cannot be read gives
"mode=all". With --commits it only says that for the given commits, on stdout.

The environment gives GITHUB_REPOSITORY and, for gh, GH_TOKEN. No title, branch name or other text of a pull request
is printed, and none reaches a shell.
"""

import argparse
import json
import os
import re
import subprocess
import sys
import time
import urllib.parse

BRANCH = "master"
WORKFLOW = ".github/workflows/ci.yml"
BASE_EVENTS = ("push", "schedule", "workflow_dispatch")
RETARGETED = ("base_ref_changed", "automatic_base_change_succeeded")
DEPLOY_WORKFLOWS = (".github/workflows/deploy.yml", ".github/workflows/deploy-admin.yml")
# A change to what decides or runs the tests is tested by running them all.
ALWAYS_ALL = re.compile(
    r"^(\.github/workflows/ci\.yml|\.github/actions/.*|scripts/ci-[^/]*\.py|scripts/test-in-parts\.py"
    r"|Directory\.Packages\.props|nuget\.config|global\.json)$"
)
# GitHub links a new commit to its pull request a moment after the push.
WAIT_STEP_SECONDS = 10


class Unproven(Exception):
    """The condition a commit does not meet."""


class GitHub:
    def __init__(self, repository, wait_seconds):
        self.repository = repository
        self.wait_left = wait_seconds

    def get(self, path):
        """One GET. An error or an answer that is not JSON raises."""
        done = subprocess.run(
            ["gh", "api", f"repos/{self.repository}/{path}"], capture_output=True, text=True, timeout=60, check=False
        )
        if done.returncode != 0:
            raise RuntimeError(f"gh api {path.split('?')[0]} ended with {done.returncode}")
        return json.loads(done.stdout)

    def pages(self, path):
        """Every entry of a list. A page shorter than it may be is the last."""
        entries = []
        for page in range(1, 11):
            answer = self.get(f"{path}{'&' if '?' in path else '?'}per_page=100&page={page}")
            if not isinstance(answer, list):
                raise RuntimeError("a list was expected")
            entries += answer
            if len(answer) < 100:
                return entries
        raise RuntimeError("the list does not end")

    def runs(self, query):
        """The newest first."""
        runs = self.get(f"actions/workflows/ci.yml/runs?{query}&per_page=100")["workflow_runs"]
        return sorted(
            (r for r in runs if (r["head_repository"] or {}).get("full_name") == self.repository and r["path"] == WORKFLOW),
            key=lambda r: r["run_number"],
            reverse=True,
        )

    def merged_as(self, sha):
        while True:
            pulls = [p for p in self.pages(f"commits/{sha}/pulls") if p["merged_at"] and p["merge_commit_sha"] == sha]
            if pulls or self.wait_left <= 0:
                return pulls
            step = min(WAIT_STEP_SECONDS, self.wait_left)
            time.sleep(step)
            self.wait_left -= step


def git(*arguments):
    return subprocess.run(["git", *arguments], capture_output=True, text=True, check=True).stdout


def changed_by(sha):
    """The files a commit changes against its first parent; a moved file under both names."""
    return [f for f in git("diff", "--no-renames", "--name-only", "-z", f"{sha}^1", sha).split("\0") if f]


def prove(github, sha):
    """The pull request and the run that prove a commit; Unproven names the first condition that fails."""
    pulls = github.merged_as(sha)
    if len(pulls) != 1:
        raise Unproven(f"{len(pulls)} merged pull requests have this merge commit")
    pull = pulls[0]
    number = int(pull["number"])
    if pull["base"]["ref"] != BRANCH:
        raise Unproven(f"#{number}: its base is not {BRANCH}")
    if (pull["head"]["repo"] or {}).get("full_name") != github.repository:
        raise Unproven(f"#{number}: its head is not in this repository")
    if any(e["event"] in RETARGETED for e in github.pages(f"issues/{number}/events")):
        raise Unproven(f"#{number}: its base was changed")

    head = pull["head"]["sha"]
    if not re.fullmatch(r"[0-9a-f]{40}|[0-9a-f]{64}", head):
        raise Unproven(f"#{number}: its head is not a commit id")
    parent = git("rev-parse", f"{sha}^1").strip()
    if github.get(f"compare/{parent}...{head}?per_page=1")["merge_base_commit"]["sha"] != parent:
        raise Unproven(f"#{number}: its head does not contain the parent of the commit")
    if github.get(f"git/commits/{head}")["tree"]["sha"] != git("rev-parse", f"{sha}^{{tree}}").strip():
        raise Unproven(f"#{number}: the tree of its head is not the tree of the commit")

    runs = [r for r in github.runs(f"head_sha={head}&event=pull_request") if r["head_sha"] == head and r["event"] == "pull_request"]
    if not runs:
        raise Unproven(f"#{number}: its head has no run")
    run = runs[0]
    if run["status"] != "completed" or run["conclusion"] != "success":
        raise Unproven(f"#{number}: the newest run of its head is not green")
    if run["head_branch"] != pull["head"]["ref"]:
        raise Unproven(f"#{number}: the newest run of its head is for another branch")

    owner = github.repository.split("/")[0]
    branch = urllib.parse.quote(f"{owner}:{pull['head']['ref']}", safe=":")
    if any(other["number"] != number and other["head"]["sha"] == head for other in github.pages(f"pulls?state=all&head={branch}")):
        raise Unproven(f"#{number}: another pull request of its branch has the same head")
    return number, int(run["id"])


def judge(github, sha, ignore, linked):
    """"documentation", "proven" or "unproven", and the line that says why."""
    files = changed_by(sha)
    # Asked first: the run of a documentation pull request is green too, and it tested nothing.
    if files and all(ignore.search(f) and not linked.search(f) for f in files):
        return "documentation", f"{sha}: documentation"
    try:
        number, run = prove(github, sha)
    except Unproven as condition:
        return "unproven", f"{sha}: not proven: {condition}"
    return "proven", f"{sha}: proven by #{number}, run {run}"


def base_of(github):
    """The commits after the base, the newest first."""
    finished = [
        r
        for r in github.runs(f"branch={BRANCH}&status=completed")
        if r["event"] in BASE_EVENTS and r["head_branch"] == BRANCH and r["status"] == "completed" and r["conclusion"] != "cancelled"
    ]
    if not finished:
        raise Unproven("no finished run on master")
    newest = finished[0]
    if newest["conclusion"] != "success":
        raise Unproven(f"the newest finished run on master, {int(newest['id'])}, is not green")
    line = git("rev-list", "--first-parent", "HEAD").split()
    if newest["head_sha"] not in line[1:]:
        raise Unproven(f"the head of run {int(newest['id'])} is not an earlier commit of the fetched history")
    print(f"base: {newest['head_sha']}, run {int(newest['id'])}", file=sys.stderr)
    return line[: line.index(newest["head_sha"])]


def push(github, ignore, linked, changed):
    commits = base_of(github)
    files = []
    kinds = {}
    deploy = False
    for sha in commits:
        kind, line = judge(github, sha, ignore, linked)
        print(line, file=sys.stderr)
        kinds[sha] = kind
        of_commit = changed_by(sha)
        files += of_commit
        deploy = deploy or (kind == "documentation" and any(f in DEPLOY_WORKFLOWS for f in of_commit))

    if "unproven" in kinds.values():
        raise Unproven("a commit after the base is not proven")
    everything = sorted({f for f in files if ALWAYS_ALL.search(f)})
    if everything:
        raise Unproven(f"changed since the base: {' '.join(everything)}")
    with open(changed, "w", encoding="utf-8") as out:
        out.write("".join(f"{f}\n" for f in sorted(set(files))))
    return kinds[commits[0]], deploy


def main():
    arguments = argparse.ArgumentParser()
    arguments.add_argument("--ignore", required=True)
    arguments.add_argument("--linked", required=True)
    target = arguments.add_mutually_exclusive_group(required=True)
    target.add_argument("--changed")
    target.add_argument("--commits", nargs="+")
    options = arguments.parse_args()
    ignore, linked = re.compile(options.ignore), re.compile(options.linked)

    if options.commits:
        github = GitHub(os.environ["GITHUB_REPOSITORY"], 0)
        for sha in options.commits:
            print(judge(github, git("rev-parse", sha).strip(), ignore, linked)[1], flush=True)
        return

    try:
        github = GitHub(os.environ["GITHUB_REPOSITORY"], int(os.environ.get("NX_PROOF_WAIT_SECONDS", "60")))
        mode, deploy = push(github, ignore, linked, options.changed)
    except Unproven as condition:
        print(f"run everything: {condition}", file=sys.stderr)
        mode, deploy = "all", False
    except Exception as error:  # An error of the API or of git, or an answer that cannot be read: run everything.
        # The type and nothing of the answer, which may hold text of a pull request.
        detail = f": {error}" if isinstance(error, RuntimeError) else ""
        print(f"run everything: {type(error).__name__}{detail}", file=sys.stderr)
        mode, deploy = "all", False
    print(f"mode={mode}\ndeploy_workflows={'true' if deploy else 'false'}")


if __name__ == "__main__":
    main()
