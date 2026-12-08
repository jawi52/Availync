import { defineConfig } from '@playwright/test';

export default defineConfig({
  testDir: './e2e',
  timeout: 240_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  preserveOutput: 'always',
  reporter: [['list']],
  use: {
    baseURL: 'http://localhost:5173',
    viewport: { width: 1280, height: 800 },
    video: 'on',
    screenshot: 'only-on-failure',
    trace: 'off',
    launchOptions: {
      executablePath: 'C:\\Users\\hamma\\AppData\\Local\\ms-playwright\\chromium-1243\\chrome-win64\\chrome.exe',
      slowMo: 150,
    },
  },
});
