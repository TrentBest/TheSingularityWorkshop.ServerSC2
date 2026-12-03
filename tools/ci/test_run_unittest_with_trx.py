import io
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

from contract_report_to_trx import NS
from run_unittest_with_trx import exit_code, run_suite


class PythonTestTrxRunnerTests(unittest.TestCase):
    def _sample_suite(self):
        class SampleTests(unittest.TestCase):
            def test_passes(self):
                self.assertTrue(True)

            def test_fails(self):
                self.fail("deliberate adapter fixture failure")

            @unittest.skip("deliberate adapter fixture skip")
            def test_skips(self):
                self.fail("must not execute")

        return SampleTests

    def test_writes_all_outcomes_even_when_suite_fails(self):
        sample = self._sample_suite()
        suite = unittest.TestSuite([
            sample("test_passes"),
            sample("test_fails"),
            sample("test_skips"),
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
        sample = self._sample_suite()
        suite = unittest.TestSuite([sample("test_skips")])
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
