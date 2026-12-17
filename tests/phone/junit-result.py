"""Prints one flow's result from Maestro's JUnit report as "pass SECONDS" or "fail SECONDS".

Usage: python3 tests/phone/junit-result.py REPORT NAME...   (NAME: the flow's name: line and its file name; either matches)
A flow the report does not name did not run, which is a failure.
"""

import sys
import xml.etree.ElementTree as ET


def main():
    report, names = sys.argv[1], sys.argv[2:]
    try:
        cases = list(ET.parse(report).getroot().iter("testcase"))
    except (OSError, ET.ParseError):
        cases = []
    for case in cases:
        if case.get("name") in names or case.get("id") in names:
            failed = case.find("failure") is not None or case.find("error") is not None
            failed = failed or (case.get("status") or "SUCCESS").upper() not in ("SUCCESS", "WARNING")
            print("fail" if failed else "pass", round(float(case.get("time") or 0)))
            return
    print("fail", 0)


if __name__ == "__main__":
    main()
