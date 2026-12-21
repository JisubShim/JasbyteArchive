import { mkdirSync, rmSync } from 'node:fs';
import type { FullConfig } from '@playwright/test';

export default function prepare(config: FullConfig) {
  const root = config.metadata.archiveRoot;
  mkdirSync(root);
  return () => rmSync(root, { recursive: true, force: true, maxRetries: 3 });
}
