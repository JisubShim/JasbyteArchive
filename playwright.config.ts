import { defineConfig } from '@playwright/test';

import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { randomUUID } from 'node:crypto';

const archiveRoot = join(tmpdir(), 'jasbyte-e2e-' + randomUUID());
const baseURL = 'http://127.0.0.1:8000';

export default defineConfig({
  metadata: { archiveRoot },
  globalTeardown: './tests/cleanup.ts',
  workers: 1,
  testDir: './tests/e2e',
  use: { baseURL, browserName: 'chromium', serviceWorkers: 'block' },
  webServer: {
    env: { ARCHIVE_DATA_DIR: archiveRoot },
    command: 'dotnet run --project backend/JasbyteArchive.Api --no-restore -- --mode built',
    url: baseURL + '/api/v1/health',
    reuseExistingServer: false,
    timeout: 15000,
  },
});
