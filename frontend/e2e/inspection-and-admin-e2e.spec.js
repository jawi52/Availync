import { expect, test } from '@playwright/test';

const CUSTOMER_EMAIL = process.env.E2E_INSP_CUST_EMAIL || 'insp-e2e-cust@availync.local';
const CUSTOMER_PASSWORD = process.env.E2E_INSP_CUST_PASSWORD || 'TempInspE2e#2026!';
const PROVIDER_EMAIL = process.env.E2E_INSP_PROV_EMAIL || 'insp-e2e-prov@availync.local';
const PROVIDER_PASSWORD = process.env.E2E_INSP_PROV_PASSWORD || 'TempInspE2e#2026!';
const PROVIDER_SERVICE_ID = Number(process.env.E2E_INSP_SERVICE_ID || 0);

async function dismissCookies(page) {
  const btn = page.getByRole('button', { name: /accept all|necessary only|got it/i });
  if (await btn.isVisible().catch(() => false)) {
    await btn.click();
  }
}

async function loginViaUi(page, email, password) {
  await page.goto('/login', { waitUntil: 'domcontentloaded' });
  await dismissCookies(page);
  await page.locator('input[type="email"]').first().fill(email);
  await page.locator('input[type="password"]').first().fill(password);
  await page.getByRole('button', { name: /sign in|log in/i }).first().click();
  await page.waitForURL((u) => !u.pathname.includes('/login'), { timeout: 15_000 });
}

async function apiPostWithCsrf(page, url, body = {}) {
  return page.evaluate(
    async ({ targetUrl, payload }) => {
      const csrfRes = await fetch('/api/auth/csrf', { credentials: 'include' });
      const csrf = await csrfRes.json();
      const res = await fetch(targetUrl, {
        method: 'POST',
        credentials: 'include',
        headers: {
          'Content-Type': 'application/json',
          'X-XSRF-TOKEN': csrf.requestToken || '',
        },
        body: JSON.stringify(payload),
      });
      const text = await res.text();
      let data;
      try {
        data = text ? JSON.parse(text) : null;
      } catch {
        data = text;
      }
      return { status: res.status, data };
    },
    { targetUrl: url, payload: body }
  );
}

async function apiLogout(page) {
  await apiPostWithCsrf(page, '/api/auth/logout', {});
}

