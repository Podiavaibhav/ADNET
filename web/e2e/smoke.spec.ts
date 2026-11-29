import { expect, test } from '@playwright/test'

/**
 * One smoke path: sign in, create a draft campaign, open the dashboard.
 * It uses the seeded demo manager account and cleans up the draft it creates.
 */
const DEMO_PASSWORD = 'Demo_Passw0rd!2026'

test('login, create campaign and open dashboard', async ({ page }) => {
  await page.goto('/login')
  await page.fill('#email', 'manager@nova.test')
  await page.fill('#password', DEMO_PASSWORD)
  await page.getByRole('button', { name: /sign in/i }).click()

  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()

  await page.goto('/campaigns')
  await page.getByRole('button', { name: /new campaign/i }).click()

  const name = `Smoke ${Date.now()}`
  await page.fill('#campaign-name', name)
  await page.fill('#campaign-budget', '50000')
  await page.getByRole('button', { name: /create draft/i }).click()

  await expect(page.getByText('Campaign saved.')).toBeVisible()
  await page.getByRole('link', { name }).click()
  await expect(page.getByRole('heading', { name })).toBeVisible()

  page.on('dialog', (dialog) => dialog.accept())
  await page.getByRole('button', { name: /delete/i }).click()
  await expect(page).toHaveURL(/\/campaigns$/)

  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Spend and revenue trend' })).toBeVisible()
})
