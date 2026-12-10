# Simulation Control Deck browser preview

The browser-preview workflow validates the repository-owned `site/` experience in Chromium and uploads screenshots plus a machine-readable report as a GitHub Actions artifact.

## What it verifies

- HTTP 200 and the expected Simulation Control Deck title.
- All five instrument stations and their matching panels.
- The arrival sequence's Skip and Enter controls, plus a persistent Replay control outside the dismissible overlay; no autoplay audio.
- Station selection, tab/panel ARIA linkage, roving tab stops, and ArrowRight/ArrowLeft/Home/End navigation with visible keyboard focus.
- Direct entry when the browser requests reduced motion.
- No horizontal overflow at a 390px mobile viewport.
- No page-level JavaScript exceptions.
- Desktop screenshots for all five stations and a mobile overview.

Playwright is pinned to 1.65.2 and Chromium is installed by the workflow. The artifact is retained for 14 days.

## Publication boundary

This workflow is a **review build only**. It has `contents: read` permission, uploads an artifact, and has no Pages deployment permission or deployment action. The separate `.github/workflows/pages.yml` remains `workflow_dispatch` only and requires its existing governed authorization before publication.

A passing browser preview proves that the source artifact behaves in the tested Chromium contexts. It does not prove a public Pages route, other browsers/devices, live SC2 behavior, or deployment.
