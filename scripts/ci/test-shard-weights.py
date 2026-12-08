"""Writes a <project>.shard-weights.txt: each test class and the seconds its tests took (class, tab, seconds).

Usage: test-shard-weights.py <out file> <trx file>...                      (one run's times, from its test results)
       test-shard-weights.py --combine <out file> <shard-weights file>...  (several runs' times, as one robust weight)

TestShards (Kingshot-Utils.Tests/Infrastructure/TestShards.cs) splits classes over the CI shards by these weights. They only
balance the shards; every test runs whatever they say. The CI test job uploads one run's file as the shard-weights artifact.
A class's time swings from run to run (a busy MySQL, a slow runner: up to 3x), so the committed files combine several runs:
--combine writes each class's mean over the runs that have it plus half their standard deviation (replayed on seven runs of
2026-12-08, that split evened the shards better than any single run's times, the median or a high percentile). To refresh:
download the shard-weights artifacts of a few recent full runs and combine them over the committed files.
"""

import collections
import statistics
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def seconds(text):
    hours, minutes, secs = text.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(secs)


def from_trx(files):
    weights = collections.Counter()
    for path in files:
        root = ET.parse(path).getroot()
        classes = {
            test.get("id"): test.find("t:TestMethod", NS).get("className")
            for test in root.iterfind("t:TestDefinitions/t:UnitTest", NS)
        }
        for result in root.iterfind("t:Results/t:UnitTestResult", NS):
            weights[classes[result.get("testId")]] += seconds(result.get("duration", "0:0:0"))
    return weights


def combined(files):
    runs = collections.defaultdict(list)
    for path in files:
        with open(path, encoding="utf-8") as f:
            for line in f:
                parts = line.rstrip("\n").split("\t")
                if len(parts) == 2:
                    runs[parts[0]].append(float(parts[1]))
    return {name: statistics.mean(xs) + 0.5 * statistics.pstdev(xs) for name, xs in runs.items()}


def main():
    args = sys.argv[1:]
    if args and args[0] == "--combine":
        out, weights = args[1], combined(args[2:])
    else:
        out, weights = args[0], from_trx(args[1:])
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        for name in sorted(weights):
            f.write(f"{name}\t{weights[name]:.2f}\n")


if __name__ == "__main__":
    main()
