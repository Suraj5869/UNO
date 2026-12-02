import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './production',
  timeout: 210000,
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: true,
  reporter: [['github'], ['html', { outputFolder: 'production-playwright-report', open: 'never' }]],
  outputDir: 'production-test-results',
  use: {
    ...devices['Desktop Chrome'],
    baseURL: 'https://uno-frontend-six.vercel.app',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
});
