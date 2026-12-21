import { rmSync } from 'node:fs';
import type { FullConfig } from '@playwright/test';

export default function cleanup(config: FullConfig) {
  rmSync(config.metadata.archiveRoot, { recursive: true, force: true, maxRetries: 3 });
}
