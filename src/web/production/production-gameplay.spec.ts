import { test, expect, type Page } from '@playwright/test';

const enabled = process.env.UNO_PRODUCTION_GAMEPLAY === '1';
const identifier = process.env.UNO_SMOKE_IDENTIFIER;
const password = process.env.UNO_SMOKE_PASSWORD;
test.skip(!enabled, 'Live gameplay requires explicit opt-in');

async function guest(page: Page, name: string) {
  await page.goto('/');
  await page.getByRole('button', { name: 'Sign In as Guest' }).click({ timeout: 90000 });
  await page.getByLabel('Your display name').fill(name);
}
async function leave(page: Page) {
  // A guest leaving can end the host's game. In that state the game-over
  // overlay covers the room controls, so return home through the overlay
  // instead of repeatedly clicking the obscured Leave room button.
  const backToHome = page.getByRole('button', {
    name: 'Back to Home',
    exact: true
  });

  if (await backToHome.isVisible().catch(() => false)) {
    await backToHome.click();
    await expect(
      page.getByRole('button', { name: 'Leave room', exact: true })
    ).toHaveCount(0);
    return;
  }

  const button = page.getByRole('button', {
    name: 'Leave room',
    exact: true
  });
  if (await button.isVisible().catch(() => false)) {
    await button.click();
    await expect(button).toHaveCount(0);
  }
}
async function connected(page: Page) {
  await expect(page.locator('.table-felt')).toBeVisible({ timeout: 30000 });
  await expect(page.locator('.connection-pill')).toHaveCount(0, { timeout: 30000 });
}
test('guest starts a bot match and draws a card', async ({ page }) => {
  try {
    await guest(page, 'Smoke Bot Guest');
    await page.getByRole('button', { name: /Play vs Bots/ }).click();
    await page.getByLabel('Bot opponents').selectOption('1');
    await page.getByRole('button', { name: /Start game/ }).click();
    await connected(page);
    await expect(page.locator('.opponent')).toHaveCount(1);
    await expect(page.locator('.draw-pile-button')).toBeEnabled({ timeout: 30000 });
    const before = await page.locator('.hand-card').count();
    await page.locator('.draw-pile-button').click();
    await expect(page.locator('.hand-card')).toHaveCount(before + 1);
  } finally { await leave(page); }
});

test('two independent guests join a private room and synchronize a draw', async ({ page, browser }) => {
  const context = await browser.newContext();
  const friend = await context.newPage();
  try {
    await guest(page, 'Smoke Host');
    await page.getByRole('button', { name: /Play with Friends/ }).click();
    await page.getByRole('button', { name: /Create private room/ }).click();
    await expect(page.locator('.code-inline')).toHaveText(/^[A-Z0-9]{6}$/);
    const code = (await page.locator('.code-inline').innerText()).trim();
    await guest(friend, 'Smoke Friend');
    await friend.getByRole('button', { name: /Play with Friends/ }).click();
    await friend.getByLabel('Room code').fill(code);
    await friend.getByRole('button', { name: /Join room/ }).click();
    await expect(page.getByRole('button', { name: /Start game/ })).toBeEnabled();
    await page.getByRole('button', { name: /Start game/ }).click();
    await Promise.all([connected(page), connected(friend)]);
    await expect(page.locator('.hand-card')).toHaveCount(7);
    await expect(friend.locator('.hand-card')).toHaveCount(7);
    await expect(page.locator('.opponent')).toContainText('Smoke Friend');
    await expect(friend.locator('.opponent')).toContainText('Smoke Host');
    await expect(page.locator('.draw-pile-button')).toBeEnabled();
    await page.locator('.draw-pile-button').click();
    await expect(page.locator('.hand-card')).toHaveCount(8);
    await expect(friend.locator('.opponent')).toContainText('8 cards');
  } finally {
    try { await leave(friend); } finally {
      try { await leave(page); } finally { await context.close(); }
    }
  }
});

test('verified account signs in and restores session after reload', async ({ page }) => {
  test.skip(!identifier || !password, 'Dedicated verified account secrets required');
  // Never retain credentials, authenticated screenshots, network traces or videos.
  await page.goto('/');
  await page.getByLabel('Email or username').fill(identifier!);
  await page.getByLabel('Password', { exact: true }).fill(password!);
  await page.getByRole('button', { name: 'Sign In', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Player profile' })).toBeVisible({ timeout: 30000 });
  await page.reload();
  await expect(page.getByRole('button', { name: 'Player profile' })).toBeVisible({ timeout: 30000 });
  expect(await page.evaluate(() => sessionStorage.getItem('uno-account-session'))).toBeNull();
});
test.use({ trace: 'off', screenshot: 'off', video: 'off' });
