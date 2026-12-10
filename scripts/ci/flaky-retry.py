"""The CI retry for tests named in docs/ops/flaky-tests.md ("Retried on CI" table).

Usage:
  flaky-retry.py plan   <results.trx> <flaky-tests.md>   prints the dotnet test filter for the failed tests, or exits 1
  flaky-retry.py verify <retry.trx> <names, ;-separated>  exits 0 only if every named test ran and passed

`plan` exits 1 (so the job stays failed) when there were no failed results at all (a crash or a build failure) or when any failed
test is not listed. A theory is listed by its method name; its data rows stand for it.
"""

import re
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def results(trx):
    """(full method name, outcome) for each result in the file."""
    root = ET.parse(trx).getroot()
    methods = {}
    for unit in root.iterfind(".//t:UnitTest", NS):
        method = unit.find("t:TestMethod", NS)
        if method is not None:
            methods[unit.get("id")] = method.get("className") + "." + re.sub(r"\(.*$", "", method.get("name"), flags=re.S)
    for result in root.iterfind(".//t:UnitTestResult", NS):
        name = methods.get(result.get("testId")) or re.sub(r"\(.*$", "", result.get("testName"), flags=re.S)
        yield name, result.get("outcome")


def listed(markdown):
    names, inside, header = set(), False, False
    for line in open(markdown, encoding="utf-8").read().splitlines():
        line = line.strip()
        if line.startswith("## "):
            inside, header = line == "## Retried on CI", False
        elif inside and line.startswith("|"):
            if not header:
                header = True
            elif not set(line.replace("|", "").strip()) <= set("-: "):
                names.add(line.strip("|").split("|")[0].strip().strip("`"))
    return names


def main(argv):
    if len(argv) != 4 or argv[1] not in ("plan", "verify"):
        print(__doc__)
        return 2
    if argv[1] == "plan":
        outcomes = list(results(argv[2]))
        # Anything but passed, skipped (NotExecuted) or failed (Error, Timeout, Aborted, ...) is not a flaky test: no retry.
        odd = sorted({f"{n} ({o})" for n, o in outcomes if o not in ("Passed", "NotExecuted", "Failed")})
        if odd:
            print("results that are not a plain pass or fail: " + ", ".join(odd))
            return 1
        failed = sorted({n for n, o in outcomes if o == "Failed"})
        if not failed:
            print("No failed test results in the file (a crash or a build failure?): not retrying.")
            return 1
        unlisted = [n for n in failed if n not in listed(argv[3])]
        if unlisted:
            print("not on the flaky list: " + ", ".join(unlisted))
            return 1
        print("|".join("FullyQualifiedName=" + n for n in failed))
        return 0
    wanted = [n for n in argv[3].split(";") if n]
    seen = {}
    for name, outcome in results(argv[2]):
        seen.setdefault(name, []).append(outcome)
    bad = [n for n in wanted if not seen.get(n) or any(o != "Passed" for o in seen[n])]
    if bad:
        print("did not pass on the re-run: " + ", ".join(bad))
        return 1
    return 0


sys.exit(main(sys.argv))
