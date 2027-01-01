import io
import unittest
import xml.etree.ElementTree as ET
from contextlib import redirect_stdout
from unittest.mock import patch

import docmap
import unity_summary


class ContextTests(unittest.TestCase):
    def test_measure_counts_each_path_once_and_warns(self):
        output = io.StringIO()
        with patch("docmap.os.path.getsize", return_value=6001), redirect_stdout(output):
            docmap.measure(["AGENTS.md", "./AGENTS.md"])
        self.assertIn("above soft target", output.getvalue())
        self.assertIn("Selected files: 6001 bytes, ~1501 tokens", output.getvalue())

    def test_sections_cover_preamble_and_ignore_fenced_headings(self):
        lines = ["Intro", "## One", "~~~", "## Example", "~~~", "## Two"]
        self.assertEqual(list(docmap.section_ranges(lines)), [
            (1, 1, "Introduction"), (2, 5, "One"), (6, 6, "Two")])

    def test_log_keeps_coordinates_and_counts_repeated_errors(self):
        message = "Assets/A.cs(2,1): error CS1002"
        output = io.StringIO()
        with redirect_stdout(output):
            unity_summary.summarize(["info", "2026-01-01T10:00:00Z " + message, message,
                                     "NullReferenceException: missing"] + [f"Failed {i}" for i in range(10)])
        self.assertIn("L2 x2 " + message, output.getvalue())
        self.assertIn("L4 x1 NullReferenceException", output.getvalue())
        self.assertIn("2 more unique", output.getvalue())
        self.assertNotIn("Failed 9", output.getvalue())

    def test_editmode_requires_actual_passing_case(self):
        root = ET.fromstring('<test-run result="Passed" passed="1"/>')
        with self.assertRaises(ValueError):
            unity_summary.verify(root, io.StringIO())
        ET.SubElement(root, "test-case", result="Passed")
        unity_summary.verify(root, io.StringIO())

    def test_release_requires_discovery_of_regressions(self):
        root = ET.fromstring('<test-run result="Passed" passed="1"><test-case result="Passed"/></test-run>')
        with self.assertRaisesRegex(ValueError, "ReleaseBuildTests"):
            unity_summary.require_release_cases(root)

    def test_partial_run_cannot_pass(self):
        for result in ("Skipped", "Inconclusive"):
            root = ET.fromstring('<test-run result="Passed" passed="1"><test-case result="Passed"/></test-run>')
            ET.SubElement(root, "test-case", result=result)
            with self.assertRaises(ValueError):
                unity_summary.verify(root, io.StringIO())

    def test_failed_case_overrides_inconsistent_totals(self):
        root = ET.fromstring('<test-run result="Passed" passed="1"><test-case result="Passed"/></test-run>')
        ET.SubElement(root, "test-case", result="Failed", fullname="Example.Run")
        output = io.StringIO()
        with self.assertRaises(ValueError):
            unity_summary.verify(root, output)
        self.assertIn("Example.Run", output.getvalue())


if __name__ == "__main__":
    unittest.main()
