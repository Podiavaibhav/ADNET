import { defineConfig, devices } from '@playwright/test'

/**
 * Smoke test against a running local stack. Start the stack first, then:
 *   ADPILOT_URL=http://127.0.0.1:8080 bun run test:e2e
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 30_000,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: process.env.ADPILOT_URL ?? 'http://127.0.0.1:8080',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
