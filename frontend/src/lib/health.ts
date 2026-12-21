export async function isConnected(): Promise<boolean> {
  try {
    const response = await fetch('/api/v1/health', {
      cache: 'no-store',
      signal: AbortSignal.timeout(5000),
    });
    const mediaType = response.headers.get('content-type')?.split(';')[0]?.trim();
    if (response.status !== 200 || mediaType !== 'application/json') return false;
    const data: unknown = await response.json();
    return typeof data === 'object' && data !== null &&
      'status' in data && data.status === 'ok' && Object.keys(data).length === 1;
  } catch (error) {
    if (error instanceof TypeError || error instanceof SyntaxError ||
        (error instanceof DOMException && ['TimeoutError', 'AbortError'].includes(error.name))) {
      return false;
    }
    throw error;
  }
}
