#!/usr/bin/env python3
"""Migration numbers given at merge (roadmap stage 1, P7).

A migration is Kingshot-Utils/Data/Migrations/NNNN_slug.sql. The runner applies files by their number alone, so two files
with one number, or a file numbered at or below one already on main, would break the schema_migrations key or be skipped.
Plans name migrations as NNNN_slug and the number is fixed when the change merges.

Sub-commands (run from the repository root, with `python` on Windows and `python3` elsewhere):

  check [--base REF]
      Checks the migrations added or changed since BASE. BASE defaults to HEAD^1 when HEAD is a merge (a pull request's
      test merge, or the merge queue's commit: its first parent is main or the previous queue entry), otherwise to the
      BASE_SHA environment variable. Exits 1 on any error; warnings never fail.
  next [--base REF] [--prs]
      Prints a hint for the next free number: one above the highest number at BASE (and, with --prs, above every number
      that an open pull request adds). The merge check decides; the hint can go stale.
  renumber --base REF
      Moves the migrations that break the rules to free numbers, rewrites their stems in tracked text files (not docs or
      Markdown), and re-sorts the stem list in MigrationRunnerTests.cs. Never commits. Prints the SQL to run against
      kingshot_test only, for a developer who already applied the moved files there.

Rules for `check`:
  E1  an added file's name is not NNNN_slug.sql (lower-case letters, digits and underscores)
  E2  two files at the head share a number
  E3  a file at BASE was deleted, renamed or edited (except a name listed in migration-numbers-allow.txt)
  E4  an added file's number is not above the highest number at BASE
  W1  the added numbers are not the next numbers in turn (a warning only: gaps are allowed)
"""

import json
import os
import re
import subprocess
import sys

MIG_DIR = "Kingshot-Utils/Data/Migrations"
HERE = os.path.dirname(os.path.abspath(__file__))
ALLOW = os.path.join(HERE, "migration-numbers-allow.txt")
STEP_LIST = "Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs"
NAME = re.compile(r"^(\d{4})_[a-z0-9_]+\.sql$")
STEP_LINE = re.compile(r'^(\s*)"(\d{4}_[a-z0-9_]+)"(,?)(\r?\n?)$')
FIX = (
    "Merge main into this branch, run `python scripts/ci/check-migration-numbers.py renumber --base origin/main`, "
    "check the reordered list in MigrationRunnerTests.cs, then commit."
)


def number(name):
    """The 4-digit number of a migration file name, or None when the name does not match the rule."""
    match = NAME.match(name)
    return int(match.group(1)) if match else None


def stem(name):
    return name[: -len(".sql")] if name.endswith(".sql") else name


def read_allow(path=ALLOW):
    """Names waived from E3, one per line; the text after '#' is the reason."""
    if not os.path.exists(path):
        return set()
    names = set()
    with open(path, encoding="utf-8") as handle:
        for line in handle:
            entry = line.split("#", 1)[0].strip()
            if entry:
                names.add(entry)
    return names


def check(base, head, changed, allow):
    """Pure rule check. base and head are sets of file names; changed is the set of names whose content differs.

    Returns (errors, warnings): lists of (file name or None, message).
    """
    errors, warnings = [], []
    added = head - base
    removed = base - head
    modified = (base & head) & changed
    base_numbers = [n for n in (number(f) for f in base) if n is not None]
    base_max = max(base_numbers, default=0)

    for name in sorted(added):
        if number(name) is None:
            errors.append((name, f"E1 {name}: the name must be NNNN_slug.sql (digits, then lower-case letters, digits and "
                                  f"underscores). {FIX}"))

    valid_added = sorted((number(n), n) for n in added if number(n) is not None)
    head_by_number = {}
    for name in head:
        if number(name) is not None:
            head_by_number.setdefault(number(name), []).append(name)
    for num, names in sorted(head_by_number.items()):
        added_here = [n for n in names if n in added]
        if len(names) > 1 and added_here:
            others = sorted(n for n in names if n != added_here[0])
            errors.append((added_here[0], f"E2 {added_here[0]} and {others[0]} both use the number {num:04d}. {FIX}"))

    for num, name in valid_added:
        if num <= base_max:
            errors.append((name, f"E4 {name}: the number {num:04d} is not above {base_max:04d}, the highest on the base "
                                 f"branch. {FIX}"))

    for name in sorted(removed | modified):
        if name in allow:
            continue
        what = "deleted" if name in removed else "edited"
        errors.append((name, f"E3 {name} was {what} since the base branch. Applied migrations must never change; "
                             "add a new migration instead, or list the name in migration-numbers-allow.txt with a reason."))

    above = sorted({num for num, _ in valid_added if num > base_max})
    if above:
        missing = [n for n in range(base_max + 1, above[-1]) if n not in above]
        if missing:
            listed = ", ".join(f"{n:04d}" for n in missing)
            warnings.append((None, f"W1 the added numbers skip {listed} (gaps are allowed; the next free number is "
                                   f"{base_max + 1:04d})."))
    return errors, warnings


