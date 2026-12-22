import { defineConfig } from '@playwright/test';

export default defineConfig({
  workers: 1,
  testDir: './tests/e2e',
  use: { browserName: 'chromium', serviceWorkers: 'block' },
});
