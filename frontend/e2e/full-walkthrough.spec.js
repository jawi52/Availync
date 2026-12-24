import { Buffer } from "node:buffer";
import fs from "node:fs";
import path from "node:path";
import { test, expect } from "@playwright/test";
import { BasePage } from "./pages/BasePage.js";

const DEMO_PASSWORD = "AvailyncDemo@2026!";

test("Availync Complete Frontend E2E Walkthrough (Public, AI/NLP, Customer, Provider, Admin, Mobile)", async ({
  browser,
}) => {
  const framesDir = path.resolve("e2e/videos/frames");
  fs.rmSync(framesDir, { recursive: true, force: true });
  fs.mkdirSync(framesDir, { recursive: true });

  const context = await browser.newContext({
    viewport: { width: 1280, height: 800 },
  });
  const page = await context.newPage();
  const cdp = await context.newCDPSession(page);
  const frames = [];
  let frameIdx = 0;

  cdp.on("Page.screencastFrame", async ({ data, metadata, sessionId }) => {
    const file = path.join(
      framesDir,
      `frame_${String(++frameIdx).padStart(5, "0")}.jpg`,
    );
    fs.writeFileSync(file, Buffer.from(data, "base64"));
    frames.push({ file, ts: metadata?.timestamp || Date.now() / 1000 });
    await cdp.send("Page.screencastFrameAck", { sessionId }).catch(() => {});
  });

  await cdp.send("Page.startScreencast", {
    format: "jpeg",
    quality: 88,
    maxWidth: 1280,
    maxHeight: 800,
    everyNthFrame: 1,
  });

  const app = new BasePage(page);

  // 1. LANDING PAGE: Hero, Cookie Banner, Empty Search Validation, Describe Problem, Features, FAQ, Footer
  await app.goto("/");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await app.dismissCookiesIfVisible();
  await app.pause(500);

  // Empty search validation
  await page
    .getByRole("button", { name: /search/i })
    .first()
    .click();
  await expect(
    page.getByText(/please type something to search/i),
  ).toBeVisible();
  await app.pause(500);

  // Autocomplete preview
  const heroInput = page.getByLabel("Search for a provider");
  await heroInput.fill("Elec");
  await app.pause(500);
  await heroInput.fill("");

  // Describe your problem tab
  await page.getByRole("tab", { name: /describe your problem/i }).click();
  await page
    .getByLabel("Describe your problem")
    .fill("My AC is not cooling properly in Lahore");
  await page.getByRole("button", { name: /match categories/i }).click();
  await app.pause(900);

  // Scroll down landing page (features, FAQ, footer)
  await page.evaluate(() => window.scrollTo({ top: 900, behavior: "smooth" }));
  await app.pause(600);
  await page.evaluate(() =>
    window.scrollTo({ top: document.body.scrollHeight, behavior: "smooth" }),
  );
  await app.pause(600);

  // Back to top button if visible
  const topBtn = page.getByRole("button", { name: /back to top/i });
  if (await topBtn.isVisible().catch(() => false)) {
    await topBtn.click();
    await app.pause(500);
  }

  // 2. LEGAL & EXPLORE PAGES
  await app.goto("/legal");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await app.pause(500);

  await app.goto("/explore");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await app.pause(600);

  // 3. NLP SMART SEARCH + DSA SEARCH + PROVIDER PROFILE
  await app.goto("/search");
  const nlqInput = page.getByLabel("Natural language service search");
  await nlqInput.fill("Mujhe Gulberg mein plumber chahiye");
  await page.getByRole("button", { name: /ai search/i }).click();
  await expect(page.getByText(/showing \d+ ranked professionals/i)).toBeVisible(
    { timeout: 20_000 },
  );
  await app.pause(900);

  // View first provider profile
  const viewProfileLink = page
    .getByRole("link", { name: /view profile/i })
    .first();
  await expect(viewProfileLink).toBeVisible();
  await viewProfileLink.click();
  await page.waitForURL("**/providers/**");
  await app.pause(900);

  // 4. TEAM BUILDER
  await app.goto("/team-builder");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await app.pause(700);

  // 5. FLOATING AI ASSISTANT WIDGET (Gemini Q&A + Clear)
  const aiFab = page.getByRole("button", {
    name: /open availync ai assistant/i,
  });
  await expect(aiFab).toBeVisible();
  await aiFab.click();
  const aiDialog = page.getByRole("dialog", { name: /availync ai assistant/i });
  await expect(aiDialog).toBeVisible();
  await page
    .getByLabel("Ask Availync AI Assistant")
    .fill("How do provider offers work?");
  await page.getByRole("button", { name: /send message/i }).click();
  await expect(aiDialog.locator(".av-ai-msg-bot").first()).toBeVisible({
    timeout: 25_000,
  });
  await app.pause(900);
  await page.getByRole("button", { name: /close assistant/i }).click();
  await app.pause(400);

  // 6. CUSTOMER DASHBOARD & ALL CUSTOMER PAGES (navigate via sidebar links like a real user)
  await app.login("customer.demo@availync.local", DEMO_PASSWORD);
  await expect(
    page.getByRole("heading", { name: /dashboard/i }).first(),
  ).toBeVisible();
  await app.pause(700);

  for (const label of ["My requests", "Jobs", "Messages", "Notifications"]) {
    const link = page.getByRole("link", { name: label, exact: true }).first();
    if (await link.isVisible().catch(() => false)) {
      await link.click();
      await app.pause(550);
    }
  }
  await app.logoutFromSidebar();

  // 7. PROVIDER DASHBOARD & ALL PROVIDER PAGES
  await app.login("provider.demo@availync.local", DEMO_PASSWORD);
  await expect(
    page.getByRole("heading", { name: /provider dashboard/i }),
  ).toBeVisible();
  await app.pause(700);

  for (const label of [
    "Requests",
    "Jobs",
    "Availability",
    "Listings",
    "Portfolio",
  ]) {
    const link = page.getByRole("link", { name: label, exact: true }).first();
    if (await link.isVisible().catch(() => false)) {
      await link.click();
      await app.pause(550);
    }
  }
  await app.logoutFromSidebar();

  // 8. ADMIN DASHBOARD & ALL ADMIN PAGES
  await app.login("admin.demo@availync.local", DEMO_PASSWORD);
  await expect(
    page.getByRole("heading", { name: /admin dashboard/i }),
  ).toBeVisible();
  await app.pause(800);

  for (const label of ["Announcements", "Users", "Reviews"]) {
    const link = page.getByRole("link", { name: label, exact: true }).first();
    if (await link.isVisible().catch(() => false)) {
      await link.click();
      await app.pause(550);
    }
  }

  // 9. MOBILE VIEWPORT (390x844): HAMBURGER MENU + AI ASSISTANT
  await page
    .getByRole("link", { name: "Dashboard", exact: true })
    .first()
    .click();
  await app.pause(500);
  await page.setViewportSize({ width: 390, height: 844 });
  await app.pause(400);
  const openMenuBtn = page.getByRole("button", {
    name: /open dashboard menu/i,
  });
  await expect(openMenuBtn).toBeVisible();
  await openMenuBtn.click();
  await app.pause(600);
  await page.getByRole("button", { name: /close dashboard menu/i }).click();
  await app.pause(400);

  await page
    .getByRole("button", { name: /open availync ai assistant/i })
    .click();
  await expect(
    page.getByRole("dialog", { name: /availync ai assistant/i }),
  ).toBeVisible();
  await app.pause(700);

  await cdp.send("Page.stopScreencast").catch(() => {});
  await context.close();

  const listPath = path.join(framesDir, "frames.txt");
  const lines = [];
  for (let i = 0; i < frames.length; i++) {
    const cur = frames[i];
    const next = frames[i + 1];
    const dur = next ? Math.min(2.0, Math.max(0.05, next.ts - cur.ts)) : 0.5;
    lines.push(`file '${cur.file.replace(/\\/g, "/")}'`);
    lines.push(`duration ${dur.toFixed(3)}`);
  }
  if (frames.length > 0) {
    lines.push(`file '${frames[frames.length - 1].file.replace(/\\/g, "/")}'`);
  }
  fs.writeFileSync(listPath, lines.join("\n"), "utf8");
  console.log(`CAPTURED_FRAMES=${frames.length} LIST=${listPath}`);
});