test('Inspection -> Completed -> Credited Final Job Offer -> Job lifecycle + A1 InProgress lock + responsive 1280/375', async ({
  page,
}) => {
  test.skip(!PROVIDER_SERVICE_ID, 'Set E2E_INSP_SERVICE_ID when running against seeded LocalDB');
  await page.setViewportSize({ width: 1280, height: 800 });

  // 1. Customer creates a service request via API (same authenticated browser session)
  await loginViaUi(page, CUSTOMER_EMAIL, CUSTOMER_PASSWORD);
  const startDt = new Date(Date.now() + 2 * 86_400_000);
  startDt.setUTCHours(5, 0, 0, 0); // 10:00 PKT
  const endDt = new Date(startDt.getTime() + 3_600_000);
  const reqResp = await apiPostWithCsrf(page, '/api/requests', {
    providerServiceId: PROVIDER_SERVICE_ID,
    description: 'E2E AC cooling issue needing inspection first',
    locationLabel: 'Gulberg III, Lahore',
    addressText: '123 Test Street',
    latitude: 31.5204,
    longitude: 74.3587,
    locationSource: 'GPS',
    scheduledStartUtc: startDt.toISOString(),
    scheduledEndUtc: endDt.toISOString(),
    budgetMin: 1000,
    budgetMax: 8000,
  });
  expect(reqResp.status, JSON.stringify(reqResp.data)).toBe(201);
  const requestId = reqResp.data.requestId || reqResp.data.id;
  expect(requestId).toBeGreaterThan(0);

  // Ordinary customer must be blocked from /admin
  await page.goto('/admin', { waitUntil: 'domcontentloaded' });
  await expect(page).toHaveURL(/\/403|\/admin\/login/);

  await apiLogout(page);

  // 2. Provider sees both "Propose Inspection" & "Send Job Offer", proposes PKR 1,000 inspection
  await loginViaUi(page, PROVIDER_EMAIL, PROVIDER_PASSWORD);
  await page.goto('/provider/requests', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/E2E AC cooling issue needing inspection first/i)).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole('button', { name: /^Propose Inspection$/i }).first()).toBeVisible();
  await expect(page.getByRole('button', { name: /^Send Job Offer$/i }).first()).toBeVisible();

  await page.getByRole('button', { name: /^Propose Inspection$/i }).first().click();
  await expect(page.getByText(/Paid inspection visit — not the final service quotation/i)).toBeVisible();
  await page.locator('#insp-fee').fill('1000');
  await page.getByRole('button', { name: /Send inspection proposal/i }).click();
  await expect(page.getByText(/Paid inspection proposal sent/i)).toBeVisible({ timeout: 10_000 });

  // Mobile overflow check on provider requests
  await page.setViewportSize({ width: 375, height: 812 });
  const provMobile = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }));
  expect(provMobile.scrollWidth).toBeLessThanOrEqual(provMobile.innerWidth + 1);
  await page.setViewportSize({ width: 1280, height: 800 });

  await apiLogout(page);

  // 3. Customer accepts inspection
  await loginViaUi(page, CUSTOMER_EMAIL, CUSTOMER_PASSWORD);
  await page.goto('/customer/dashboard', { waitUntil: 'domcontentloaded' });
  await expect(page.getByRole('heading', { name: /My Inspections/i })).toBeVisible({ timeout: 15_000 });
  await page.getByRole('button', { name: /^Accept$/i }).first().click();
  await expect(page.getByText(/Inspection #\d+ accepted/i)).toBeVisible({ timeout: 10_000 });
  await apiLogout(page);

  // 4. Provider starts inspection -> Customer sees InProgress lock -> Provider completes & sends credited final offer
  await loginViaUi(page, PROVIDER_EMAIL, PROVIDER_PASSWORD);
  await page.goto('/provider/jobs', { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /^Start$/i }).first().click();
  await expect(page.getByText(/Inspection #\d+ started/i)).toBeVisible({ timeout: 10_000 });
  await expect(page.getByText(/In progress — cannot cancel/i).first()).toBeVisible();
  await apiLogout(page);

  await loginViaUi(page, CUSTOMER_EMAIL, CUSTOMER_PASSWORD);
  await page.goto('/customer/jobs', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/Inspection started — cannot be cancelled/i).first()).toBeVisible({ timeout: 15_000 });
  // Mobile overflow check on customer jobs
  await page.setViewportSize({ width: 375, height: 812 });
  const custMobile = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }));
  expect(custMobile.scrollWidth).toBeLessThanOrEqual(custMobile.innerWidth + 1);
  await page.setViewportSize({ width: 1280, height: 800 });
  await apiLogout(page);

  await loginViaUi(page, PROVIDER_EMAIL, PROVIDER_PASSWORD);
  await page.goto('/provider/jobs', { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /^Complete$/i }).first().click();
  await expect(page.getByText(/Inspection #\d+ completed/i)).toBeVisible({ timeout: 10_000 });

  await page.getByRole('button', { name: /Send Final Job Offer/i }).first().click();
  await page.locator('#final-orig-price').fill('5000');
  await page.locator('#credit-insp-fee').check();
  await expect(page.getByText(/PKR 4,000/)).toBeVisible();
  await page.locator('form button[type="submit"]', { hasText: /Send Final Job Offer/i }).click();
  await expect(page.getByText(/Final job offer sent to the customer/i)).toBeVisible({ timeout: 10_000 });
  await apiLogout(page);

  // 5. Customer sees credited Final Job Offer breakdown and accepts it -> Job created
  await loginViaUi(page, CUSTOMER_EMAIL, CUSTOMER_PASSWORD);
  await page.goto('/customer/requests', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/Final Job Offer · After Inspection/i)).toBeVisible({ timeout: 15_000 });
  await expect(page.getByText(/Inspection fee credited/i)).toBeVisible();
  await expect(page.getByText(/PKR 4,000/).first()).toBeVisible();
  const acceptOfferResp = page.waitForResponse(
    (r) => r.url().includes('/api/offers/') && r.url().endsWith('/accept') && r.request().method() === 'POST'
  );
  await page.getByRole('button', { name: /^Accept$/i }).first().click();
  expect((await acceptOfferResp).status()).toBe(200);
  await page.goto('/customer/jobs', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/Accepted/i).first()).toBeVisible({ timeout: 15_000 });
  await apiLogout(page);

  // 6. Provider starts regular job -> Customer sees A1 InProgress cancel lock -> Provider completes job
  await loginViaUi(page, PROVIDER_EMAIL, PROVIDER_PASSWORD);
  await page.goto('/provider/jobs', { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /^Start$/i }).first().click();
  await expect(page.getByText(/Job #\d+ started/i)).toBeVisible({ timeout: 10_000 });
  await apiLogout(page);

  await loginViaUi(page, CUSTOMER_EMAIL, CUSTOMER_PASSWORD);
  await page.goto('/customer/jobs', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/In progress — cannot cancel/i).first()).toBeVisible({ timeout: 15_000 });
  await apiLogout(page);

  await loginViaUi(page, PROVIDER_EMAIL, PROVIDER_PASSWORD);
  await page.goto('/provider/jobs', { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /^Complete$/i }).first().click();
  await expect(page.getByText(/Job #\d+ marked completed/i)).toBeVisible({ timeout: 10_000 });

  // Provider dashboard Total Earnings = 1,000 + 4,000 = PKR 5,000 (no double counting)
  await page.goto('/provider/dashboard', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/Total Earnings/i)).toBeVisible({ timeout: 15_000 });
  await expect(page.getByText(/PKR 5,000/).first()).toBeVisible();
  await expect(page.getByText(/Jobs:\s*PKR 4,000/i).first()).toBeVisible();
  await expect(page.getByText(/Inspections:\s*PKR 1,000/i).first()).toBeVisible();
  await apiLogout(page);

  // Customer dashboard Total Spent = 1,000 + 4,000 = PKR 5,000 (no double counting)
  await loginViaUi(page, CUSTOMER_EMAIL, CUSTOMER_PASSWORD);
  await page.goto('/customer/dashboard', { waitUntil: 'domcontentloaded' });
  await expect(page.getByText(/Total Spent/i)).toBeVisible({ timeout: 15_000 });
  await expect(page.getByText(/PKR 5,000/).first()).toBeVisible();
  await expect(page.getByText(/Jobs:\s*PKR 4,000/i).first()).toBeVisible();
  await expect(page.getByText(/Inspections:\s*PKR 1,000/i).first()).toBeVisible();
});
