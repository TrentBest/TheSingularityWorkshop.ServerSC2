import io
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

from run_unittest_with_trx import NS, exit_code, run_suite


class _SampleTests(unittest.TestCase):
    def test_passes(self):
        self.assertTrue(True)

    def test_fails(self):
        self.fail("deliberate adapter fixture failure")

    @unittest.skip("deliberate adapter fixture skip")
    def test_skips(self):
        self.fail("must not execute")


class PythonTestTrxRunnerTests(unittest.TestCase):
    def test_writes_all_outcomes_even_when_suite_fails(self):
        suite = unittest.TestSuite([
            _SampleTests("test_passes"),
            _SampleTests("test_fails"),
            _SampleTests("test_skips"),
        ])
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "preflight.trx"
            stream = io.StringIO()
            result = run_suite(suite, output, stream=stream)

            self.assertTrue(output.is_file())
            root = ET.fromstring(output.read_bytes())
            results = root.find(f"{{{NS}}}Results")
            outcomes = [item.attrib["outcome"] for item in results]
            self.assertEqual(outcomes, ["Passed", "Failed", "NotExecuted"])
            self.assertIn("deliberate adapter fixture failure", output.read_text(encoding="utf-8"))
            self.assertEqual(root.find(f"{{{NS}}}ResultSummary").attrib["outcome"], "Failed")
            self.assertEqual(exit_code(result), 1)

    def test_skips_are_not_reported_as_a_successful_ci_lane(self):
        suite = unittest.TestSuite([_SampleTests("test_skips")])
        with tempfile.TemporaryDirectory() as directory:
            result = run_suite(suite, Path(directory) / "skip.trx", stream=io.StringIO())
            self.assertTrue(result.wasSuccessful())
            self.assertEqual(exit_code(result), 1)

    def test_empty_discovery_is_a_failure(self):
        suite = unittest.TestSuite()
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "empty.trx"
            result = run_suite(suite, output, stream=io.StringIO())
            root = ET.fromstring(output.read_bytes())
            item = root.find(f".//{{{NS}}}UnitTestResult")
            self.assertEqual(item.attrib["outcome"], "Failed")
            self.assertEqual(exit_code(result), 1)


if __name__ == "__main__":
    unittest.main()
