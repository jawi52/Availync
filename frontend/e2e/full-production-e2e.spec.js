import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { expect, test } from '@playwright/test';

const ARTIFACT_DIR = 'C:\\Users\\Muhammad Rayan\\.gemini\\antigravity\\brain\\bc5160ce-b458-4e31-a56c-ff14f5de46b8';
const QR_SCREENSHOT_PATH = path.join(ARTIFACT_DIR, 'admin_mfa_qr_enrollment.png');
const QR_RAW_PNG_PATH = path.join(ARTIFACT_DIR, 'scratch', 'admin_mfa_qr_raw.png');

const ADMIN_EMAIL = process.env.E2E_PROD_ADMIN_EMAIL || 'prod-mfa-e2e@availync.local';
const ADMIN_PASS = process.env.E2E_PROD_ADMIN_PASSWORD || 'TempProdAdmin#2026!';
const CUST_EMAIL = process.env.E2E_CUST_EMAIL || 'cust-e2e@availync.local';
const CUST_PASS = process.env.E2E_CUST_PASSWORD || 'TempCustE2e#2026!';
const PROV_EMAIL = process.env.E2E_PROV_EMAIL || 'prov-e2e@availync.local';
const PROV_PASS = process.env.E2E_PROV_PASSWORD || 'TempProvE2e#2026!';
const PROV_ID = process.env.E2E_PROV_ID || '';

function base32ToBuffer(base32) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const clean = base32.toUpperCase().replace(/[^A-Z2-7]/g, '');
  let bits = 0;
  let value = 0;
  const bytes = [];
  for (const ch of clean) {
    const idx = alphabet.indexOf(ch);
    if (idx === -1) continue;
    value = (value << 5) | idx;
    bits += 5;
    if (bits >= 8) {
      bytes.push((value >>> (bits - 8)) & 0xff);
      bits -= 8;
    }
  }
  return Buffer.from(bytes);
}

function computeTotp(base32Secret, nowMs = Date.now()) {
  const key = base32ToBuffer(base32Secret);
  const counter = Math.floor(nowMs / 1000 / 30);
  const buf = Buffer.alloc(8);
  buf.writeUInt32BE(Math.floor(counter / 0x100000000), 0);
  buf.writeUInt32BE(counter >>> 0, 4);
  const hmac = crypto.createHmac('sha1', key).update(buf).digest();
  const offset = hmac[hmac.length - 1] & 0x0f;
  const code =
    (((hmac[offset] & 0x7f) << 24) |
      ((hmac[offset + 1] & 0xff) << 16) |
      ((hmac[offset + 2] & 0xff) << 8) |
      (hmac[offset + 3] & 0xff)) %
    1_000_000;
  return String(code).padStart(6, '0');
}

async function dismissCookieBanner(page) {
  const btn = page.getByRole('button', { name: /accept all|necessary only|got it/i }).first();
  if (await btn.isVisible().catch(() => false)) {
    await btn.click();
    await page.waitForTimeout(150);
  }
}

async function apiLogout(page) {
  const res = await page.evaluate(async () => {
    const csrfRes = await fetch('/api/auth/csrf', { credentials: 'include' });
    const csrf = await csrfRes.json();
    const logoutRes = await fetch('/api/auth/logout', {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
      body: '{}',
    });
    return logoutRes.status;
  });
  expect(res).toBe(200);
}

test('Anonymous navigation produces zero 401 console or network errors', async ({ page }) => {
  const unauthorized = [];
  page.on('response', (resp) => {
    if (resp.status() === 401) {
      unauthorized.push(`${resp.status()} ${resp.url()}`);
    }
  });

  for (const route of ['/', '/explore', '/search', '/admin/login']) {
    await page.goto(route, { waitUntil: 'networkidle' });
    await page.waitForTimeout(250);
  }

  expect(unauthorized, unauthorized.join('; ')).toEqual([]);
});

