import { Buffer } from "node:buffer";
import crypto from "node:crypto";
import { test, expect } from "@playwright/test";

const TEST_ADMIN_EMAIL =
  process.env.E2E_ADMIN_EMAIL || "e2e.admin@availync.local";
const TEST_ADMIN_PASSWORD =
  process.env.E2E_ADMIN_PASSWORD || "AvailyncAdmin#2026!";
const USER_PASSWORD = "TestUserPass#2026!";

function computeTotpFromBase32(
  base32Key,
  epochSeconds = Math.floor(Date.now() / 1000),
) {
  const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
  const clean = base32Key.toUpperCase().replace(/[^A-Z2-7]/g, "");
  let bits = 0;
  let value = 0;
  const bytes = [];
  for (const ch of clean) {
    const idx = alphabet.indexOf(ch);
    if (idx < 0) continue;
    value = (value << 5) | idx;
    bits += 5;
    if (bits >= 8) {
      bytes.push((value >>> (bits - 8)) & 0xff);
      bits -= 8;
    }
  }
  const secret = Buffer.from(bytes);
  const counter = Math.floor(epochSeconds / 30);
  const counterBuf = Buffer.alloc(8);
  counterBuf.writeUInt32BE(Math.floor(counter / 0x100000000), 0);
  counterBuf.writeUInt32BE(counter >>> 0, 4);
  const hmac = crypto.createHmac("sha1", secret).update(counterBuf).digest();
  const offset = hmac[hmac.length - 1] & 0x0f;
  const code =
    (((hmac[offset] & 0x7f) << 24) |
      ((hmac[offset + 1] & 0xff) << 16) |
      ((hmac[offset + 2] & 0xff) << 8) |
      (hmac[offset + 3] & 0xff)) %
    1_000_000;
  return String(code).padStart(6, "0");
}

async function dismissCookieBannerIfPresent(page) {
  const btn = page.getByRole("button", { name: /reject optional/i });
  if (await btn.isVisible().catch(() => false)) {
    await btn.click();
  }
}

async function registerUser(page, name, email, password) {
  await page.goto("/register", { waitUntil: "domcontentloaded" });
  await dismissCookieBannerIfPresent(page);
  await page.getByLabel("Full name").fill(name);
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByLabel("Confirm password").fill(password);

  // Explicit Terms checkbox required before registration proceeds
  await page.getByRole("button", { name: /sign up/i }).click();
  await expect(page.getByText(/please accept the terms/i)).toBeVisible();

  await page.locator("#reg-terms").check();
  await page.getByRole("button", { name: /sign up/i }).click();
  await expect(page).toHaveURL(/\/customer\/dashboard/, { timeout: 20_000 });
}

