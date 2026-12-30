import { defineConfig } from '@playwright/test';

export default defineConfig({
  testDir: './e2e',
  timeout: 45_000,
  retries: 0,
  use: {
    baseURL: 'http://127.0.0.1:51875',
    trace: 'retain-on-failure',
    viewport: { width: 1280, height: 820 },
  },
  webServer: {
    command: 'npm run dev',
    url: 'http://127.0.0.1:51875',
    reuseExistingServer: !process.env.CI,
    timeout: 30_000,
  },
});
