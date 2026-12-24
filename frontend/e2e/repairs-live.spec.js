import { expect, test } from '@playwright/test';

const VIEWPORTS = [
  { width: 320, height: 640 },
  { width: 360, height: 740 },
  { width: 375, height: 812 },
  { width: 390, height: 844 },
  { width: 430, height: 932 },
  { width: 768, height: 1024 },
  { width: 1024, height: 768 },
  { width: 1280, height: 800 },
  { width: 1440, height: 900 },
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
