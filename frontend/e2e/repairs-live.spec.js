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

  // 7. Public footer has no Admin Portal link, ScrollToTop works from footer, and Legal menu is visible (not white-on-white)
  await expect(page.locator('footer a[href="/admin/login"]')).toHaveCount(0);
  await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
  await page.waitForTimeout(250);
  await page.locator('footer a[href="/legal/terms"]').click();
  await page.waitForURL(/\/legal\/terms$/);
  await page.waitForTimeout(250);
  const termsScrollY = await page.evaluate(() => window.scrollY);
  expect(termsScrollY).toBeLessThanOrEqual(5);

  const legalItems = await page.locator('.av-legal-nav-item').evaluateAll((els) =>
    els.map((el) => ({
      text: el.textContent?.trim(),
      color: getComputedStyle(el).color,
      bg: getComputedStyle(el).backgroundColor,
    }))
  );
  expect(legalItems.length).toBe(11);
  // Active item has white text on dark green bg; inactive items must NOT have white text on white bg
  for (const item of legalItems.slice(1)) {
    expect(item.color).not.toBe('rgb(255, 255, 255)');
    expect(item.color).not.toBe('rgba(255, 255, 255, 0.82)');
  }

  // 8. Find a service strictly accepts categories only; sentences offer switch to Describe your problem (NLP)
  await page.goto('/', { waitUntil: 'networkidle' });
  await page.locator('#hero-search').fill('Electrician near Johar Town 3 bje chahiye');
  await page.getByRole('button', { name: /search/i }).first().click();
  await expect(page.getByRole('alert')).toContainText(/category only/i);
  expect(page.url()).not.toContain('/search');

  await page.getByRole('button', { name: /switch to describe your problem/i }).click();
  await expect(page.locator('#hero-describe')).toHaveValue('Electrician near Johar Town 3 bje chahiye');
  await page.getByRole('button', { name: /find with ai/i }).click();
  await page.waitForURL(/\/search\?nlq=/);
  expect(page.url()).toContain('/search?nlq=');

  // Ambiguous Roman Urdu time ("3 bje chahiye") offers clickable AM/PM clarification buttons
  await expect(page.getByRole('group', { name: /choose am or pm/i })).toBeVisible();
  await page.getByRole('button', { name: '3:00 PM' }).click();
  await expect(page.locator('input[type="time"]')).toHaveValue('15:00');

  // Valid category in Find a service routes straight to /search?categoryId=... (zero NLP)
  await page.goto('/', { waitUntil: 'networkidle' });
  await page.locator('#hero-search').fill('Electrician');
  await page.getByRole('button', { name: /search/i }).first().click();
  await page.waitForURL(/\/search\?categoryId=/);
  expect(page.url()).toContain('/search?categoryId=');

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

test('Live features: search radius visibility across viewports and draggable persistent AI chatbot', async ({
  page,
}) => {
  // 1. Search radius control is wide enough and unclipped across mobile, tablet, laptop, desktop
  const radiusViewports = [
    { width: 360, height: 800, minWidth: 180 },
    { width: 768, height: 1024, minWidth: 180 },
    { width: 1024, height: 768, minWidth: 180 },
    { width: 1280, height: 800, minWidth: 150 },
    { width: 1920, height: 1080, minWidth: 150 },
  ];
  await page.goto('/search', { waitUntil: 'networkidle' });
  for (const vp of radiusViewports) {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    await page.waitForTimeout(120);
    const box = await page.locator('#filter-radius').boundingBox();
    expect(box, `radius box @ ${vp.width}`).not.toBeNull();
    expect(box.width, `radius width @ ${vp.width}`).toBeGreaterThanOrEqual(vp.minWidth);
    expect(box.height, `radius height @ ${vp.width}`).toBeGreaterThanOrEqual(40);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
    expect(overflow, `no overflow @ ${vp.width}`).toBe(false);
  }

  // 2. Drag AI chatbot, verify it does NOT open, persists across navigation & reload, and stays in viewport
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/', { waitUntil: 'networkidle' });
  await page.evaluate(() => localStorage.removeItem('availync_ai_fab_pos_v1'));
  await page.reload({ waitUntil: 'networkidle' });

  const fab = page.locator('.av-ai-fab');
  const startBox = await fab.boundingBox();
  expect(startBox).not.toBeNull();

  await page.mouse.move(startBox.x + startBox.width / 2, startBox.y + startBox.height / 2);
  await page.mouse.down();
  await page.mouse.move(320, 260, { steps: 8 });
  await page.mouse.up();
  await page.mouse.move(10, 10);
  await page.waitForTimeout(250);

  // Dragging must not open chat panel
  await expect(page.getByRole('dialog', { name: /availync ai assistant/i })).toHaveCount(0);

  const movedBox = await fab.boundingBox();
  expect(Math.abs(movedBox.x - startBox.x)).toBeGreaterThan(200);
  expect(Math.abs(movedBox.y - startBox.y)).toBeGreaterThan(200);

  // Navigate to /explore and verify position persists
  await page.goto('/explore', { waitUntil: 'networkidle' });
  const navBox = await fab.boundingBox();
  expect(Math.abs(navBox.x - movedBox.x)).toBeLessThanOrEqual(2);
  expect(Math.abs(navBox.y - movedBox.y)).toBeLessThanOrEqual(2);

  // Reload and verify position persists
  await page.reload({ waitUntil: 'networkidle' });
  const reloadBox = await fab.boundingBox();
  expect(Math.abs(reloadBox.x - movedBox.x)).toBeLessThanOrEqual(2);
  expect(Math.abs(reloadBox.y - movedBox.y)).toBeLessThanOrEqual(2);

  // Mobile resize keeps FAB clamped inside viewport bounds
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(150);
  const mobileBox = await fab.boundingBox();
  expect(mobileBox.x).toBeGreaterThanOrEqual(0);
  expect(mobileBox.x + mobileBox.width).toBeLessThanOrEqual(390);
  expect(mobileBox.y).toBeGreaterThanOrEqual(0);
  expect(mobileBox.y + mobileBox.height).toBeLessThanOrEqual(844);

  // Reset via Alt+Home keyboard shortcut
  await fab.focus();
  await page.keyboard.press('Alt+Home');
  await page.waitForTimeout(100);
  const savedAfterReset = await page.evaluate(() => localStorage.getItem('availync_ai_fab_pos_v1'));
  expect(savedAfterReset).toBeNull();
});
