"""Summarize saved Unity/CI logs or verify an NUnit EditMode report."""
import argparse
from collections import Counter
import os
import re
import sys
import xml.etree.ElementTree as ET

DIAGNOSTIC = re.compile(r"\b(?:errors?|failed|failure|fatal|\w*exception|assertion)\b", re.I)
TIMESTAMP = re.compile(r"^\d{4}-\d\d-\d\dT[0-9:.]+Z\s+")
LIMIT = 10


def summarize(lines):
    counts, first = Counter(), {}
    for number, line in enumerate(lines, 1):
        message = TIMESTAMP.sub("", line.strip())
        if DIAGNOSTIC.search(message):
            first.setdefault(message, number)
            counts[message] += 1
    print(f"{sum(counts.values())} matching lines, {len(counts)} unique. Check the original run status.")
    for message in list(counts)[:LIMIT]:
        print(f"L{first[message]} x{counts[message]} {message}")
    if len(counts) > LIMIT:
        print(f"{len(counts) - LIMIT} more unique matches in the original log")


def verify(root, output):
    counts = {key: int(root.get(key, "0")) for key in ("passed", "failed", "skipped", "inconclusive")}
    print("### EditMode", file=output)
    print(", ".join(f"{key} = {value}" for key, value in counts.items()), file=output)
    failures = root.findall(".//test-case[@result='Failed']")
    for case in failures[:LIMIT]:
        name = case.get("fullname") or case.get("name", "unknown")
        print("    " + " ".join(name.split()), file=output)
    if len(failures) > LIMIT:
        print(f"See XML artifact for {len(failures) - LIMIT} more failures.", file=output)
    if root.tag != "test-run" or root.get("result") != "Passed" or counts["failed"] or failures:
        raise ValueError("EditMode run did not pass")
    if counts["passed"] < 1 or root.find(".//test-case[@result='Passed']") is None:
        raise ValueError("No passing EditMode test cases found")
    cases = root.findall(".//test-case")
    if (counts["skipped"] or counts["inconclusive"] or counts["passed"] != len(cases)
            or any(case.get("result") != "Passed" for case in cases)):
        raise ValueError("Incomplete EditMode verification (skipped, inconclusive or inconsistent results)")


def require_release_cases(root):
    required = {
        "ReleaseBuildTests.ProductionScenesHavePublicStartupAndMenuResources",
        "ReleaseBuildTests.RejectsWrongVersionSceneOrderAndDevelopmentFlags",
        "SceneSessionTests.TenSessionsDoNotShareCancellationOrRestartStoppedServices",
        "ChunkCaptureLedgerTests.ReusedImagesCanBeClearedBeforeDeferredAcknowledgement",
        "WorldSnapshotSchedulerTests.StalledSenderReusesQueueAndSkipsPendingLookups",
    }
    missing = required.difference(case.get("fullname") for case in root.iter("test-case"))
    if missing:
        raise ValueError("Missing release tests: " + ", ".join(sorted(missing)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path")
    parser.add_argument("--editmode", action="store_true", help="verify XML and write a GitHub step summary when available")
    parser.add_argument("--release", action="store_true", help="require release regression cases in EditMode XML")
    args = parser.parse_args()
    try:
        if args.editmode or args.release:
            root = ET.parse(args.path).getroot()
            if os.getenv("GITHUB_STEP_SUMMARY"):
                with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as output:
                    verify(root, output)
            else:
                verify(root, sys.stdout)
            if args.release:
                require_release_cases(root)
        else:
            with open(args.path, encoding="utf-8-sig", errors="replace") as log:
                summarize(log)
    except (OSError, ValueError, ET.ParseError) as exc:
        parser.exit(1, f"{exc}\n")


if __name__ == "__main__":
    main()
