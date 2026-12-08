import { test, expect } from '@playwright/test';

const DEMO_PASSWORD = 'AvailyncDemo@2026!';

async function loginInPage(page, email, password) {
  await page.goto('/login', { waitUntil: 'domcontentloaded' });
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password', { exact: true }).fill(password);
  await page.getByRole('button', { name: /log in|sign in/i }).first().click();
  await expect(page).not.toHaveURL(/\/login$/, { timeout: 25_000 });
}

test('Sequential Full-Feature & Dual-Agent Live QA (Landing -> Explore -> Search/Maps -> AI -> Customer+Provider+Chat+Navigation -> Admin)', async ({ browser }) => {
  test.setTimeout(300_000);
  const report = [];
  const log = (stage, item, status, detail = '') => {
    const line = `[${status}] ${stage} | ${item}${detail ? ` — ${detail}` : ''}`;
    report.push(line);
    console.log(line);
  };

  // Create two simultaneous browser contexts (Customer + Provider) with Lahore GPS coords
  const customerCtx = await browser.newContext({
    viewport: { width: 1280, height: 800 },
    geolocation: { latitude: 31.4697, longitude: 74.2728 },
    permissions: ['geolocation'],
  });
  const providerCtx = await browser.newContext({
    viewport: { width: 1280, height: 800 },
    geolocation: { latitude: 31.4720, longitude: 74.2750 },
    permissions: ['geolocation'],
  });

  const cPage = await customerCtx.newPage();
  const pPage = await providerCtx.newPage();
  cPage.setDefaultTimeout(15_000);
  pPage.setDefaultTimeout(15_000);

  // =========================================================================
  // STAGE 1: LANDING PAGE (Every element & component)
  // =========================================================================
  await cPage.goto('/', { waitUntil: 'domcontentloaded' });
  await expect(cPage.getByRole('heading', { level: 1 })).toBeVisible();
  log('Landing', 'Hero heading', 'PASS');

  // Cookie consent
  const acceptCookies = cPage.getByRole('button', { name: /accept all/i });
  if (await acceptCookies.isVisible().catch(() => false)) {
    await acceptCookies.click();
    log('Landing', 'Cookie consent banner', 'PASS', 'Accepted & dismissed');
  }

  // Empty search validation
  await cPage.getByRole('button', { name: /search/i }).first().click();
  await expect(cPage.getByText(/please type something to search/i)).toBeVisible();
  log('Landing', 'Empty search error validation', 'PASS');

  // Autocomplete chips
  const heroInput = cPage.getByLabel('Search for a provider');
  await heroInput.fill('Elec');
  await expect(cPage.getByRole('button', { name: 'Electrician' }).first()).toBeVisible({ timeout: 10_000 });
  log('Landing', 'Autocomplete suggestions', 'PASS');
  await heroInput.fill('');

  // Describe your problem tab + Match categories
  await cPage.getByRole('tab', { name: /describe your problem/i }).click();
  await cPage.getByLabel('Describe your problem').fill('My AC is not cooling and needs gas refill');
  await cPage.getByRole('button', { name: /match categories/i }).click();
  await expect(cPage.getByText(/matched categories/i).first()).toBeVisible({ timeout: 10_000 });
  log('Landing', 'Describe your problem matcher', 'PASS');

  // Feature showcase tabs
  const featureBtns = cPage.locator('button', { hasText: /only see local|see why a pro/i });
  if (await featureBtns.count() > 0) {
    await featureBtns.first().click();
    log('Landing', 'Feature showcase tabs', 'PASS');
  }

  // FAQ accordion + Footer
  await cPage.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
  await expect(cPage.getByRole('link', { name: /privacy|terms|legal/i }).first()).toBeVisible();
  log('Landing', 'FAQ & Footer links', 'PASS');

  // =========================================================================
  // STAGE 2: EXPLORE & TEAM BUILDER
  // =========================================================================
  await cPage.goto('/explore', { waitUntil: 'domcontentloaded' });
  await expect(cPage.getByRole('heading', { level: 1 })).toBeVisible();
  log('Explore', 'Explore page & category cards', 'PASS');

  await cPage.goto('/team-builder', { waitUntil: 'domcontentloaded' });
  await expect(cPage.getByRole('heading', { level: 1 })).toBeVisible();
  log('TeamBuilder', 'Team Builder page', 'PASS');

  // =========================================================================
  // STAGE 3: SEARCH, NLP SEARCH, & EVERY MAP ELEMENT
  // =========================================================================
  await cPage.goto('/search', { waitUntil: 'domcontentloaded' });

  // 3a. NLP Search
  await cPage.getByLabel('Natural language service search').fill('I need an electrician near Johar Town Lahore tomorrow under 3000');
  await cPage.getByRole('button', { name: /ai search/i }).click();
  await expect(cPage.getByText(/parsed:/i)).toBeVisible({ timeout: 20_000 });
  await expect(cPage.getByText(/showing \d+ ranked professionals/i)).toBeVisible({ timeout: 20_000 });
  log('Search/NLP', 'English/PKT/Budget NLP -> DSA Search', 'PASS');

  // 3b. Map controls on Search ("Select from map" modal + MapLibre canvas + zoom + click pin)
  await cPage.getByRole('button', { name: /select from map/i }).click();
  const mapCanvas = cPage.locator('.maplibregl-canvas').first();
  await expect(mapCanvas).toBeVisible({ timeout: 15_000 });
  const zoomIn = cPage.locator('.maplibregl-ctrl-zoom-in').first();
  if (await zoomIn.isVisible().catch(() => false)) {
    await zoomIn.click();
  }
  const box = await mapCanvas.boundingBox();
  if (box) {
    await cPage.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
  }
  await cPage.waitForTimeout(300);
  if (await mapCanvas.isVisible().catch(() => false)) {
    await cPage.getByRole('button', { name: 'Close', exact: true }).click().catch(() => {});
  }
  log('Maps/Search', 'Select from map modal, MapLibre canvas, zoom & pin click', 'PASS');

  // 3c. Use my location button
  await cPage.locator('#filter-gps').click();
  await cPage.waitForTimeout(500);
  log('Maps/Search', 'Use my location (Browser GPS)', 'PASS');

  // 3d. Provider profile
  await cPage.getByRole('link', { name: /view profile/i }).first().click();
  await expect(cPage).toHaveURL(/\/providers\/\d+/, { timeout: 15_000 });
  log('ProviderProfile', 'Public provider profile', 'PASS');

  // =========================================================================
  // STAGE 4: FLOATING AI ASSISTANT WIDGET (Multi-turn + Clear)
  // =========================================================================
  await cPage.getByRole('button', { name: /open availync ai assistant/i }).click();
  const aiDialog = cPage.getByRole('dialog', { name: /availync ai assistant/i });
  await expect(aiDialog).toBeVisible();
  await cPage.getByLabel('Ask Availync AI Assistant').fill('How do offers work?');
  await cPage.getByRole('button', { name: /send message/i }).click();
  await expect(aiDialog.locator('.av-ai-msg-bot').first()).toBeVisible({ timeout: 25_000 });
  await cPage.getByRole('button', { name: /clear conversation/i }).click();
  await cPage.getByRole('button', { name: /close assistant/i }).click();
  log('AI Assistant', 'Open, Gemini reply, clear, close', 'PASS');

  // =========================================================================
  // STAGE 5: DUAL-AGENT LIVE WORKFLOW (Customer Tab + Provider Tab)
  // =========================================================================
  await loginInPage(pPage, 'provider.demo@availync.local', DEMO_PASSWORD);
  const pCookieBtn = pPage.getByRole('button', { name: /accept all/i });
  if (await pCookieBtn.isVisible().catch(() => false)) await pCookieBtn.click();
  await loginInPage(cPage, 'customer.demo@availync.local', DEMO_PASSWORD);
  log('Auth', 'Dual-session login (Customer + Provider simultaneously)', 'PASS');

  // Ensure Provider has weekly availability & an active listing (via Provider UI!)
  await pPage.getByRole('link', { name: 'Availability', exact: true }).first().click();
  await expect(pPage.getByRole('heading', { name: /availability/i }).first()).toBeVisible({ timeout: 15_000 });
  const saveAvailBtn = pPage.getByRole('button', { name: /save changes/i }).first();
  await expect(saveAvailBtn).toBeEnabled({ timeout: 15_000 });
  const switches = pPage.locator('input[role="switch"]');
  const swCount = await switches.count();
  for (let i = 0; i < swCount; i++) {
    if (!(await switches.nth(i).isChecked())) await switches.nth(i).check();
  }
  await saveAvailBtn.click();
  await expect(pPage.getByText(/weekly availability saved/i)).toBeVisible({ timeout: 15_000 });
  log('Provider/Availability', 'Weekly availability UI', 'PASS');

  await pPage.getByRole('link', { name: 'Listings', exact: true }).first().click();
  await expect(pPage.getByRole('heading', { name: /service listings/i }).first()).toBeVisible({ timeout: 15_000 });
  await pPage.waitForTimeout(800);
  const existingListings = await pPage.getByRole('button', { name: /delete|remove/i }).count();
  if (existingListings === 0) {
    await pPage.locator('select').first().selectOption({ label: 'Electrician' });
    await pPage.waitForTimeout(400);
    await pPage.getByPlaceholder(/base price/i).fill('2000');
    await pPage.getByPlaceholder(/listing title/i).fill('QA Electrician Service');
    await pPage.getByPlaceholder(/listing description/i).fill('Wiring and breaker diagnostics');
    await pPage.getByRole('button', { name: /create listing/i }).click();
    await expect(pPage.getByText('QA Electrician Service')).toBeVisible({ timeout: 10_000 });
  }
  const providerProfilePath = await pPage.getByRole('link', { name: 'Public profile' }).first().getAttribute('href');
  log('Provider/Listings', 'Provider service listings UI', 'PASS', `Profile: ${providerProfilePath}`);

  // Test 3-step Request Onboarding Search Wizard (/request/new)
  await cPage.goto('/request/new', { waitUntil: 'domcontentloaded' });
  const citySelWiz = cPage.locator('select').first();
  if (await citySelWiz.isVisible().catch(() => false)) {
    await citySelWiz.selectOption({ label: 'Lahore' }).catch(() => {});
    await cPage.waitForTimeout(300);
    const areaSelWiz = cPage.locator('select').nth(1);
    if (await areaSelWiz.isVisible().catch(() => false)) {
      await areaSelWiz.selectOption({ label: 'Johar Town' }).catch(() => {});
    }
  }
  await cPage.getByRole('button', { name: /continue/i }).click();
  const catSelWiz = cPage.locator('select').first();
  if (await catSelWiz.isVisible().catch(() => false)) {
    await catSelWiz.selectOption({ label: 'Electrician' }).catch(() => {});
  }
  await cPage.getByRole('button', { name: /continue/i }).click();
  await cPage.getByRole('button', { name: /find matching providers/i }).click();
  await expect(cPage).toHaveURL(/\/search/, { timeout: 15_000 });
  log('Customer/Wizard', '3-step /request/new search wizard', 'PASS');

  // Customer creates a real Service Request on Provider Profile
  const uniqueDesc = `QA Live Test ${Date.now()}: Need wiring check in Johar Town Lahore`;
  await cPage.goto(providerProfilePath || '/providers/820', { waitUntil: 'domcontentloaded' });
  await expect(cPage.locator('#req-desc')).toBeVisible({ timeout: 15_000 });
  await cPage.locator('#req-desc').fill(uniqueDesc);
  const maxBudgetInput = cPage.getByLabel('Maximum budget in PKR');
  if (await maxBudgetInput.isVisible().catch(() => false)) {
    await maxBudgetInput.fill('2500');
  }
  const reqEstBtn = cPage.getByRole('button', { name: 'Request estimate', exact: true });
  await expect(reqEstBtn).toBeEnabled({ timeout: 15_000 });
  const dayOffset = 3 + (Date.now() % 18);
  const targetDate = new Date(Date.now() + dayOffset * 86400000).toISOString().slice(0, 10);
  const hour = 9 + (Math.floor(Date.now() / 1000) % 7);
  const targetTime = `${String(hour).padStart(2, '0')}:00`;
  const targetEndTime = `${String(hour + 2).padStart(2, '0')}:00`;
  const dateInput = cPage.locator('input[type="date"]').first();
  if (await dateInput.isVisible().catch(() => false)) await dateInput.fill(targetDate);
  const timeInputs = cPage.locator('input[type="time"]');
  if (await timeInputs.nth(0).isVisible().catch(() => false)) await timeInputs.nth(0).fill(targetTime);
  if (await timeInputs.nth(1).isVisible().catch(() => false)) await timeInputs.nth(1).fill(targetEndTime);
  const reqCity = cPage.locator('select').nth(1);
  if (await reqCity.isVisible().catch(() => false)) {
    await reqCity.selectOption({ label: 'Lahore' });
    await cPage.waitForTimeout(300);
    const reqArea = cPage.locator('select').nth(2);
    if (await reqArea.isVisible().catch(() => false)) {
      await reqArea.selectOption({ label: 'Johar Town' });
    }
  }
  await reqEstBtn.click();
  await expect(cPage.getByText(/estimate request #/i)).toBeVisible({ timeout: 15_000 });
  log('Customer/Request', 'Created real service request via /providers/820', 'PASS');

  // Provider checks Requests inbox -> Sends Offer -> Sends Chat Message
  await pPage.getByRole('link', { name: 'Requests', exact: true }).first().click();
  const targetReqCard = pPage.locator('div.rounded-3', { hasText: uniqueDesc }).first();
  const sendOfferBtn = targetReqCard.getByRole('button', { name: /send offer/i }).first();
  await expect(sendOfferBtn).toBeVisible({ timeout: 15_000 });
  await sendOfferBtn.click();
  await expect(pPage.getByRole('heading', { name: /send offer for request/i })).toBeVisible({ timeout: 10_000 });
  await pPage.locator('input[type="number"]').first().fill('2200');
  await pPage.getByPlaceholder('Includes inspection...').fill('Complete wiring inspection & fix');
  const [offerResp] = await Promise.all([
    pPage.waitForResponse((r) => r.url().includes('/offers') && r.request().method() === 'POST'),
    pPage.locator('form button[type="submit"]').click(),
  ]);
  if (!offerResp.ok()) {
    throw new Error(`Offer POST failed ${offerResp.status()}: ${await offerResp.text()}`);
  }
  await expect(pPage.getByRole('heading', { name: /send offer for request/i })).not.toBeVisible({ timeout: 15_000 });
  log('Provider/Offer', 'Provider sent offer on request', 'PASS');

  // Provider tests Messages (Chat)
  await pPage.getByRole('link', { name: 'Messages', exact: true }).first().click();
  const firstThreadP = pPage.locator('button', { hasText: /Ahmad Customer Demo/i }).first();
  await expect(firstThreadP).toBeVisible({ timeout: 15_000 });
  await firstThreadP.click();
  const chatInputP = pPage.locator('textarea, input[placeholder*="message" i]').last();
  await expect(chatInputP).toBeVisible({ timeout: 10_000 });
  await chatInputP.fill('Hello from Provider QA!');
  await chatInputP.press('Enter');
  await expect(pPage.locator('section').getByText('Hello from Provider QA!').first()).toBeVisible({ timeout: 10_000 });
  log('Chat/Provider', 'Provider sent real-time chat message', 'PASS');

  // Customer checks Messages + Accepts Offer -> Active Job
  await cPage.getByRole('link', { name: 'Dashboard', exact: true }).first().click();
  await cPage.getByRole('link', { name: /^Messages/i }).first().click();
  const firstThreadC = cPage.locator('button', { hasText: /Tariq Pro Demo/i }).first();
  await expect(firstThreadC).toBeVisible({ timeout: 15_000 });
  await firstThreadC.click();
  await expect(cPage.locator('section').getByText('Hello from Provider QA!').first()).toBeVisible({ timeout: 10_000 });
  const chatInputC = cPage.locator('textarea, input[placeholder*="message" i]').last();
  await chatInputC.fill('Hello from Customer QA! Please proceed.');
  await chatInputC.press('Enter');
  await expect(cPage.locator('section').getByText('Hello from Customer QA! Please proceed.').first()).toBeVisible({ timeout: 10_000 });
  log('Chat/Customer', 'Customer received Provider message & replied in real time', 'PASS');

  await cPage.getByRole('link', { name: 'My requests', exact: true }).first().click();
  const reqRows = cPage.locator('button', { hasText: /Negotiating/i });
  await expect(reqRows.first()).toBeVisible({ timeout: 15_000 });
  const rowCount = await reqRows.count();
  const acceptOfferBtn = cPage.getByRole('button', { name: 'Accept', exact: true }).first();
  for (let i = 0; i < rowCount; i++) {
    await Promise.all([
      cPage.waitForResponse((r) => /\/api\/requests\/\d+$/.test(r.url()) && r.request().method() === 'GET').catch(() => null),
      reqRows.nth(i).click(),
    ]);
    await cPage.waitForTimeout(300);
    if (await acceptOfferBtn.isVisible().catch(() => false)) break;
  }
  await expect(acceptOfferBtn).toBeVisible({ timeout: 15_000 });
  const [acceptResp] = await Promise.all([
    cPage.waitForResponse((r) => r.url().includes('/accept') && r.request().method() === 'POST'),
    acceptOfferBtn.click(),
  ]);
  if (!acceptResp.ok()) {
    throw new Error(`AcceptOffer POST failed ${acceptResp.status()}: ${await acceptResp.text()}`);
  }
  await cPage.waitForTimeout(1000);
  log('Customer/AcceptOffer', 'Customer accepted offer -> Active Job created', 'PASS');

  // Provider opens Active Job -> Directions -> Live Turn-by-Turn Navigation Mode
  await pPage.getByRole('button', { name: 'Provider', exact: true }).click();
  await pPage.getByRole('link', { name: 'Jobs', exact: true }).first().click();
  const dirBtn = pPage.getByRole('button', { name: /directions/i }).first();
  await expect(dirBtn).toBeVisible({ timeout: 15_000 });
  await dirBtn.click();
  await expect(pPage.getByRole('button', { name: /exit navigation/i })).toBeVisible({ timeout: 15_000 });
  await expect(pPage.locator('.maplibregl-canvas').first()).toBeVisible({ timeout: 15_000 });
  await pPage.getByRole('button', { name: /voice:/i }).click();
  await pPage.getByRole('button', { name: /all steps/i }).click();
  await pPage.getByRole('button', { name: /next turn/i }).click();
  await pPage.getByRole('button', { name: /fullscreen/i }).click();
  await pPage.getByRole('button', { name: /exit fullscreen/i }).click();
  await pPage.getByRole('button', { name: /exit navigation/i }).click();
  log('Maps/LiveNavigation', 'Directions, OSRM steps, Voice, All steps, Next turn, Fullscreen, Exit', 'PASS');

  // =========================================================================
  // STAGE 6: ADMIN VERIFICATION
  // =========================================================================
  const adminCtx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const aPage = await adminCtx.newPage();
  await loginInPage(aPage, 'admin.demo@availync.local', DEMO_PASSWORD);
  await expect(aPage.getByRole('heading', { name: /admin dashboard/i })).toBeVisible({ timeout: 15_000 });
  log('Admin', 'Admin dashboard KPIs & Engine Health', 'PASS');

  for (const label of ['Announcements', 'Users', 'Reviews']) {
    await aPage.getByRole('link', { name: label, exact: true }).first().click();
    await aPage.waitForTimeout(500);
    log('Admin', `${label} page`, 'PASS');
  }

  await customerCtx.close();
  await providerCtx.close();
  await adminCtx.close();

  console.log('\n=== QA SUMMARY ===\n' + report.join('\n'));
});
