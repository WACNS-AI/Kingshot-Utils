"""Checks that the sharded test run ran every test exactly once, and writes the run's counters.

Usage: check-test-shards.py <results dir> <shard count> <trx file name> <label>

<results dir> holds one folder per shard (shard-0 .. shard-N-1) with that shard's <trx file name> and plan.txt (class, tab,
shard), and shard-0 also has tests.txt: the unsharded `dotnet test --list-tests` output, the independent list of every test
the assembly has. Fails when:
  - a shard has no results,
  - the shards disagree on the plan, or a class in it was given to no shard or to a shard that does not exist,
  - a test class ran in two shards, or in a shard the plan did not give it to,
  - the tests that ran (all shards together) are not exactly the listed tests, each once. A theory whose data xunit cannot
    list ahead is listed once under its bare name and runs as one result per data row: its rows stand for that one entry.
Writes a Markdown summary to stdout.
"""

import collections
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def same_spelling(name):
    """A test name as the .NET 10 SDK's results file spells it. That file writes a character outside the basic plane (an
    emoji in a theory's data) as its two UTF-16 halves, each as a backslash, 'u' and four hex digits, while the test list
    prints the character itself; the .NET 11 SDK prints the character in both. Spelled one way, the two lists compare
    whichever SDK wrote them."""

    def halves(ch):
        offset = ord(ch) - 0x10000
        return "".join("\\u%04x" % unit for unit in (0xD800 + (offset >> 10), 0xDC00 + (offset & 0x3FF)))

    return "".join(ch if ord(ch) <= 0xFFFF else halves(ch) for ch in name)


def read_trx(path):
    root = ET.parse(path).getroot()
    classes = {}
    for test in root.iterfind("t:TestDefinitions/t:UnitTest", NS):
        method = test.find("t:TestMethod", NS)
        classes[test.get("id")] = method.get("className") if method is not None else ""
    names = collections.Counter()
    run_classes = set()
    for result in root.iterfind("t:Results/t:UnitTestResult", NS):
        names[same_spelling(result.get("testName"))] += 1
        run_classes.add(classes.get(result.get("testId"), ""))
    counters = root.find("t:ResultSummary/t:Counters", NS)
    counts = {k: int(counters.get(k, 0)) for k in ("total", "passed", "failed")}
    counts["skipped"] = counts["total"] - counts["passed"] - counts["failed"]
    return names, run_classes, counts


def read_list(path):
    names = collections.Counter()
    started = False
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.startswith("The following Tests are available:"):
            started = True
        elif started and line.startswith("    "):
            names[same_spelling(line[4:])] += 1
    if not started:
        raise SystemExit(f"{path} has no test list")
    return names


def main():
    root, count, trx_name, label = Path(sys.argv[1]), int(sys.argv[2]), sys.argv[3], sys.argv[4]
    errors = []
    plans, ran, run_classes, rows = {}, collections.Counter(), {}, []
    for i in range(count):
        folder = root / f"shard-{i}"
        trx = sorted(folder.rglob(trx_name))
        plan_file = folder / "plan.txt"
        if not trx or not plan_file.exists():
            errors.append(f"shard {i}: no results (did it build and run?)")
            continue
        names, classes, counts = read_trx(trx[0])
        ran.update(names)
        run_classes[i] = classes
        plans[i] = dict(line.split("\t") for line in plan_file.read_text(encoding="utf-8").splitlines() if line)
        rows.append((i, counts, len(classes)))

    if plans:
        first = next(iter(plans.values()))
        for i, plan in plans.items():
            if plan != first:
                errors.append(f"shard {i}: its plan differs from the others")
        bad = sorted(c for c, s in first.items() if not s.isdigit() or int(s) >= count)
        errors += [f"{c}: given to no valid shard" for c in bad]
        owner = {}
        for i, classes in run_classes.items():
            for c in classes:
                if c in owner:
                    errors.append(f"{c}: ran in shard {owner[c]} and shard {i}")
                owner[c] = i
                if first.get(c) != str(i):
                    errors.append(f"{c}: ran in shard {i}, the plan gave it to {first.get(c)}")

    listed_file = root / "shard-0" / "tests.txt"
    listed = read_list(listed_file) if listed_file.exists() else None
    if listed is None:
        errors.append("shard 0: no test list (tests.txt)")
    else:
        missing = listed - ran
        extra = ran - listed
        for name in [n for n in missing if "(" not in n]:
            expanded = [n for n in extra if n.startswith(name + "(")]
            if expanded:
                del missing[name]
                for row in expanded:
                    del extra[row]
        errors += [f"never ran: {n} (x{k})" for n, k in sorted(missing.items())[:50]]
        errors += [f"ran but not listed, or more than once: {n} (x{k})" for n, k in sorted(extra.items())[:50]]

    total = collections.Counter()
    print(f"**{label}**")
    print()
    print("| Shard | Classes | Total | Passed | Failed | Skipped |")
    print("|---|---|---|---|---|---|")
    for i, counts, classes in rows:
        total.update(counts)
        print(f"| {i} | {classes} | {counts['total']} | {counts['passed']} | {counts['failed']} | {counts['skipped']} |")
    print(f"| **all** | {sum(c for _, _, c in rows)} | **{total['total']}** | {total['passed']} | {total['failed']} | {total['skipped']} |")
    print()
    if listed is not None:
        print(f"{label}: passed {total['passed']}, failed {total['failed']}, skipped {total['skipped']}, total {total['total']} "
              f"(discovered {sum(listed.values())} tests; every one ran exactly once: {'yes' if not errors else 'NO'})")
    for e in errors:
        print(f"- {e}")
    if errors:
        for e in errors:
            print(f"::error::{e}", file=sys.stderr)
        sys.exit(1)


if __name__ == "__main__":
    main()
