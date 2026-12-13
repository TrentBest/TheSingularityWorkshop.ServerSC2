from pathlib import Path
import re
import unittest


ROOT = Path(__file__).resolve().parents[2]
SITE = ROOT / "site" / "index.html"
PAGES_WORKFLOW = ROOT / ".github" / "workflows" / "pages.yml"
PREVIEW_WORKFLOW = ROOT / ".github" / "workflows" / "pages-preview.yml"


class SimulationControlDeckContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.html = SITE.read_text(encoding="utf-8")
        cls.pages_workflow = PAGES_WORKFLOW.read_text(encoding="utf-8")
        cls.preview_workflow = PREVIEW_WORKFLOW.read_text(encoding="utf-8")

    def test_all_five_instrument_stations_have_tabs_and_panels(self):
        for station in ("topology", "lifecycle", "evidence", "workshop", "archive"):
            with self.subTest(station=station):
                self.assertIn(f'data-tab="{station}"', self.html)
                self.assertIn(f'id="view-{station}"', self.html)

    def test_arrival_is_skippable_replayable_and_reduced_motion_aware(self):
        for marker in ('id="skip"', 'id="replay"', 'id="enter"',
                       "prefers-reduced-motion: reduce"):
            with self.subTest(marker=marker):
                self.assertIn(marker, self.html)
        self.assertNotRegex(self.html, r"<audio\b[^>]*autoplay")

    def test_current_candidate_is_not_misrepresented_as_live_proven(self):
        self.assertIn("Participant A's server-observed player ID", self.html)
        self.assertIn("Not verified", self.html)
        self.assertIn("Simulation Control Deck site-contract test", self.html)
        self.assertIn("Port leases are process-local coordination", self.html)
        self.assertIn('actions/runs/47693758876">CI #571 ↗', self.html)
        self.assertIn('actions/runs/47705607963">CI #583 ↗', self.html)
        self.assertIn('actions/runs/47751885251">CI #592 ↗', self.html)
        self.assertIn('actions/runs/47752991553">CI #604 ↗', self.html)
        self.assertIn('actions/runs/47753504705">CI #611 ↗', self.html)
        self.assertRegex(
            self.html,
            r'source <code>[0-9a-f]{40}</code>',
        )
        self.assertIn("CI #583", self.html)
        self.assertIn("5a8adeb13a92c77970b9ed9d1e9c969f47960ae4", self.html)
        self.assertIn("5d6472a5963c36b709866f0c03b23209e23408a7", self.html)
        self.assertIn("3eff7443c6d1d8ac60a993f8a4582e6c9c970677", self.html)
        self.assertIn("eb9f87e0e6372eca2f7db78607c85cb6a0a634e8", self.html)
        self.assertIn("CI #660", self.html)
        self.assertIn("49034197218", self.html)
        self.assertIn("Chromium browser preview #9", self.html)
        self.assertIn("49034105250", self.html)
        self.assertIn("ee8888c84498eee279799a038f19a265bd4e5ed6", self.html)
        self.assertIn("7b27fffa289b676800af55575627ca3b1713f76f", self.html)
        self.assertIn("Latest evidence:", self.html)
        self.assertIn("Schema-driven authoring", self.html)
        self.assertIn("canonical MatchDefinition", self.html)
        self.assertNotIn("CI #563", self.html)
        self.assertNotIn("70519de", self.html)
        self.assertNotIn("current production supervisor remains the legacy", self.html)
        self.assertNotIn("neutral role · evidence collection", self.html)

    def test_source_and_publication_authorities_are_linked(self):
        self.assertIn("StoryBuilder/issues/21#issuecomment-", self.html)
        for href in (
            "docs/ARCHITECTURE.md",
            "docs/SIMULATION_SERVER.md",
            "docs/OBSERVER_HOST_DESIGN.md",
            "docs/SC2_RUNTIME_PROTOCOL.md",
            "docs/FIRST_LIVE_MATCH_RUNBOOK.md",
            "docs/PAUSE_POINT.md",
            "docs/STORYBUILDER_HANDOFF.md",
            "docs/AUTHORING_PROPOSAL_CONTRACT.md",
            "docs/UPSTREAM_AUTHORING_CONTRACT_INVENTORY.md",
        ):
            with self.subTest(href=href):
                self.assertIn(href, self.html)

    def test_tabs_and_panels_have_explicit_aria_relationships(self):
        for station in ("topology", "lifecycle", "evidence", "workshop", "archive"):
            self.assertIn(f'id="tab-{station}"', self.html)
            self.assertIn(f'aria-controls="view-{station}"', self.html)
            self.assertIn(
                f'id="view-{station}" role="tabpanel" aria-labelledby="tab-{station}" tabindex="0"',
                self.html,
            )

    def test_replay_control_is_outside_the_arrival_overlay(self):
        intro_start = self.html.index('<div class="intro" id="intro"')
        replay_button = self.html.index('<button class="action replay-control" id="replay"', intro_start)
        self.assertNotIn('id="replay"', self.html[intro_start:replay_button])

    def test_pages_publication_remains_manual_only(self):
        self.assertRegex(self.pages_workflow, r"(?m)^on:\s*\n\s+workflow_dispatch:\s*$")
        self.assertNotRegex(self.pages_workflow, r"(?m)^\s+(push|pull_request):")

    def test_browser_preview_is_artifact_only(self):
        self.assertIn("actions/upload-artifact@v4", self.preview_workflow)
        self.assertNotIn("pages: write", self.preview_workflow)
        self.assertNotIn("actions/deploy-pages", self.preview_workflow)
        self.assertNotRegex(self.preview_workflow, r"(?m)^\s+environment:")


if __name__ == "__main__":
    unittest.main()
