"""Writes a <project>.shard-weights.txt from test results: each test class and the seconds its tests took (class, tab, seconds).

Usage: test-shard-weights.py <out file> <trx file>...

TestShards (Kingshot-Utils.Tests/Infrastructure/TestShards.cs) splits classes over the CI shards by these weights. They only
balance the shards; every test runs whatever they say. Refresh them when the shards' times drift apart: the CI test job
uploads fresh files as the shard-weights artifact.
"""

import collections
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def seconds(text):
    hours, minutes, secs = text.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(secs)


def main():
    out, files = sys.argv[1], sys.argv[2:]
    weights = collections.Counter()
    for path in files:
        root = ET.parse(path).getroot()
        classes = {
            test.get("id"): test.find("t:TestMethod", NS).get("className")
            for test in root.iterfind("t:TestDefinitions/t:UnitTest", NS)
        }
        for result in root.iterfind("t:Results/t:UnitTestResult", NS):
            weights[classes[result.get("testId")]] += seconds(result.get("duration", "0:0:0"))
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        for name in sorted(weights):
            f.write(f"{name}\t{weights[name]:.2f}\n")


if __name__ == "__main__":
    main()