def next_free(numbers):
    """The number after the highest one given (the hint for `next`)."""
    return max(numbers, default=0) + 1


def renumber_plan(base, head):
    """[(old name, new name)] for the added files that must move, in their original order.

    A file moves when its number is at or below the base's highest (E4), or when it repeats a number (E2: the first name
    by sort order keeps it). Once one file has moved, every later added file moves too, so the order in which the branch's
    migrations run is kept (a kept file numbered above a moved one would run before it). Moved files take the next numbers
    above everything at base and head.
    """
    base_max = max((n for n in (number(f) for f in base) if n is not None), default=0)
    groups = {}
    for name in head - base:
        if number(name) is not None:
            groups.setdefault(number(name), []).append(name)
    moving = []
    flagged = False
    for num in sorted(groups):
        names = sorted(groups[num])
        if num <= base_max:
            moving.extend(names)
            flagged = True
        elif flagged:
            moving.extend(names)
        else:
            moving.extend(names[1:])
            flagged = len(names) > 1
    all_numbers = [n for n in (number(f) for f in (base | head)) if n is not None]
    counter = max(all_numbers, default=0) + 1
    plan = []
    for name in moving:
        plan.append((name, f"{counter:04d}_{name[5:]}"))
        counter += 1
    return plan


def rewrite_text(text, mapping):
    """Replaces each old stem with its new stem where it is a whole stem (not inside a longer name)."""
    if not mapping:
        return text
    pattern = re.compile(
        r"(?<![0-9A-Za-z_])(" + "|".join(re.escape(old) for old in sorted(mapping, key=len, reverse=True)) + r")(?![0-9A-Za-z_])"
    )
    return pattern.sub(lambda m: mapping[m.group(1)], text)


def rewrite_paths(paths):
    """Splits tracked paths into (to rewrite, reported only). Docs and Markdown are reported, never rewritten."""
    rewrite, reported = [], []
    for path in paths:
        if path.startswith("docs/") or path.endswith(".md"):
            reported.append(path)
        else:
            rewrite.append(path)
    return rewrite, reported


def reorder_stem_list(text):
    """Re-sorts each run of consecutive quoted stem lines ("0001_initial",) by version, keeping the indentation, the line
    endings and the trailing comma of the run's last line."""
    lines = text.splitlines(keepends=True)
    out, run = [], []

    def flush():
        if not run:
            return
        matches = [STEP_LINE.match(line) for line in run]
        ordered = sorted(matches, key=lambda m: int(m.group(2)[:4]))
        last_comma = matches[-1].group(3)
        for i, m in enumerate(ordered):
            comma = "," if i < len(ordered) - 1 else last_comma
            out.append(f"{m.group(1)}\"{m.group(2)}\"{comma}{matches[i].group(4)}")
        run.clear()

    for line in lines:
        if STEP_LINE.match(line):
            run.append(line)
        else:
            flush()
            out.append(line)
    flush()
    return "".join(out)


# ----- git-backed commands -----


