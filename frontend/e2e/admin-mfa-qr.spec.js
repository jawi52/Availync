import crypto from 'node:crypto';
import { expect, test } from '@playwright/test';

const TEST_ADMIN_EMAIL = process.env.E2E_MFA_ADMIN_EMAIL || 'mfa-e2e-temp@availync.local';
const TEST_ADMIN_PASSWORD = process.env.E2E_MFA_ADMIN_PASSWORD || 'TempMfaE2e#2026!';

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

test('Admin MFA QR real flow: visible PNG QR, Show QR Again, refresh cookie, no localStorage secrets, real TOTP enrollment & subsequent login', async ({
  page,
}) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/admin/login', { waitUntil: 'networkidle' });

  // Dismiss cookie banner if present so it does not cover buttons
  const dismissCookie = page.getByRole('button', { name: /accept all|necessary only|got it/i });
  if (await dismissCookie.isVisible().catch(() => false)) {
    await dismissCookie.click();
  }

  // 1. Primary credentials login -> mfa_setup screen with real QR image
  await page.locator('#admin-email').fill(TEST_ADMIN_EMAIL);
  await page.locator('#admin-password').fill(TEST_ADMIN_PASSWORD);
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
  expect(qrMeta.naturalWidth).toBeGreaterThan(0);
  expect(qrMeta.naturalHeight).toBeGreaterThan(0);

  const qrBox = await qrImg.boundingBox();
  const codeBox = await page.locator('#admin-setup-code').boundingBox();
  expect(qrBox).not.toBeNull();
  expect(codeBox).not.toBeNull();
  expect(qrBox.width).toBeGreaterThanOrEqual(160);
  expect(qrBox.height).toBeGreaterThanOrEqual(160);
  // QR code MUST appear above the 6-digit verification input
  expect(qrBox.y).toBeLessThan(codeBox.y);

  // Exact guidance & manual fallback (raw otpauth URI must NOT be displayed as primary UI text)
  await expect(page.getByText(/Open Google Authenticator.*Add account.*Scan QR code\./i)).toBeVisible();
  const manualKeyEl = page.getByTestId('admin-mfa-manual-key');
  await expect(manualKeyEl).toBeVisible();
  await expect(page.getByRole('button', { name: /copy key/i })).toBeVisible();
  const bodyText = await page.locator('body').innerText();
  expect(bodyText).not.toContain('otpauth://totp/');

  const initialKey = (await manualKeyEl.innerText()).replace(/\s+/g, '');
  expect(initialKey.length).toBeGreaterThanOrEqual(16);

  // 2. Click "Show QR Code Again" -> exact same secret & loaded QR
  const setupRespPromise = page.waitForResponse(
    (resp) => resp.url().includes('/api/admin/auth/mfa/setup') && resp.request().method() === 'POST'
  );
  await page.getByTestId('show-qr-again-btn').click();
  const setupResp = await setupRespPromise;
  expect(setupResp.status()).toBe(200);
  await expect(page.getByTestId('show-qr-again-status')).toBeVisible();

  const afterReloadBtnKey = (await manualKeyEl.innerText()).replace(/\s+/g, '');
  expect(afterReloadBtnKey).toBe(initialKey);
  await expect(qrImg).toBeVisible();
  expect(await qrImg.evaluate((el) => el.complete && el.naturalWidth > 0)).toBe(true);

  // 3. Refresh page -> HttpOnly setup cookie restores exact same QR without localStorage/sessionStorage secrets
  await page.reload({ waitUntil: 'networkidle' });
  await expect(qrImg).toBeVisible({ timeout: 10_000 });
  const afterPageReloadKey = (await manualKeyEl.innerText()).replace(/\s+/g, '');
  expect(afterPageReloadKey).toBe(initialKey);
  expect(await qrImg.evaluate((el) => el.complete && el.naturalWidth > 0)).toBe(true);

  const storageLeak = await page.evaluate((secret) => {
    const ls = Object.values(localStorage).join(' ');
    const ss = Object.values(sessionStorage).join(' ');
    return ls.includes(secret) || ss.includes(secret) || ls.includes('otpauth://') || ss.includes('otpauth://');
  }, initialKey);
  expect(storageLeak).toBe(false);

  // 4. Mobile viewport (375x812): QR stays visible with zero horizontal overflow
  await page.setViewportSize({ width: 375, height: 812 });
  await expect(qrImg).toBeVisible();
  const mobileMetrics = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }));
  expect(mobileMetrics.scrollWidth).toBeLessThanOrEqual(mobileMetrics.innerWidth + 1);
  await page.setViewportSize({ width: 1280, height: 800 });

  // 5. Submit real RFC 6238 TOTP computed from the displayed manual key -> recovery codes shown once
  const validTotp = computeTotp(initialKey);
  await page.locator('#admin-setup-code').fill(validTotp);
  await page.getByRole('button', { name: /verify and continue/i }).click();

  await expect(page.getByText(/Save Your Recovery Codes/i)).toBeVisible({ timeout: 10_000 });
  const recoveryCodeCount = await page.locator('.font-monospace code').count();
  expect(recoveryCodeCount).toBe(10);

  await page.getByRole('button', { name: /continue to admin dashboard/i }).click();
  await expect(page).toHaveURL(/\/admin/);

  // 6. Log out and sign in again -> MUST prompt for 6-digit TOTP (NOT QR setup)
  const logoutStatus = await page.evaluate(async () => {
    const csrfRes = await fetch('/api/auth/csrf', { credentials: 'include' });
    const csrf = await csrfRes.json();
    const res = await fetch('/api/auth/logout', {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf.requestToken || '' },
      body: '{}',
    });
    return res.status;
  });
  expect(logoutStatus).toBeGreaterThanOrEqual(200);
  expect(logoutStatus).toBeLessThan(300);

  await page.goto('/admin/login', { waitUntil: 'networkidle' });
  await page.locator('#admin-email').fill(TEST_ADMIN_EMAIL);
  await page.locator('#admin-password').fill(TEST_ADMIN_PASSWORD);
  await page.getByRole('button', { name: /continue to mfa/i }).click();

  await expect(page.locator('#admin-totp-code')).toBeVisible({ timeout: 10_000 });
  await expect(page.getByTestId('admin-mfa-qr-image')).toHaveCount(0);

  await page.locator('#admin-totp-code').fill(computeTotp(initialKey));
  await page.getByRole('button', { name: /verify & open admin/i }).click();
  await expect(page).toHaveURL(/\/admin/);
});

