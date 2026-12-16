#!/usr/bin/env python3
"""Merge cobertura reports from all test projects (union) and enforce
coverage thresholds.

A single test project does not cover every product assembly (for
example Esolang.Piet.Parser is exercised by several test
projects), so the gate is evaluated on the line-level union of all
reports rather than per project.

Generated sources (*.g.cs / *.generated.cs, anything under obj/) are
excluded from the product totals. The one exception is an assembly
named with --generated-assembly (the generator coverage probe, whose
whole point is the emitted runtime compiled into it): its generated
sources are measured separately, as a union over physical source
lines, against --min-generated-line. Generated declarations carry
GeneratedCodeAttribute, but cobertura reports do not record
attributes and the Microsoft collector does not exclude by that
attribute (verified: the probe total is unchanged with it), so the
separation here stays file-name based; the attribute is what lets
other coverage/analysis tools include or exclude per declaration.
An empty union, or a required
assembly missing from every
report, is a failure: that is what a broken coverage setup (for
example PDB source paths rewritten by PathMap) looks like, and it
must not pass as a vacuous 100%.

Branch coverage is merged conservatively: for each line the largest
covered-condition count among the reports wins, which can understate
the true union when different reports cover different conditions of
the same line.
"""

import argparse
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict


def is_generated(filename):
    normalized = filename.replace("\\", "/")
    return (
        normalized.endswith(".g.cs")
        or normalized.endswith(".generated.cs")
        or "/obj/" in normalized
        or normalized.startswith("obj/")
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reports", nargs="+", help="cobertura XML reports to merge")
    parser.add_argument("--min-line", type=float, default=100.0,
                        help="minimum line coverage percent (default: 100)")
    parser.add_argument("--min-branch", type=float, default=0.0,
                        help="minimum branch coverage percent (default: 0)")
    parser.add_argument("--require-assembly", action="append", default=[],
                        metavar="NAME",
                        help="assembly that must appear in the merged reports")
    parser.add_argument("--generated-assembly", action="append", default=[],
                        metavar="NAME",
                        help="assembly whose generated sources are measured "
                             "separately (coverage probe)")
    parser.add_argument("--min-generated-line", type=float, default=0.0,
                        help="minimum generated-source line coverage percent "
                             "for --generated-assembly (default: 0)")
    parser.add_argument("--min-generated-lines", type=int, default=0,
                        help="minimum generated-source line count for "
                             "--generated-assembly; guards against a "
                             "runtime silently disappearing from the probe")
    parser.add_argument("--summary-markdown", metavar="PATH",
                        help="also write a Markdown coverage table to PATH "
                             "(for $GITHUB_STEP_SUMMARY / PR comments); "
                             "written even when a threshold fails")
    args = parser.parse_args()
    if bool(args.generated_assembly) != (args.min_generated_line > 0):
        parser.error("--generated-assembly and --min-generated-line "
                     "must be given together")

    # (assembly, class, filename, line) -> [hits, branch_covered, branch_total]
    # Class name is part of the key so compiler-generated classes
    # (lambdas, state machines) sharing a line with their enclosing
    # method are not masked by the enclosing method's hits.
    lines = {}
    excluded = set()
    # (assembly, filename, line) -> hits, for --generated-assembly only.
    # Physical lines, not per-class: state machines duplicate the same
    # source lines under several class names.
    generated_lines = {}
    for path in args.reports:
        try:
            root = ET.parse(path).getroot()
        except (OSError, ET.ParseError) as error:
            print(f"error: cannot read coverage report {path}: {error}",
                  file=sys.stderr)
            return 1
        report_lines = 0
        for package in root.iter("package"):
            assembly = package.get("name")
            for cls in package.iter("class"):
                filename = (cls.get("filename") or "").replace("\\", "/")
                if assembly in args.generated_assembly and not is_generated(filename):
                    continue
                if not filename:
                    print(f"error: class without filename in {path}",
                          file=sys.stderr)
                    return 1
                if is_generated(filename):
                    if assembly not in args.generated_assembly:
                        excluded.add(filename)
                        continue
                    class_lines = cls.find("lines")
                    if class_lines is None:
                        continue
                    for line in class_lines.iter("line"):
                        key = (assembly, filename, int(line.get("number")))
                        generated_lines[key] = max(
                            generated_lines.get(key, 0), int(line.get("hits")))
                    continue
                class_lines = cls.find("lines")
                if class_lines is None:
                    continue
                for line in class_lines.iter("line"):
                    hits = int(line.get("hits"))
                    branch_covered = branch_total = 0
                    condition = line.get("condition-coverage")
                    if line.get("branch") == "true" and not condition:
                        print(f"error: branch line without condition-coverage "
                              f"in {path}: {filename}:{line.get('number')}",
                              file=sys.stderr)
                        return 1
                    if condition:  # e.g. "50% (1/2)"
                        try:
                            inner = condition.split("(", 1)[1].rstrip(")")
                            branch_covered, branch_total = map(
                                int, inner.split("/"))
                        except (IndexError, ValueError):
                            print(f"error: unparsable condition-coverage "
                                  f"{condition!r} in {path}", file=sys.stderr)
                            return 1
                    report_lines += 1
                    key = (assembly, cls.get("name"), filename, int(line.get("number")))
                    existing = lines.get(key)
                    if existing is None:
                        lines[key] = [hits, branch_covered, branch_total]
                    else:
                        existing[0] = max(existing[0], hits)
                        existing[1] = max(existing[1], branch_covered)
                        existing[2] = max(existing[2], branch_total)

        if report_lines == 0:
            print(f"error: coverage report {path} contains no product lines; "
                  "coverage collection is broken for that test project",
                  file=sys.stderr)
            return 1

    for filename in sorted(excluded):
        print(f"excluded generated source: {filename}")

    if not lines:
        print("error: merged coverage is empty; coverage collection is broken",
              file=sys.stderr)
        return 1

    per_assembly = defaultdict(lambda: [0, 0, 0, 0])  # line cov/total, branch cov/total
    uncovered = defaultdict(list)
    for (assembly, _cls, filename, number), (hits, bc, bt) in sorted(lines.items()):
        stats = per_assembly[assembly]
        stats[1] += 1
        stats[2] += bc
        stats[3] += bt
        if hits > 0:
            stats[0] += 1
        else:
            uncovered[(assembly, filename)].append(number)

    total = [0, 0, 0, 0]
    for assembly, stats in sorted(per_assembly.items()):
        line_pct = 100.0 * stats[0] / stats[1]
        branch_pct = 100.0 * stats[2] / stats[3] if stats[3] else 100.0
        print(f"{assembly}: line {stats[0]}/{stats[1]} = {line_pct:.2f}%  "
              f"branch {stats[2]}/{stats[3]} = {branch_pct:.2f}%")
        for i in range(4):
            total[i] += stats[i]

    line_pct = 100.0 * total[0] / total[1]
    branch_pct = 100.0 * total[2] / total[3] if total[3] else 100.0
    print(f"TOTAL: line {total[0]}/{total[1]} = {line_pct:.2f}%  "
          f"branch {total[2]}/{total[3]} = {branch_pct:.2f}%")

    generated_stats = []  # (assembly, covered, total)
    failed = False
    for assembly in args.require_assembly:
        if assembly not in per_assembly:
            print(f"error: required assembly missing from coverage: {assembly}",
                  file=sys.stderr)
            failed = True
    if args.require_assembly:
        # An assembly that is not listed would dilute (or inflate) the
        # totals; fail loudly so the gate configuration gets updated
        # instead of silently covering the wrong set of assemblies.
        for assembly in sorted(set(per_assembly) - set(args.require_assembly)):
            print(f"error: unexpected assembly in coverage: {assembly} "
                  f"(add it to --require-assembly or exclude it)",
                  file=sys.stderr)
            failed = True
    if args.min_branch > 0 and total[3] == 0:
        print("error: no branch data in coverage reports; "
              "branch coverage cannot be verified", file=sys.stderr)
        failed = True
    for (assembly, filename), numbers in sorted(uncovered.items()):
        print(f"uncovered {assembly} {filename}: {numbers}")
    for assembly in args.generated_assembly:
        stats = [hits for (name, _filename, _number), hits
                 in generated_lines.items() if name == assembly]
        if not stats:
            print(f"error: generated assembly missing from coverage: "
                  f"{assembly}", file=sys.stderr)
            failed = True
            continue
        if len(stats) < args.min_generated_lines:
            print(f"error: generated assembly {assembly} has only "
                  f"{len(stats)} generated lines, below "
                  f"{args.min_generated_lines}; a runtime may have "
                  f"stopped being emitted", file=sys.stderr)
            failed = True
        uncovered_generated = sorted(
            number for (name, _filename, number), hits
            in generated_lines.items() if name == assembly and hits == 0)
        print(f"uncovered generated {assembly}: {uncovered_generated}")
        covered = sum(1 for hits in stats if hits > 0)
        generated_stats.append((assembly, covered, len(stats)))
        generated_pct = 100.0 * covered / len(stats)
        print(f"{assembly} (generated): line {covered}/{len(stats)} = "
              f"{generated_pct:.2f}%")
        if generated_pct < args.min_generated_line:
            print(f"error: generated line coverage {generated_pct:.2f}% "
                  f"is below {args.min_generated_line}%", file=sys.stderr)
            failed = True
    if line_pct < args.min_line:
        print(f"error: line coverage {line_pct:.2f}% is below {args.min_line}%",
              file=sys.stderr)
        failed = True
    if branch_pct < args.min_branch:
        print(f"error: branch coverage {branch_pct:.2f}% is below {args.min_branch}%",
              file=sys.stderr)
        failed = True
    if args.summary_markdown:
        def cell(text):
            return str(text).replace("|", "\\|").replace("\r", " ").replace("\n", " ")
        rows = []
        for assembly, stats in sorted(per_assembly.items()):
            a_line = 100.0 * stats[0] / stats[1]
            a_branch = 100.0 * stats[2] / stats[3] if stats[3] else 100.0
            rows.append(
                f"| {cell(assembly)} | {stats[0]}/{stats[1]} ({a_line:.2f}%) "
                f"| {stats[2]}/{stats[3]} ({a_branch:.2f}%) |")
        rows.append(
            f"| **TOTAL (product)** | **{total[0]}/{total[1]} "
            f"({line_pct:.2f}%)** | **{total[2]}/{total[3]} "
            f"({branch_pct:.2f}%)** |")
        for assembly, covered, count in generated_stats:
            pct = 100.0 * covered / count if count else 0.0
            rows.append(
                f"| {cell(assembly)} (generated) | {covered}/{count} "
                f"({pct:.2f}%) | - |")
        table = "\n".join([
            "## Coverage",
            "",
            "| Assembly | Line | Branch |",
            "| --- | ---: | ---: |",
            *rows,
            "",
            f"Thresholds: product line >= {args.min_line:g}%, "
            f"branch >= {args.min_branch:g}%"
            + (f", generated line >= {args.min_generated_line:g}%"
               if args.generated_assembly else "")
            + ".",
            "",
        ])
        try:
            with open(args.summary_markdown, "w", encoding="utf-8") as fh:
                fh.write(table)
        except OSError as error:
            print(f"error: cannot write summary {args.summary_markdown}: "
                  f"{error}", file=sys.stderr)
            failed = True
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
