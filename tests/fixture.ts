import { test as base } from '@playwright/test';
import { withServer } from './server.mjs';

export { expect, type Page } from '@playwright/test';

type Host = { url:string; root:string };

export const test = base.extend<{ archive:Host; archiveRoot:string }>({
  archive: async ({},use) => { await withServer(use); },
  archiveRoot: async ({archive},use) => { await use(archive.root); },
  baseURL: async ({archive},use) => { await use(archive.url); },
});
