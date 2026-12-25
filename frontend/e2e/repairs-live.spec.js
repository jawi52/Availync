import { expect, test } from '@playwright/test';

const VIEWPORTS = [
  { width: 320, height: 640 },
  { width: 360, height: 800 },
  { width: 375, height: 812 },
  { width: 390, height: 844 },
  { width: 430, height: 932 },
  { width: 768, height: 1024 },
  { width: 1024, height: 768 },
  { width: 1280, height: 800 },
  { width: 1366, height: 768 },
  { width: 1440, height: 900 },
  { width: 1920, height: 1080 },
];

test('Live repairs: BrandLogo, floating controls, 9-viewport responsiveness, GPS, and no-retry on invalid login', async ({
  context,
  page,
}) => {
  await context.grantPermissions(['geolocation']);
  await context.setGeolocation({ latitude: 31.518, longitude: 74.351 });

  // 1. BrandLogo renders both symbol & wordmark loaded
  await page.goto('/', { waitUntil: 'networkidle' });
  const logoImgs = await page.locator('header img').evaluateAll((els) =>
    els.map((el) => ({
      src: el.getAttribute('src'),
      complete: el.complete,
      naturalWidth: el.naturalWidth,
    }))
  );
  expect(logoImgs.length).toBe(2);
  expect(logoImgs[0].src).toBe('/favicon.png');
  expect(logoImgs[1].src).toBe('/logo.png');
  for (const img of logoImgs) {
    expect(img.complete).toBe(true);
    expect(img.naturalWidth).toBeGreaterThan(0);
  }

  // 2. Desktop FAB & Back-to-top do not overlap
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.evaluate(() => window.scrollTo(0, 900));
  await page.waitForTimeout(350);
  const fabBoxD = await page.locator('.av-ai-fab').boundingBox();
  const topBoxD = await page.locator('.av-back-to-top').boundingBox();
  expect(fabBoxD).not.toBeNull();
  expect(topBoxD).not.toBeNull();
  expect(topBoxD.y - (fabBoxD.y + fabBoxD.height)).toBeGreaterThanOrEqual(8);

  // 3. Mobile (375px) FAB & Back-to-top do not overlap
  await page.setViewportSize({ width: 375, height: 812 });
  await page.evaluate(() => window.scrollTo(0, 900));
  await page.waitForTimeout(350);
  const fabBoxM = await page.locator('.av-ai-fab').boundingBox();
  const topBoxM = await page.locator('.av-back-to-top').boundingBox();
  expect(fabBoxM).not.toBeNull();
  expect(topBoxM).not.toBeNull();
  expect(topBoxM.y - (fabBoxM.y + fabBoxM.height)).toBeGreaterThanOrEqual(8);

  // 4. Zero horizontal overflow across 9 viewports x 5 routes
  const routes = ['/', '/explore', '/search', '/login', '/register'];
  const overflows = [];
  for (const route of routes) {
    for (const vp of VIEWPORTS) {
      await page.setViewportSize(vp);
      await page.goto(route, { waitUntil: 'domcontentloaded' });
      await page.waitForTimeout(150);
      const info = await page.evaluate(() => ({
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
      }));
      if (info.scrollWidth > info.innerWidth + 1) {
        overflows.push(`${route} @ ${vp.width}px (${info.scrollWidth} > ${info.innerWidth})`);
      }
    }
  }
  expect(overflows, overflows.join('; ')).toEqual([]);

  // 5. GPS auto-population on /search
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/search', { waitUntil: 'networkidle' });
  await page.getByRole('button', { name: /use my location/i }).first().click();
  await page.waitForTimeout(800);
  await expect(page.locator('select[aria-label="City"]').first()).toHaveValue('Lahore');
  await expect(page.locator('select[aria-label="Area"]').first()).toContainText('Gulberg');

  // 6. Invalid login submits once (no 400 retry loop)
  let loginCalls = 0;
  page.on('request', (req) => {
    if (req.url().endsWith('/api/auth/login')) loginCalls += 1;
  });
  await page.goto('/login', { waitUntil: 'networkidle' });
  await page.getByLabel('Email', { exact: true }).fill('nonexistent@availync.local');
  await page.getByLabel('Password', { exact: true }).fill('WrongPass1234!');
  await page.getByRole('button', { name: /^log in$/i }).click();
  await expect(page.getByRole('alert')).toBeVisible();
  expect(loginCalls).toBe(1);
});

test('Live repairs: no public admin link, ScrollToTop, Find vs Describe separation, area parity, and auth X-Robots-Tag', async ({
  page,
}) => {
  await page.setViewportSize({ width: 1280, height: 800 });

  // Dismiss cookie banner if present so footer links are clickable
  await page.goto('/', { waitUntil: 'networkidle' });
  const cookieBtn = page.getByRole('dialog', { name: /cookie preferences/i }).getByRole('button').first();
  if (await cookieBtn.isVisible().catch(() => false)) {
    await cookieBtn.click();
    await page.waitForTimeout(150);
  }

  // 7. Public footer has no Admin Portal link & ScrollToTop works from footer
  await expect(page.locator('footer a[href="/admin/login"]')).toHaveCount(0);
  await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
  await page.waitForTimeout(250);
  await page.locator('footer a[href="/legal/terms"]').click();
  await page.waitForURL(/\/legal\/terms$/);
  await page.waitForTimeout(250);
  const termsScrollY = await page.evaluate(() => window.scrollY);
  expect(termsScrollY).toBeLessThanOrEqual(5);

  // 8. Find a service routes to ?q=... (no unnecessary NLP), Describe your problem routes to ?nlq=...
  await page.goto('/', { waitUntil: 'networkidle' });
  await page.locator('#hero-search').fill('Electrician near Johar Town');
  await page.getByRole('button', { name: /search/i }).first().click();
  await page.waitForURL(/\/search\?q=/);
  expect(page.url()).toContain('/search?q=');

  await page.goto('/', { waitUntil: 'networkidle' });
  await page.getByRole('tab', { name: /describe your problem/i }).click();
  await page.locator('#hero-describe').fill('AC kharab hai, shaam 5 baje technician chahiye');
  await page.getByRole('button', { name: /find with ai/i }).click();
  await page.waitForURL(/\/search\?nlq=/);
  expect(page.url()).toContain('/search?nlq=');

  // 9. Guided Request (/request/new) and /search expose matching area counts for Lahore
  await page.goto('/request/new', { waitUntil: 'networkidle' });
  await page.locator('select[aria-label="City"]').first().selectOption('Lahore');
  await page.waitForTimeout(400);
  const guidedAreaCount = await page.locator('select[aria-label="Area"] option').count();

  await page.goto('/search', { waitUntil: 'networkidle' });
  await page.locator('select[aria-label="City"]').first().selectOption('Lahore');
  await page.waitForTimeout(400);
  const searchAreaCount = await page.locator('select[aria-label="Area"] option').count();
  expect(guidedAreaCount).toBe(searchAreaCount);

  // 10. Auth endpoints emit X-Robots-Tag: noindex, nofollow
  const csrfRes = await page.request.get('/api/auth/csrf');
  expect(csrfRes.headers()['x-robots-tag']).toContain('noindex');
});