test('Admin MFA UI edge cases: expired token, API error, and broken QR image fallback', async ({ page }) => {
  await page.goto('/admin/login', { waitUntil: 'networkidle' });

  // 1. Setup API 500 error during login shows clear error banner
  await page.route('**/api/admin/auth/login', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ status: 'mfa_setup_required', mfaEnrolled: false, setupToken: 'mock-tok' }),
    })
  );
  await page.route('**/api/admin/auth/mfa/setup', (route) => {
    const body = route.request().postDataJSON() || {};
    if (!body.setupToken) {
      return route.fulfill({ status: 401, contentType: 'application/json', body: JSON.stringify({ error: 'setup_token_required' }) });
    }
    return route.fulfill({
      status: 500,
      contentType: 'application/json',
      body: JSON.stringify({ error: 'Temporary server failure while preparing QR code.' }),
    });
  });

  await page.locator('#admin-email').fill('edge@availync.local');
  await page.locator('#admin-password').fill('EdgePass#123!');
  await page.getByRole('button', { name: /continue to mfa/i }).click();
  await expect(page.getByRole('alert')).toBeVisible();

  // 2. Broken QR image triggers fallback banner while keeping manual key & Show QR Again
  await page.unroute('**/api/admin/auth/mfa/setup');
  await page.route('**/api/admin/auth/mfa/setup', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        accountEmail: 'edge@availync.local',
        issuer: 'Availync',
        sharedKey: 'jbsw y3dp ehpk 3pxp',
        authenticatorUri: 'otpauth://totp/Availync:edge%40availync.local?secret=JBSWY3DPEHPK3PXP&issuer=Availync',
        qrCodeDataUrl: 'data:image/png;base64,NOT_A_VALID_PNG',
      }),
    })
  );

  await page.getByRole('button', { name: /continue to mfa/i }).click();
  await expect(page.getByTestId('admin-mfa-qr-fallback')).toBeVisible({ timeout: 5_000 });
  await expect(page.getByTestId('admin-mfa-manual-key')).toBeVisible();
  await expect(page.getByTestId('show-qr-again-btn')).toBeVisible();

  // 3. Expired setup token on Confirm -> displays Sign in again button returning to credentials form
  await page.route('**/api/admin/auth/mfa/confirm', (route) =>
    route.fulfill({
      status: 401,
      contentType: 'application/json',
      body: JSON.stringify({
        error: 'setup_token_expired',
        message: 'Your enrollment session expired. Please sign in again.',
      }),
    })
  );

  await page.locator('#admin-setup-code').fill('123456');
  await page.getByRole('button', { name: /verify and continue/i }).click();
  const restartBtn = page.getByTestId('admin-mfa-restart-btn');
  await expect(restartBtn).toBeVisible();

  // Prevent mount auto-restore from flipping back when restarting
  await page.unroute('**/api/admin/auth/mfa/setup');
  await restartBtn.click();
  await expect(page.locator('#admin-email')).toBeVisible();
});
