import { test, expect } from '@playwright/test';

test('bounded production readiness concurrency probe', async ({ request }, info) => {
  test.skip(process.env.UNO_PRODUCTION_LOAD_PROBE !== '1', 'Explicit opt-in only');
  const url = 'https://uno-api-zxyg.onrender.com/api/health/ready';
  await expect.poll(async () => {
    try { return (await request.get(url, { timeout: 15000 })).status(); }
    catch { return 0; }
  }, { timeout: 120000 }).toBe(200);
  const samples: {status: number; ms: number}[] = [];
  for (let wave = 0; wave < 5; wave++) {
    samples.push(...await Promise.all(Array.from({length: 4}, async () => {
      const start = Date.now();
      const response = await request.get(url, { timeout: 15000 });
      return {status: response.status(), ms: Date.now() - start};
    })));
    await new Promise(resolve => setTimeout(resolve, 1000));
  }
  const sorted = samples.map(s => s.ms).sort((a,b) => a-b);
  const p95 = sorted[Math.ceil(sorted.length * .95)-1];
  await info.attach('readiness-probe.json', {body: JSON.stringify({samples, p95}), contentType: 'application/json'});
  expect(samples.every(s => s.status === 200)).toBe(true);
  expect(p95).toBeLessThan(10000);
});
