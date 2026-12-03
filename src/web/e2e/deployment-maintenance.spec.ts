import { expect, test } from '@playwright/test';

test('maintenance disables new matches and normal mode restores admission', async ({ page }) => {
  let draining = true;
  await page.route('**/api/health/deployment', route => route.fulfill({
    json: { draining, activeMatches: 2, deadline: null }
  }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Sign In as Guest' }).click();
  await expect(page.getByText('Server update in progress.', { exact: false })).toBeVisible();
  for (const selector of ['.tile-match', '.tile-friends', '.tile-bots'])
    await expect(page.locator(selector)).toBeDisabled();
  draining = false;
  await expect(page.locator('.tile-match')).toBeEnabled({ timeout: 15000 });
  await expect(page.locator('.tile-friends')).toBeEnabled();
  await expect(page.locator('.tile-bots')).toBeEnabled();
  await expect(page.getByText('Server update in progress.', { exact: false })).toHaveCount(0);
});