def git(*args, check_ok=True):
    result = subprocess.run(["git", *args], capture_output=True, text=True, encoding="utf-8")
    if check_ok and result.returncode != 0:
        raise SystemExit(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout


def names_at(ref):
    out = git("ls-tree", "--name-only", ref, "--", MIG_DIR + "/")
    return {os.path.basename(p) for p in out.splitlines() if p.endswith(".sql")}


def changed_names(base, ref="HEAD"):
    out = git("diff", "--name-only", "--no-renames", base, ref, "--", MIG_DIR + "/")
    return {os.path.basename(p) for p in out.splitlines() if p.endswith(".sql")}


def resolve_base(arg):
    if arg:
        return arg
    parents = git("rev-list", "--parents", "-n", "1", "HEAD").split()
    if len(parents) == 3:
        return "HEAD^1"
    env = os.environ.get("BASE_SHA", "").strip()
    if env:
        return env
    raise SystemExit("No base: HEAD has one parent and BASE_SHA is not set. Pass --base <ref>.")


def parse_args(argv):
    opts = {"base": None, "prs": False}
    i = 0
    while i < len(argv):
        arg = argv[i]
        if arg == "--base":
            i += 1
            if i >= len(argv):
                raise SystemExit("--base needs a ref")
            opts["base"] = argv[i]
        elif arg == "--prs":
            opts["prs"] = True
        else:
            raise SystemExit(f"Unknown argument: {arg}")
        i += 1
    return opts


def cmd_check(argv):
    opts = parse_args(argv)
    base_ref = resolve_base(opts["base"])
    base, head = names_at(base_ref), names_at("HEAD")
    changed = changed_names(base_ref)
    errors, warnings = check(base, head, changed, read_allow())
    for name, message in warnings:
        print(f"::warning::{message}")
    for name, message in errors:
        target = f" file={MIG_DIR}/{name}" if name else ""
        print(f"::error{target}::{message}")
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as handle:
            handle.write(f"### Migration numbers (base {base_ref})\n\n")
            handle.write(f"Errors: {len(errors)}, warnings: {len(warnings)}\n\n")
            for _, message in errors + warnings:
                handle.write(f"- {message}\n")
    if not errors and not warnings:
        print(f"Migration numbers OK against {base_ref}: {len(head - base)} added.")
    return 1 if errors else 0


def cmd_next(argv):
    opts = parse_args(argv)
    base_ref = opts["base"] or "origin/main"
    numbers = [n for n in (number(f) for f in names_at(base_ref)) if n is not None]
    if opts["prs"]:
        listing = subprocess.run(
            ["gh", "pr", "list", "--state", "open", "--json", "number", "--limit", "500"],
            capture_output=True, text=True, encoding="utf-8",
        )
        if listing.returncode != 0:
            raise SystemExit(f"gh pr list failed: {listing.stderr.strip()}")
        for pr in json.loads(listing.stdout or "[]"):
            files = subprocess.run(
                ["gh", "api", f"repos/{{owner}}/{{repo}}/pulls/{pr['number']}/files", "--paginate", "--jq", ".[].filename"],
                capture_output=True, text=True, encoding="utf-8",
            )
            if files.returncode != 0:
                raise SystemExit(f"gh api for PR {pr['number']} failed: {files.stderr.strip()}")
            for path in files.stdout.splitlines():
                if path.startswith(MIG_DIR + "/") and number(os.path.basename(path)) is not None:
                    numbers.append(number(os.path.basename(path)))
    print(f"{next_free(numbers):04d}")
    return 0


def cmd_renumber(argv):
    opts = parse_args(argv)
    if not opts["base"]:
        raise SystemExit("renumber needs --base <ref>, for example --base origin/main")
    base_ref = opts["base"]
    base, head = names_at(base_ref), names_at("HEAD")
    plan = renumber_plan(base, head)
    if not plan:
        return 0
    mapping = {stem(old): stem(new) for old, new in plan}
    for old, new in plan:
        git("mv", f"{MIG_DIR}/{old}", f"{MIG_DIR}/{new}")
        print(f"{old} -> {new}")
    files = git("ls-files", "-z").split("\0")
    rewrite, reported = rewrite_paths([f for f in files if f])
    for path in rewrite:
        if not os.path.isfile(path):
            continue
        with open(path, "rb") as handle:
            raw = handle.read()
        try:
            text = raw.decode("utf-8")
        except UnicodeDecodeError:
            continue
        new_text = rewrite_text(text, mapping)
        if path == STEP_LIST:
            new_text = reorder_stem_list(new_text)
        if new_text != text:
            with open(path, "wb") as handle:
                handle.write(new_text.encode("utf-8"))
            print(f"rewrote {path}")
    for path in reported:
        if not os.path.isfile(path):
            continue
        with open(path, "rb") as handle:
            text = handle.read().decode("utf-8", errors="replace")
        for old in mapping:
            if re.search(r"(?<![0-9A-Za-z_])" + re.escape(old) + r"(?![0-9A-Za-z_])", text):
                print(f"still mentioned in {path}: {old} (docs are not rewritten; update them by hand)")
    print("\nOnly for a developer who already applied the moved files to kingshot_test (never live kingshot):")
    for old, new in plan:
        print(f"UPDATE schema_migrations SET version={number(new)}, name='{stem(new)[5:]}' "
              f"WHERE version={number(old)} AND name='{stem(old)[5:]}';")
    return 0


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    commands = {"check": cmd_check, "next": cmd_next, "renumber": cmd_renumber}
    if argv[0] not in commands:
        print(f"Unknown command: {argv[0]}", file=sys.stderr)
        return 2
    return commands[argv[0]](argv[1:])


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