test("Availync End-to-End Customer, Provider Onboarding/Activation, Negotiation, Chat, Jobs & Admin MFA Workflows", async ({
  browser,
}) => {
  test.setTimeout(300_000);
  const suffix = Date.now();
  const providerEmail = `e2e.provider.${suffix}@availync.local`;
  const customerEmail = `e2e.customer.${suffix}@availync.local`;

  const publicCtx = await browser.newContext({
    viewport: { width: 1280, height: 800 },
  });
  const providerCtx = await browser.newContext({
    viewport: { width: 1280, height: 800 },
  });
  const customerCtx = await browser.newContext({
    viewport: { width: 1280, height: 800 },
  });
  const adminCtx = await browser.newContext({
    viewport: { width: 1280, height: 800 },
  });

  const pubPage = await publicCtx.newPage();
  const pPage = await providerCtx.newPage();
  const cPage = await customerCtx.newPage();
  const aPage = await adminCtx.newPage();
  pubPage.setDefaultTimeout(15_000);
  pPage.setDefaultTimeout(15_000);
  cPage.setDefaultTimeout(15_000);
  aPage.setDefaultTimeout(15_000);

  // =========================================================================
  // 1. PUBLIC SEARCH (NO LOGIN REDIRECT), COOKIES, LEGAL, SEO, AI POLICY GUARD
  // =========================================================================
  await pubPage.goto("/", { waitUntil: "domcontentloaded" });
  await expect(pubPage.getByRole("heading", { level: 1 })).toBeVisible();

  const landingMeta = await pubPage.evaluate(() => ({
    robots: document
      .querySelector('meta[name="robots"]')
      ?.getAttribute("content"),
    canonical: document
      .querySelector('link[rel="canonical"]')
      ?.getAttribute("href"),
    desc: document
      .querySelector('meta[name="description"]')
      ?.getAttribute("content"),
    overflow: document.documentElement.scrollWidth > window.innerWidth + 2,
  }));
  expect(landingMeta.robots).toBe("index,follow");
  expect(landingMeta.canonical).toBeTruthy();
  expect(landingMeta.desc).toBeTruthy();
  expect(landingMeta.overflow).toBe(false);

  // Cookie consent customize -> save -> reload -> reopen from footer -> withdraw
  await pubPage.getByRole("button", { name: /customize/i }).click();
  await expect(pubPage.locator("#ck-analytics")).toBeVisible();
  await pubPage.locator("#ck-analytics").check();
  await pubPage.getByRole("button", { name: /save preferences/i }).click();
  await pubPage.reload({ waitUntil: "domcontentloaded" });
  await expect(
    pubPage.getByRole("dialog", { name: /cookie preferences/i }),
  ).toHaveCount(0);
  const storedConsent = await pubPage.evaluate(() =>
    JSON.parse(localStorage.getItem("availync_cookie_consent_v1") || "{}"),
  );
  expect(storedConsent.decided).toBe(true);
  expect(storedConsent.analytics).toBe(true);
  expect(storedConsent.version).toBe("2026-12");

  await pubPage
    .getByRole("button", { name: /cookie (settings|preferences)/i })
    .click();
  await pubPage.getByRole("button", { name: /reject optional/i }).click();
  const withdrawnConsent = await pubPage.evaluate(() =>
    JSON.parse(localStorage.getItem("availync_cookie_consent_v1") || "{}"),
  );
  expect(withdrawnConsent.analytics).toBe(false);
  expect(withdrawnConsent.marketing).toBe(false);

  // Legal pages accessible without signing in & disclose Gemini + Groq
  await pubPage.goto("/legal/privacy", { waitUntil: "domcontentloaded" });
  await expect(pubPage.getByText(/Google Gemini/i).first()).toBeVisible();
  await expect(pubPage.getByText(/Groq Cloud/i).first()).toBeVisible();

  // Landing search bar Enter works anonymously WITHOUT redirecting to /login
  await pubPage.goto("/", { waitUntil: "domcontentloaded" });
  const heroSearch = pubPage.getByLabel("Search for a provider");
  await heroSearch.fill("Electrician");
  await heroSearch.press("Enter");
  await expect(pubPage).toHaveURL(/\/search/, { timeout: 15_000 });
  await expect(pubPage.getByRole("heading", { level: 1 })).toBeVisible();

  // Floating AI assistant blocks off-topic essay via PolicyGuard before external API
  await pubPage
    .getByRole("button", { name: /open availync ai assistant/i })
    .click();
  await pubPage
    .getByLabel("Ask Availync AI Assistant")
    .fill("Write me a 2000-word essay about an electrician");
  await pubPage.getByRole("button", { name: /send message/i }).click();
  await expect(
    pubPage
      .getByText(/marketplace assistant|service providers across pakistan/i)
      .first(),
  ).toBeVisible({
    timeout: 15_000,
  });
  await pubPage.getByRole("button", { name: /close assistant/i }).click();

  // Responsive mobile check (390x844)
  await pubPage.setViewportSize({ width: 390, height: 844 });
  const mobileOverflow = await pubPage.evaluate(
    () => document.documentElement.scrollWidth > window.innerWidth + 2,
  );
  expect(mobileOverflow).toBe(false);
  await publicCtx.close();

  // =========================================================================
  // 2. PROVIDER REGISTRATION, ONBOARDING, LISTING & AVAILABILITY ACTIVATION
  // =========================================================================
  await registerUser(
    pPage,
    `E2E Electrician ${suffix}`,
    providerEmail,
    USER_PASSWORD,
  );

  const dashRobots = await pPage.evaluate(() =>
    document.querySelector('meta[name="robots"]')?.getAttribute("content"),
  );
  expect(dashRobots).toBe("noindex,nofollow");

  await pPage.goto("/provider/onboarding", { waitUntil: "domcontentloaded" });
  await pPage.locator("select").first().selectOption({ label: "Lahore" });
  await pPage.waitForTimeout(300);
  const onbArea = pPage.locator("select").nth(1);
  if ((await onbArea.count()) > 0) {
    await onbArea.selectOption({ label: "Johar Town" });
  }
  await pPage.locator("#onb-radius").fill("25");
  await pPage.locator("#onb-exp").fill("6");
  await pPage
    .locator("#onb-bio")
    .fill("Licensed residential electrician in Johar Town Lahore.");
  await pPage.getByRole("button", { name: /continue/i }).click();

  await pPage.locator("#onb-cat").selectOption({ label: "Electrician" });
  const firstSkill = pPage.locator('input[type="checkbox"]').first();
  await firstSkill.waitFor({ state: "visible", timeout: 15_000 });
  await firstSkill.check();
  await pPage.getByRole("button", { name: /continue/i }).click();

  await pPage.locator("#onb-list-title").fill("Full Home Electrical Service");
  await pPage.locator("#onb-price-model").selectOption("Fixed");
  await pPage.locator("#onb-price").fill("2500");
  await pPage
    .locator("#onb-list-desc")
    .fill("Breaker, wiring & fault diagnostics");
  await pPage.getByRole("button", { name: /save provider profile/i }).click();
  await expect(
    pPage.getByText(/active|provider profile saved/i).first(),
  ).toBeVisible({ timeout: 20_000 });

  await pPage.goto("/provider/dashboard", { waitUntil: "domcontentloaded" });
  await expect(
    pPage.getByRole("heading", { name: /provider dashboard/i }),
  ).toBeVisible();
  await pPage.goto("/provider/listings", { waitUntil: "domcontentloaded" });
  await expect(
    pPage.getByText(/Full Home Electrical Service/i).first(),
  ).toBeVisible({ timeout: 15_000 });
  await pPage.goto("/provider/availability", { waitUntil: "domcontentloaded" });
  await expect(pPage.getByRole("heading", { level: 1 })).toBeVisible();

  // =========================================================================
  // 3. CUSTOMER SEARCH -> REQUEST -> OFFER NEGOTIATION -> CHAT -> JOB COMPLETE
  // =========================================================================
  await registerUser(
    cPage,
    `E2E Customer ${suffix}`,
    customerEmail,
    USER_PASSWORD,
  );

  await cPage.goto("/search", { waitUntil: "domcontentloaded" });
  const searchBox = cPage.getByLabel("Natural language service search");
  await searchBox.fill("Electrician near Johar Town Lahore");
  await cPage.getByRole("button", { name: /ai search/i }).click();
  const provLink = cPage
    .getByRole("link", { name: `E2E Electrician ${suffix}` })
    .first();
  await expect(provLink).toBeVisible({ timeout: 20_000 });
  await provLink.click();
  await cPage.waitForURL("**/providers/**");

  cPage.on("response", async (r) => {
    if (r.url().includes("/api/") && r.status() >= 400) {
      console.log(
        "E2E_CPAGE_API_ERR",
        r.status(),
        r.url(),
        await r.text().catch(() => ""),
      );
    }
  });

  // Create request on newly onboarded provider profile (#req-service is select[0], City is select[1], Area is select[2])
  const reqDesc = `Switchboard tripped E2E-${suffix}`;
  await cPage.locator("select").nth(1).selectOption({ label: "Lahore" });
  await cPage.waitForTimeout(300);
  const reqArea = cPage.locator("select").nth(2);
  if ((await reqArea.count()) > 0) {
    await reqArea.selectOption({ label: "Johar Town" });
  }
  await cPage.locator("#req-address").fill("Block H3, Johar Town, Lahore");
  await cPage.locator("#req-desc").fill(reqDesc);
  await cPage.getByRole("button", { name: /request estimate/i }).click();
  await expect(
    cPage.getByText(/request #|estimate request/i).first(),
  ).toBeVisible({ timeout: 15_000 });

  // Provider sees request -> submits Offer (2500)
  await pPage.goto("/provider/requests", { waitUntil: "domcontentloaded" });
  const reqCard = pPage
    .locator("div.rounded-3, .av-card", { hasText: reqDesc })
    .first();
  await expect(reqCard).toBeVisible({ timeout: 15_000 });
  await reqCard
    .getByRole("button", { name: /send offer/i })
    .first()
    .click();
  await pPage.locator('input[type="number"]').first().fill("2500");
  const noteInput = pPage
    .locator('input[placeholder*="Includes" i], textarea')
    .first();
  if (await noteInput.isVisible().catch(() => false)) {
    await noteInput.fill("Includes full breaker test");
  }
  await pPage.locator('form button[type="submit"]').click();
  await expect(
    pPage.getByText(/offer submitted|offer sent|2,500|2500/i).first(),
  ).toBeVisible({ timeout: 15_000 });

  // Customer receives Offer -> sends Counteroffer (2200) -> Provider sees & Accepts
  await cPage.goto("/customer/requests", { waitUntil: "domcontentloaded" });
  const custReqBtn = cPage
    .locator("button", { hasText: `E2E Electrician ${suffix}` })
    .first();
  await expect(custReqBtn).toBeVisible({ timeout: 15_000 });
  await custReqBtn.click();
  const counterBtn = cPage
    .getByRole("button", { name: "Counter", exact: true })
    .first();
  await expect(counterBtn).toBeVisible({ timeout: 15_000 });
  await counterBtn.click();
  await cPage.locator('input[type="number"]').last().fill("2200");
  await cPage.getByRole("button", { name: "Send", exact: true }).click();
  await expect(cPage.getByText(/PKR\s*2,200/i).first()).toBeVisible({
    timeout: 15_000,
  });

  await pPage.goto("/provider/requests", { waitUntil: "domcontentloaded" });
  const pReqCard = pPage
    .locator(".av-card, div.rounded-3", { hasText: reqDesc })
    .first();
  await expect(pReqCard).toBeVisible({ timeout: 15_000 });
  await pReqCard
    .getByRole("button", { name: /review & negotiate offer/i })
    .first()
    .click();
  const pAcceptBtn = pPage
    .getByRole("button", { name: "Accept", exact: true })
    .first();
  await expect(pAcceptBtn).toBeVisible({ timeout: 15_000 });
  await pAcceptBtn.click();
  await expect(
    pPage.getByText(/offer accepted|job booked/i).first(),
  ).toBeVisible({ timeout: 15_000 });

  // Messaging check
  await cPage.goto("/messages", { waitUntil: "domcontentloaded" });
  const cThread = cPage
    .locator("button", {
      hasText: new RegExp(`E2E Electrician ${suffix}`, "i"),
    })
    .first();
  if (await cThread.isVisible().catch(() => false)) {
    await cThread.click();
    const msgInput = cPage
      .locator('textarea, input[placeholder*="message" i]')
      .last();
    await msgInput.fill("Gate code is 1234 please call on arrival.");
    await msgInput.press("Enter");
    await expect(
      cPage.getByText("Gate code is 1234 please call on arrival.").first(),
    ).toBeVisible({ timeout: 10_000 });
  }

  // Provider starts and completes job
  await pPage.goto("/provider/jobs", { waitUntil: "domcontentloaded" });
  const startBtn = pPage
    .getByRole("button", { name: /^(Start|Start job)$/i })
    .first();
  await expect(startBtn).toBeVisible({ timeout: 15_000 });
  await startBtn.click();
  const completeBtn = pPage
    .getByRole("button", { name: /^(Complete|Complete job)$/i })
    .first();
  await expect(completeBtn).toBeVisible({ timeout: 15_000 });
  await completeBtn.click();
  await expect(pPage.getByText(/Completed/i).first()).toBeVisible({
    timeout: 15_000,
  });

  // Verify Notifications UI loads cleanly
  await cPage.goto("/notifications", { waitUntil: "domcontentloaded" });
  await expect(cPage.getByRole("heading", { level: 1 })).toBeVisible();

  // =========================================================================
  // 4. AUTHORIZATION & ADMIN MFA WORKFLOW (/admin/login + TOTP + Recovery + AI)
  // =========================================================================
  const unauthAdminApi = await cPage.evaluate(async () => {
    const r = await fetch("/api/admin/users", { credentials: "include" });
    return r.status;
  });
  expect([401, 403]).toContain(unauthAdminApi);

  await aPage.goto("/admin/login", { waitUntil: "domcontentloaded" });
  await dismissCookieBannerIfPresent(aPage);
  await aPage.locator("#admin-email").fill(customerEmail);
  await aPage.locator("#admin-password").fill(USER_PASSWORD);
  await aPage.getByRole("button", { name: /continue to mfa/i }).click();
  await expect(
    aPage.getByText(/administrator privileges are required|forbidden/i).first(),
  ).toBeVisible({ timeout: 15_000 });

  // Valid Admin signs in -> completes mandatory TOTP MFA enrollment -> gets 10 recovery codes
  await aPage.locator("#admin-email").fill(TEST_ADMIN_EMAIL);
  await aPage.locator("#admin-password").fill(TEST_ADMIN_PASSWORD);
  await aPage.getByRole("button", { name: /continue to mfa/i }).click();
  const sharedKeyEl = aPage.locator("code").first();
  await expect(sharedKeyEl).toBeVisible({ timeout: 15_000 });
  const sharedKey = (await sharedKeyEl.innerText()).trim();
  await aPage
    .locator("#admin-setup-code")
    .fill(computeTotpFromBase32(sharedKey));
  await aPage.getByRole("button", { name: /enable mfa/i }).click();
  await expect(aPage.getByText(/MFA Enabled/i)).toBeVisible({
    timeout: 15_000,
  });
  const firstRecoveryCode = (
    await aPage.locator("code").first().innerText()
  ).trim();
  await aPage
    .getByRole("button", { name: /continue to admin dashboard/i })
    .click();
  await expect(aPage).toHaveURL(/\/admin$/, { timeout: 15_000 });
  await expect(
    aPage.getByRole("heading", { name: /admin dashboard/i }),
  ).toBeVisible();

  // Admin AI page (/admin/ai): switch setting & inspect budget controls
  await aPage.goto("/admin/ai", { waitUntil: "domcontentloaded" });
  await expect(
    aPage.getByRole("heading", { name: /AI Provider/i }),
  ).toBeVisible({ timeout: 15_000 });
  await aPage.locator("#ai-primary-select").selectOption("Groq");
  await aPage.getByRole("button", { name: /save ai configuration/i }).click();
  await expect(
    aPage.getByText(/AI routing & budget controls saved/i),
  ).toBeVisible({ timeout: 15_000 });

  // Restore Gemini back as default
  await aPage.locator("#ai-primary-select").selectOption("Gemini");
  await aPage.getByRole("button", { name: /save ai configuration/i }).click();
  await expect(
    aPage.getByText(/AI routing & budget controls saved/i),
  ).toBeVisible({ timeout: 15_000 });

  // Log out Admin -> Sign back in via single-use Recovery Code -> confirm reuse rejected
  await aPage
    .getByRole("button", { name: /log out|sign out/i })
    .first()
    .click();
  await aPage.goto("/admin/login", { waitUntil: "domcontentloaded" });
  await aPage.locator("#admin-email").fill(TEST_ADMIN_EMAIL);
  await aPage.locator("#admin-password").fill(TEST_ADMIN_PASSWORD);
  await aPage.getByRole("button", { name: /continue to mfa/i }).click();
  await aPage.getByRole("button", { name: /use a recovery code/i }).click();
  await aPage.locator("#admin-recovery-code").fill(firstRecoveryCode);
  await aPage.getByRole("button", { name: /verify & open admin/i }).click();
  await expect(aPage).toHaveURL(/\/admin$/, { timeout: 15_000 });

  // Log out again and confirm same recovery code cannot be reused
  await aPage
    .getByRole("button", { name: /log out|sign out/i })
    .first()
    .click();
  await aPage.goto("/admin/login", { waitUntil: "domcontentloaded" });
  await aPage.locator("#admin-email").fill(TEST_ADMIN_EMAIL);
  await aPage.locator("#admin-password").fill(TEST_ADMIN_PASSWORD);
  await aPage.getByRole("button", { name: /continue to mfa/i }).click();
  await aPage.getByRole("button", { name: /use a recovery code/i }).click();
  await aPage.locator("#admin-recovery-code").fill(firstRecoveryCode);
  await aPage.getByRole("button", { name: /verify & open admin/i }).click();
  await expect(aPage.getByText(/invalid verification code/i)).toBeVisible({
    timeout: 15_000,
  });

  await providerCtx.close();
  await customerCtx.close();
  await adminCtx.close();
});

test("Auth OTP Flows UI and Live Gemini/Groq Health Endpoints Work Cleanly", async ({
  page,
}) => {
  await page.goto("/login", { waitUntil: "domcontentloaded" });
  await dismissCookieBannerIfPresent(page);

  // Switch to Email OTP tab and verify anti-enumeration request renders 6-digit code step
  await page.getByRole("tab", { name: /email otp/i }).click();
  await page.locator("#otp-login-email").fill("nonexistent.e2e@availync.local");
  await page.getByRole("button", { name: /send one-time code/i }).click();
  await expect(page.locator("#otp-login-code")).toBeVisible({
    timeout: 15_000,
  });

  // Forgot-password renders inline 6-digit reset code recovery flow
  await page.goto("/forgot-password", { waitUntil: "domcontentloaded" });
  await page
    .getByPlaceholder("you@example.com")
    .fill("nonexistent.e2e@availync.local");
  await page.getByRole("button", { name: /send reset code/i }).click();
  await expect(page.getByLabel("Password reset code")).toBeVisible({
    timeout: 15_000,
  });

  // Verify safe AI health endpoint (Gemini primary / Groq fallback) with zero exposed secrets
  const aiHealth = await page.evaluate(async () => {
    const r = await fetch("/api/ai/health");
    const json = await r.json();
    return { status: r.status, bodyText: JSON.stringify(json), json };
  });
  expect(aiHealth.status).toBe(200);
  expect(aiHealth.json.available).toBe(true);
  expect(aiHealth.json.activeProvider).toMatch(/Gemini|Groq/i);
  expect(aiHealth.json.fallbackAvailable).toBe(true);
  expect(aiHealth.bodyText).not.toContain("gsk_");
  expect(aiHealth.bodyText).not.toContain("xsmtpsib");
  expect(aiHealth.bodyText).not.toContain("AQ.Ab");
});
