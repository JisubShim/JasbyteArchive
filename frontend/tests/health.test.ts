import { afterEach, expect, it, vi } from 'vitest';
import { isConnected } from '../src/lib/health';

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

it.each([
  new Response(null, { status: 503 }),
  new Response('{"status":"ok"}', { headers: { 'Content-Type': 'text/html' } }),
  new Response('', { headers: { 'Content-Type': 'application/json' } }),
  new Response('{', { headers: { 'Content-Type': 'application/json' } }),
  Response.json({ status: 'error' }),
  Response.json({ status: 'ok', extra: true }),
])('rejects an invalid health response %#', async response => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response));
  expect(await isConnected()).toBe(false);
});

it('treats a five-second timeout as a connection failure', async () => {
  const signal = AbortSignal.abort(new DOMException('Timed out', 'TimeoutError'));
  const timeout = vi.spyOn(AbortSignal, 'timeout').mockReturnValue(signal);
  vi.stubGlobal('fetch', async (_url: string, options: RequestInit) => {
    options.signal?.throwIfAborted();
    return Response.json({ status: 'ok' });
  });
  expect(await isConnected()).toBe(false);
  expect(timeout).toHaveBeenCalledWith(5000);
});