test('Admin MFA QR visual proof, recovery reuse rejection, MFA management UI, and route guard', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto('/admin/login', { waitUntil: 'networkidle' });
  await dismissCookieBanner(page);

  await page.locator('#admin-email').fill(ADMIN_EMAIL);
  await page.locator('#admin-password').fill(ADMIN_PASS);
  await page.getByRole('button', { name: /continue to mfa/i }).click();

  const qrImg = page.getByTestId('admin-mfa-qr-image');
  await expect(qrImg).toBeVisible({ timeout: 10_000 });

  const qrMeta = await qrImg.evaluate((el) => ({
    src: el.getAttribute('src') || '',
    complete: el.complete,
    naturalWidth: el.naturalWidth,
    naturalHeight: el.naturalHeight,
  }));
  expect(qrMeta.src.startsWith('data:image/png;base64,')).toBe(true);
  expect(qrMeta.complete).toBe(true);
  expect(qrMeta.naturalWidth).toBeGreaterThanOrEqual(160);
  expect(qrMeta.naturalHeight).toBeGreaterThanOrEqual(160);

  fs.mkdirSync(path.dirname(QR_RAW_PNG_PATH), { recursive: true });
  const rawBase64 = qrMeta.src.slice('data:image/png;base64,'.length);
  fs.writeFileSync(QR_RAW_PNG_PATH, Buffer.from(rawBase64, 'base64'));
  await page.screenshot({ path: QR_SCREENSHOT_PATH, fullPage: true });

  const manualKey = (await page.getByTestId('admin-mfa-manual-key').innerText()).replace(/\s+/g, '');
  expect(manualKey.length).toBeGreaterThanOrEqual(16);

  await page.getByTestId('show-qr-again-btn').click();
  await expect(page.getByTestId('show-qr-again-status')).toBeVisible();
  expect((await page.getByTestId('admin-mfa-manual-key').innerText()).replace(/\s+/g, '')).toBe(manualKey);

  await page.reload({ waitUntil: 'domcontentloaded' });
  await expect(qrImg).toBeVisible({ timeout: 10_000 });
  expect((await page.getByTestId('admin-mfa-manual-key').innerText()).replace(/\s+/g, '')).toBe(manualKey);

  await page.locator('#admin-setup-code').fill(computeTotp(manualKey));
  await page.getByRole('button', { name: /verify and continue/i }).click();
  await expect(page.getByText(/Save Your Recovery Codes/i)).toBeVisible({ timeout: 10_000 });
  const firstRecoveryCode = (await page.locator('.font-monospace code').first().innerText()).trim();
  expect(firstRecoveryCode.length).toBeGreaterThanOrEqual(6);

  await page.getByRole('button', { name: /continue to admin dashboard/i }).click();
  await expect(page).toHaveURL(/\/admin/);

  await page.goto('/admin/users', { waitUntil: 'domcontentloaded' });
  await expect(page.getByRole('heading', { name: /users/i })).toBeVisible({ timeout: 10_000 });
  await expect(page.getByText(/total users/i)).toBeVisible({ timeout: 10_000 });

  await page.goto('/account/security', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/Administrator MFA Management/i)).toBeVisible({ timeout: 10_000 });
  await expect(page.getByRole('button', { name: /regenerate recovery codes/i })).toBeVisible();
  await expect(page.getByRole('button', { name: /re-enroll authenticator app/i })).toBeVisible();

  await page.goto('/provider/dashboard', { waitUntil: 'domcontentloaded' });
  await expect(page).toHaveURL(/\/403$/, { timeout: 10_000 });

  await apiLogout(page);
  await page.waitForTimeout(200);
  await page.goto('/admin/login', { waitUntil: 'domcontentloaded' });
  await page.locator('#admin-email').fill(ADMIN_EMAIL);
  await page.locator('#admin-password').fill(ADMIN_PASS);
  await page.getByRole('button', { name: /continue to mfa/i }).click();
  await expect(page.locator('#admin-totp-code')).toBeVisible({ timeout: 10_000 });

  await page.getByRole('button', { name: /use a recovery code/i }).click();
  await page.locator('#admin-recovery-code').fill(firstRecoveryCode);
  await page.getByRole('button', { name: /verify & open admin/i }).click();
  await expect(page).toHaveURL(/\/admin$/, { timeout: 10_000 });

  await apiLogout(page);
  await page.waitForTimeout(200);
  await page.goto('/admin/login', { waitUntil: 'domcontentloaded' });
  await page.locator('#admin-email').fill(ADMIN_EMAIL);
  await page.locator('#admin-password').fill(ADMIN_PASS);
  await page.getByRole('button', { name: /continue to mfa/i }).click();
  await page.getByRole('button', { name: /use a recovery code/i }).click();
  await page.locator('#admin-recovery-code').fill(firstRecoveryCode);
  await page.getByRole('button', { name: /verify & open admin/i }).click();
  await expect(page.getByRole('alert')).toBeVisible({ timeout: 10_000 });
  expect(page.url()).toContain('/admin/login');
});

