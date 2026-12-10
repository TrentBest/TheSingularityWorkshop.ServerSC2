import assert from "node:assert/strict";
import fs from "node:fs";
import { chromium } from "playwright";

const baseUrl = process.env.SITE_PREVIEW_URL ?? "http://127.0.0.1:4173/";
const stations = ["topology", "lifecycle", "evidence", "workshop", "archive"];
const pageErrors = [];
const screenshots = [];
fs.mkdirSync("artifacts", { recursive: true });

const browser = await chromium.launch({ headless: true });
try {
  const desktop = await browser.newContext({
    viewport: { width: 1440, height: 1000 },
    reducedMotion: "no-preference"
  });
  const page = await desktop.newPage();
  page.on("pageerror", error => pageErrors.push(error.message));

  const response = await page.goto(baseUrl, { waitUntil: "networkidle" });
  assert.equal(response?.status(), 200, "The static site must return HTTP 200.");
  assert.equal(await page.title(), "ServerSC2 // Simulation Control Deck");
  assert.equal(await page.locator("[data-tab]").count(), 5, "All five stations must be present.");
  assert.equal(await page.locator(".view").count(), 5, "All five station panels must be present.");
  for (const station of stations) {
    const tab = page.locator(`[data-tab="${station}"]`);
    const panel = page.locator(`#view-${station}`);
    assert.equal(await tab.getAttribute("aria-controls"), `view-${station}`);
    assert.equal(await panel.getAttribute("aria-labelledby"), `tab-${station}`);
    assert.equal(await panel.getAttribute("tabindex"), "0");
  }
  assert.equal(await page.locator("#view-topology").evaluate(el => el.classList.contains("active")), true);
  assert.equal(await page.locator("audio[autoplay]").count(), 0, "The arrival must never autoplay audio.");

  await page.locator("#skip").click();
  await page.locator("#intro").waitFor({ state: "hidden" });
  assert.equal(await page.locator("#intro").evaluate(el => el.classList.contains("hidden")), true,
    "Skip must close the arrival overlay.");
  assert.equal(await page.locator("#replay").isVisible(), true, "Replay must become available after entry.");

  await page.locator("#replay").click();
  await page.locator("#intro").waitFor({ state: "visible" });
  assert.equal(await page.locator("#intro").evaluate(el => el.classList.contains("hidden")), false,
    "Replay must reopen the arrival overlay.");
  await page.locator("#enter").click();
  await page.locator("#intro").waitFor({ state: "hidden" });
  assert.equal(await page.locator("#intro").evaluate(el => el.classList.contains("hidden")), true,
    "Enter must close the arrival overlay.");

  for (const station of stations) {
    const tab = page.locator(`[data-tab="${station}"]`);
    await tab.click();
    assert.equal(await tab.getAttribute("aria-selected"), "true", `${station} tab must be selected.`);
    assert.equal(await page.locator(`#view-${station}`).evaluate(el => el.classList.contains("active")), true,
      `${station} panel must be active.`);
    const screenshot = `artifacts/desktop-${station}.png`;
    await page.screenshot({ path: screenshot, fullPage: true });
    screenshots.push(screenshot);
  }

  const topologyTab = page.locator('[data-tab="topology"]');
  await topologyTab.focus();
  await topologyTab.press("ArrowRight");
  const lifecycleTab = page.locator('[data-tab="lifecycle"]');
  assert.equal(await lifecycleTab.evaluate(el => document.activeElement === el), true,
    "ArrowRight must move focus to the next station.");
  assert.equal(await lifecycleTab.getAttribute("aria-selected"), "true",
    "ArrowRight must select the next station.");
  assert.equal(await lifecycleTab.getAttribute("tabindex"), "0", "The selected tab must be the only tab stop.");
  const archiveTab = page.locator('[data-tab="archive"]');
  await lifecycleTab.press("End");
  assert.equal(await archiveTab.evaluate(el => document.activeElement === el), true,
    "End must move focus to the final station.");
  await archiveTab.press("Home");
  assert.equal(await topologyTab.evaluate(el => document.activeElement === el), true,
    "Home must move focus to the first station.");

  const mobile = await browser.newContext({
    viewport: { width: 390, height: 844 },
    isMobile: true,
    deviceScaleFactor: 1
  });
  const mobilePage = await mobile.newPage();
  mobilePage.on("pageerror", error => pageErrors.push(error.message));
  await mobilePage.goto(baseUrl, { waitUntil: "networkidle" });
  await mobilePage.locator("#skip").click();
  await mobilePage.locator("#intro").waitFor({ state: "hidden" });
  const dimensions = await mobilePage.evaluate(() => ({
    viewport: window.innerWidth,
    document: document.documentElement.scrollWidth,
    body: document.body.scrollWidth
  }));
  assert.ok(Math.max(dimensions.document, dimensions.body) <= dimensions.viewport,
    `Mobile layout must not overflow horizontally: ${JSON.stringify(dimensions)}`);
  const mobileScreenshot = "artifacts/mobile-overview.png";
  await mobilePage.screenshot({ path: mobileScreenshot, fullPage: true });
  screenshots.push(mobileScreenshot);

  const reduced = await browser.newContext({ reducedMotion: "reduce" });
  const reducedPage = await reduced.newPage();
  reducedPage.on("pageerror", error => pageErrors.push(error.message));
  await reducedPage.goto(baseUrl, { waitUntil: "networkidle" });
  await reducedPage.locator("#intro").waitFor({ state: "hidden" });
  assert.equal(await reducedPage.locator("#intro").evaluate(el => el.classList.contains("hidden")), true,
    "Reduced-motion preference must enter directly without the animated arrival.");
  assert.equal(await reducedPage.locator("#replay").isVisible(), true,
    "Reduced-motion entry must still expose replay.");

  assert.deepEqual(pageErrors, [], "No page-level JavaScript exceptions are allowed.");
  const report = {
    schema: "server-sc2.pages-preview.v1",
    title: await page.title(),
    stations,
    arrival: ["skip", "replay", "enter"],
    keyboardNavigation: ["ArrowRight", "End", "Home"],
    reducedMotion: "direct-entry",
    mobileViewport: dimensions,
    pageErrors,
    screenshots,
    deployment: "not-performed"
  };
  fs.writeFileSync("artifacts/browser-preview-report.json", JSON.stringify(report, null, 2));
  console.log(`PASS: ${stations.length} stations, arrival controls, keyboard navigation, reduced motion, mobile layout, and no page errors.`);
  console.log(JSON.stringify(report, null, 2));

  await reduced.close();
  await mobile.close();
  await desktop.close();
} finally {
  await browser.close();
}
