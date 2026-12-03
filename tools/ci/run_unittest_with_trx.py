#!/usr/bin/env python3
"""Run a unittest suite and always emit a bounded, parser-compatible TRX report.

The report is written after the test run even when one or more tests fail. The
process exit code still reflects the test result so CI remains fail-closed.
"""
from __future__ import annotations

import argparse
import sys
import unittest
from datetime import datetime, timezone
from pathlib import Path
from traceback import TracebackException

from contract_report_to_trx import convert


class RecordingTextTestResult(unittest.TextTestResult):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, **kwargs)
        self.checks: list[dict[str, str]] = []

    @staticmethod
    def _name(test: unittest.case.TestCase) -> str:
        return str(test)[:512]

    @staticmethod
    def _failure(err) -> str:
        return "".join(TracebackException(*err).format())[:4096]

    def addSuccess(self, test):
        super().addSuccess(test)
        self.checks.append({"name": self._name(test), "status": "passed"})

    def addFailure(self, test, err):
        super().addFailure(test, err)
        self.checks.append({
            "name": self._name(test),
            "status": "failed",
            "failure": self._failure(err),
        })

    def addError(self, test, err):
        super().addError(test, err)
        self.checks.append({
            "name": self._name(test),
            "status": "failed",
            "failure": self._failure(err),
        })

    def addSkip(self, test, reason):
        super().addSkip(test, reason)
        self.checks.append({
            "name": self._name(test),
            "status": "notExecuted",
            "failure": str(reason)[:4096],
        })

    def addExpectedFailure(self, test, err):
        super().addExpectedFailure(test, err)
        self.checks.append({"name": self._name(test), "status": "passed"})

    def addUnexpectedSuccess(self, test):
        super().addUnexpectedSuccess(test)
        self.checks.append({
            "name": self._name(test),
            "status": "failed",
            "failure": "Test unexpectedly succeeded despite an expected-failure marker.",
        })


class RecordingTextTestRunner(unittest.TextTestRunner):
    resultclass = RecordingTextTestResult


def run_suite(
    suite: unittest.TestSuite,
    output_path: Path,
    stream=None,
) -> unittest.result.TestResult:
    started = datetime.now(timezone.utc)
    runner = RecordingTextTestRunner(
        stream=stream or sys.stdout,
        verbosity=2,
    )
    result = runner.run(suite)
    finished = datetime.now(timezone.utc)

    checks = result.checks
    if result.testsRun == 0:
        checks = [{
            "name": "python.unittest.no-tests-discovered",
            "status": "failed",
            "failure": "The configured discovery pattern found no tests.",
        }]

    payload = convert({"checks": checks}, started, finished)
    output_path.parent.mkdir(parents=True, exist_ok=True)
    temporary = output_path.with_suffix(output_path.suffix + ".tmp")
    temporary.write_bytes(payload)
    temporary.replace(output_path)
    print(f"Wrote {len(checks)} Python test results to {output_path}", file=stream or sys.stdout)
    return result


def exit_code(result: unittest.result.TestResult) -> int:
    has_skips = bool(getattr(result, "skipped", []))
    has_unexpected_successes = bool(getattr(result, "unexpectedSuccesses", []))
    return 0 if result.wasSuccessful() and result.testsRun > 0 and not has_skips and not has_unexpected_successes else 1


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--start-directory", required=True, type=Path)
    parser.add_argument("--pattern", default="test*.py")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()

    suite = unittest.defaultTestLoader.discover(
        str(args.start_directory),
        pattern=args.pattern,
    )
    result = run_suite(suite, args.output)
    return exit_code(result)


if __name__ == "__main__":
    raise SystemExit(main())
