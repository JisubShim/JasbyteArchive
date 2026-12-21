import { defineConfig } from '@playwright/test';

const baseURL = 'http://127.0.0.1:8000';

export default defineConfig({
  testDir: './tests/e2e',
  use: { baseURL, browserName: 'chromium', serviceWorkers: 'block' },
  webServer: {
    command: 'uv run --directory backend --locked --offline python -m app --mode built',
    url: baseURL + '/api/v1/health',
    reuseExistingServer: false,
    timeout: 15000,
  },
});
