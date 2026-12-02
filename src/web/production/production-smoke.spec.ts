import { test, expect } from '@playwright/test';

const api = 'https://uno-api-zxyg.onrender.com';
const frontend = 'https://uno-frontend-six.vercel.app';
const headers = { Origin: frontend, 'X-Uno-Browser': '1', 'X-Uno-Session-Probe': '1' };

test('database and runtime readiness (including cold start)', async ({ request }) => {
  await expect.poll(async () => {
    try {
      const response = await request.get(api + '/api/health/ready', { timeout: 15000 });
      return response.status();
    } catch { return 0; }
  }, { timeout: 120000, intervals: [2000, 5000, 10000] }).toBe(200);
  const database = await request.get(api + '/api/health/database');
  expect(database.status()).toBe(200);
  expect(await database.json()).toMatchObject({ status: 'connected' });
});

test('production CORS permits the deployed frontend', async ({ request }) => {
  const response = await request.fetch(api + '/api/auth/refresh', {
    method: 'OPTIONS', maxRedirects: 0,
    headers: { Origin: frontend, 'Access-Control-Request-Method': 'POST',
      'Access-Control-Request-Headers': 'content-type,x-uno-browser,x-uno-session-probe' },
  });
  expect(response.status()).toBe(204);
  expect(response.headers()['access-control-allow-origin']).toBe(frontend);
  expect(response.headers()['access-control-allow-credentials']).toBe('true');
});

test('production CORS rejects an unrelated origin', async ({ request }) => {
  const response = await request.fetch(api + '/api/auth/refresh', {
    method: 'OPTIONS', maxRedirects: 0,
    headers: { Origin: 'https://untrusted.example', 'Access-Control-Request-Method': 'POST' },
  });
  expect(response.status()).toBe(204);
  expect(response.headers()['access-control-allow-origin']).toBeUndefined();
});

test('anonymous refresh returns no session', async ({ request }) => {
  const response = await request.post(api + '/api/auth/refresh', { headers, data: {} });
  expect(response.status()).toBe(204);
  expect(response.headers()['access-control-allow-origin']).toBe(frontend);
});

for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
  test(`real frontend reaches sign in and reloads at ${viewport.width}px`, async ({ page }) => {
    await page.setViewportSize(viewport);
    const errors: string[] = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
    const probe = page.waitForResponse(r => r.url() === api + '/api/auth/refresh' && r.request().method() === 'POST', { timeout: 90000 });
    await page.goto(frontend, { waitUntil: 'domcontentloaded' });
    expect((await probe).status()).toBe(204);
    await expect(page.getByRole('heading', { name: 'Sign In', exact: true })).toBeVisible({ timeout: 90000 });
    await page.reload({ waitUntil: 'domcontentloaded' });
    await expect(page.getByRole('heading', { name: 'Sign In', exact: true })).toBeVisible({ timeout: 90000 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1)).toBe(true);
    expect(errors).toEqual([]);
  });
}