test('Afternoon booking flow (14:00->16:00), provider offer, job completion, review, and dashboard separation', async ({
  browser,
}) => {
  test.skip(!PROV_ID, 'Set E2E_PROV_ID to run the live marketplace booking flow.');

  const custCtx = await browser.newContext({ viewport: { width: 1280, height: 860 } });
  const custPage = await custCtx.newPage();

  await custPage.goto('/login', { waitUntil: 'networkidle' });
  await dismissCookieBanner(custPage);
  await custPage.getByLabel('Email', { exact: true }).fill(CUST_EMAIL);
  await custPage.getByLabel('Password', { exact: true }).fill(CUST_PASS);
  await custPage.getByRole('button', { name: /^log in$/i }).click();
  await custPage.waitForURL(/\/customer\/dashboard/, { timeout: 10_000 });

  const custBefore = await custPage.evaluate(async () => (await fetch('/api/dashboard/customer', { credentials: 'include' })).json());
  const baseSpent = Number(custBefore.totalSpentPkr || 0);

  await custPage.goto(`/providers/${PROV_ID}`, { waitUntil: 'domcontentloaded' });
  await expect(custPage.locator('#req-address')).toBeVisible({ timeout: 10_000 });
  await custPage.locator('select[aria-label="City"]').first().selectOption('Lahore');
  await custPage.waitForTimeout(300);
  await custPage.locator('select[aria-label="Area"]').first().selectOption('Gulberg');
  await custPage.locator('#req-address').fill('Main Boulevard Gulberg E2E');
  await custPage.locator('#req-desc').fill('Afternoon AC cooling inspection E2E test');

  const tomorrow = new Date(Date.now() + 2 * 24 * 60 * 60 * 1000).toISOString().slice(0, 10);
  await custPage.locator('#req-date').fill(tomorrow);
  await custPage.locator('#req-time').fill('14:00');
  await expect(custPage.locator('#req-end-time')).toHaveValue('16:00');

  await custPage.getByRole('button', { name: /request estimate/i }).click();
  const successBanner = custPage.getByText(/Estimate request #\d+ sent!/i);
  await expect(successBanner).toBeVisible({ timeout: 10_000 });
  const bannerText = await successBanner.innerText();
  const requestId = Number((bannerText.match(/#(\d+)/) || [])[1]);
  expect(requestId).toBeGreaterThan(0);

  const provCtx = await browser.newContext({ viewport: { width: 1280, height: 860 } });
  const provPage = await provCtx.newPage();
  await provPage.goto('/login', { waitUntil: 'networkidle' });
  await dismissCookieBanner(provPage);
  await provPage.getByLabel('Email', { exact: true }).fill(PROV_EMAIL);
  await provPage.getByLabel('Password', { exact: true }).fill(PROV_PASS);
  await provPage.getByRole('button', { name: /^log in$/i }).click();
  await provPage.waitForURL(/\/provider\/dashboard/, { timeout: 10_000 });

  const provBefore = await provPage.evaluate(async () => (await fetch('/api/dashboard/provider', { credentials: 'include' })).json());
  const baseEarnings = Number(provBefore.totalEarningsPkr || 0);

  const startIso = `${tomorrow}T10:00:00Z`;
  const endIso = `${tomorrow}T12:00:00Z`;
  const offerResult = await provPage.evaluate(
    async ({ reqId, startUtc, endUtc }) => {
      const csrf = await (await fetch('/api/auth/csrf', { credentials: 'include' })).json();
      const res = await fetch(`/api/requests/${reqId}/offers`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
        body: JSON.stringify({
          priceAmount: 4500,
          proposedStartUtc: startUtc,
          proposedEndUtc: endUtc,
          scopeDescription: 'Afternoon inspection and tune-up',
        }),
      });
      return { status: res.status, body: await res.json().catch(() => ({})) };
    },
    { reqId: requestId, startUtc: startIso, endUtc: endIso }
  );
  expect(offerResult.status).toBe(201);
  const offerId = offerResult.body.offerId;

  const acceptResult = await custPage.evaluate(async (oid) => {
    const csrf = await (await fetch('/api/auth/csrf', { credentials: 'include' })).json();
    const res = await fetch(`/api/offers/${oid}/accept`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
      body: '{}',
    });
    return { status: res.status, body: await res.json().catch(() => ({})) };
  }, offerId);
  expect(acceptResult.status).toBe(200);
  const jobId = acceptResult.body.jobId;

  const startJobRes = await provPage.evaluate(async (jid) => {
    const csrf = await (await fetch('/api/auth/csrf', { credentials: 'include' })).json();
    const res = await fetch(`/api/jobs/${jid}/start`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
      body: '{}',
    });
    return res.status;
  }, jobId);
  expect(startJobRes).toBe(200);

  const completeJobRes = await provPage.evaluate(async (jid) => {
    const csrf = await (await fetch('/api/auth/csrf', { credentials: 'include' })).json();
    const res = await fetch(`/api/jobs/${jid}/complete`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
      body: '{}',
    });
    return res.status;
  }, jobId);
  expect(completeJobRes).toBe(200);

  const reviewRes = await custPage.evaluate(async (jid) => {
    const csrf = await (await fetch('/api/auth/csrf', { credentials: 'include' })).json();
    const res = await fetch(`/api/jobs/${jid}/review`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
      body: JSON.stringify({ rating: 5, comment: 'Punctual afternoon service E2E' }),
    });
    return res.status;
  }, jobId);
  expect([200, 201]).toContain(reviewRes);

  const custDash = await custPage.evaluate(async () => (await fetch('/api/dashboard/customer', { credentials: 'include' })).json());
  const provDash = await provPage.evaluate(async () => (await fetch('/api/dashboard/provider', { credentials: 'include' })).json());
  expect(Number(custDash.totalSpentPkr) - baseSpent).toBe(4500);
  expect(Number(provDash.totalEarningsPkr) - baseEarnings).toBe(4500);

  await custCtx.close();
  await provCtx.close();
});

// End-to-end Playwright verification for anonymous 401 cleanliness, admin MFA QR proof, route guards, and afternoon booking lifecycle.
