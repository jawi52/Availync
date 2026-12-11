import { expect } from '@playwright/test';

export class BasePage {
  constructor(page) {
    this.page = page;
  }

  async goto(path) {
    await this.page.goto(path, { waitUntil: 'domcontentloaded' });
    await this.page.waitForTimeout(400);
  }

  async pause(ms = 600) {
    await this.page.waitForTimeout(ms);
  }

  async dismissCookiesIfVisible() {
    const acceptBtn = this.page.getByRole('button', { name: /accept all/i });
    if (await acceptBtn.isVisible().catch(() => false)) {
      await acceptBtn.click();
    }
  }

  async login(email, password) {
    await this.goto('/login');
    await this.page.getByLabel('Email').fill(email);
    await this.page.getByLabel('Password', { exact: true }).fill(password);
    await this.page.getByRole('button', { name: /log in|sign in/i }).first().click();
    await expect(this.page).not.toHaveURL(/\/login$/, { timeout: 25_000 });
    await this.pause(700);
  }

  async logoutFromSidebar() {
    const logoutBtn = this.page.getByRole('button', { name: /log out/i }).first();
    await expect(logoutBtn).toBeVisible();
    await logoutBtn.click();
    await expect(this.page).toHaveURL(/(\/|\/login)$/, { timeout: 15_000 });
    await this.pause(500);
  }
}
