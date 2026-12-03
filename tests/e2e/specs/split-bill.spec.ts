import { expect, test, type Page, type Response } from '@playwright/test';
import { createMenuItem, createOrder, addItem, dataOf } from '../support/api';
import { expectAllOnScreen, expectNoHorizontalPageScroll, isPhone } from '../support/checks';
import { expectDetailFitsPhone, expectDetailMatchesApi, getOrder } from '../support/pages';
import {
  CLEARED_MESSAGE,
  TOO_FEW_ITEMS_MESSAGE,
  assignItem,
  cancelOrder,
  expectPartColumn,
  expectControlsOnScreen,
  expectPartsMatch,
  getSplit,
  itemIdsOf,
  itemPartLabel,
  orderWithItems,
  payOrder,
  saveSplit,
  selectedLabel,
  setPartCount,
  splitSection,
} from '../support/split';

// Split bill by item (plans/tuan-3-ngay-7-split-bill.md, R1-R14 and the Contract). Pricing config: tax 8.875%.
// Contract example: items 60.00 + 40.00 -> tax 5.33 / 3.55, totals 65.33 / 43.55.

function stampOf(projectName: string): string {
  return `${Date.now()}${projectName}`;
}

function isSplitUrl(url: string, orderId: string): boolean {
  return new URL(url).pathname === `/api/orders/${orderId}/split`;
}

function isSplitGet(response: Response, orderId: string): boolean {
  return response.request().method() === 'GET' && isSplitUrl(response.url(), orderId);
}

function isPreview(url: string, orderId: string): boolean {
  return new URL(url).pathname === `/api/orders/${orderId}/split/preview`;
}

/** Opens the detail page and waits for its GET /split answer, so the builder state is the loaded one. */
async function openDetail(page: Page, orderId: string): Promise<void> {
  const splitLoaded = page.waitForResponse((r) => isSplitGet(r, orderId));
  await page.goto(`/orders/${orderId}`);
  await splitLoaded;
}

function sorted(ids: string[]): string[] {
  return [...ids].sort();
}

test('builds a split on the detail page; preview and saved split equal the API', async ({ page, request }, testInfo) => {
  const { orderId, order, names } = await orderWithItems(request, `Split build ${stampOf(testInfo.project.name)}`, [60, 40]);
  const [a, b] = itemIdsOf(order, names);
  const previews: string[] = [];
  page.on('request', (r) => {
    const isPreviewRequest = r.method() === 'POST' && isPreview(r.url(), orderId);
    if (isPreviewRequest) previews.push(r.postData() ?? '');
  });

  await openDetail(page, orderId);

  // R13: no saved split -> 2 parts, every item unassigned, no preview yet.
  const section = splitSection(page);
  await expect(section).toBeVisible();
  const partCount = await selectedLabel(section.getByTestId('split-part-count'));
  expect(partCount).toBe('2');
  for (const name of names) {
    const part = await itemPartLabel(page, name, names);
    expect(part, `${name} starts unassigned`).toBe('Unassigned');
  }

  await assignItem(page, names[0], names, 1);
  // R13: preview only runs once every item has a part.
  await expect(section.getByTestId('split-part-row')).toHaveCount(0);
  expect(previews, 'no preview while an item is unassigned').toEqual([]);

  const previewed = page.waitForResponse((r) => r.request().method() === 'POST' && isPreview(r.url(), orderId));
  await assignItem(page, names[1], names, 2);
  const previewResponse = await previewed;
  await dataOf(previewResponse);

  await expectPartColumn(page, 'subtotal', ['$60.00', '$40.00']);
  await expectPartColumn(page, 'tax', ['$5.33', '$3.55']);
  await expectPartColumn(page, 'total', ['$65.33', '$43.55']);
  expect(previews, 'one preview POST for the change that completed the assignment').toHaveLength(1);
  const splitAfterPreview = await getSplit(request, orderId);
  expect(splitAfterPreview, 'preview saves nothing (R9)').toBeNull();

  const saved = page.waitForResponse((r) => r.request().method() === 'PUT' && isSplitUrl(r.url(), orderId));
  await section.getByTestId('split-save').click();
  const saveResponse = await saved;
  await dataOf(saveResponse);

  const split = await getSplit(request, orderId);
  expect(split, 'GET /split after Save split').not.toBeNull();
  expect(split!.parts.map((p) => sorted(p.itemIds))).toEqual([[a], [b]]);
  await expectPartsMatch(page, split!);
  // The split section sits outside the order summary: the order's own amounts are still found once each.
  const latestOrder = await getOrder(request, orderId);
  await expectDetailMatchesApi(page, latestOrder);
});

test('a saved split fills the builder after a reload', async ({ page, request }, testInfo) => {
  const { orderId, order, names } = await orderWithItems(request, `Split reload ${stampOf(testInfo.project.name)}`, [
    12.5, 7.25, 3.1,
  ]);
  const [a, b, c] = itemIdsOf(order, names);
  await openDetail(page, orderId);

  await setPartCount(page, 3);
  await assignItem(page, names[0], names, 3);
  await assignItem(page, names[1], names, 1);
  const previewed = page.waitForResponse((r) => r.request().method() === 'POST' && isPreview(r.url(), orderId));
  await assignItem(page, names[2], names, 2);
  await previewed;
  const saved = page.waitForResponse((r) => r.request().method() === 'PUT' && isSplitUrl(r.url(), orderId));
  await splitSection(page).getByTestId('split-save').click();
  const saveResponse = await saved;
  await dataOf(saveResponse);

  const split = await getSplit(request, orderId);
  expect(split!.parts.map((p) => sorted(p.itemIds))).toEqual([[b], [c], [a]]);

  const reloaded = page.waitForResponse((r) => isSplitGet(r, orderId));
  await page.reload();
  const reloadResponse = await reloaded;
  await dataOf(reloadResponse);

  // R13: saved split -> builder filled from it, part count = its number of parts.
  const section = splitSection(page);
  const partCount = await selectedLabel(section.getByTestId('split-part-count'));
  const firstPart = await itemPartLabel(page, names[0], names);
  const secondPart = await itemPartLabel(page, names[1], names);
  const thirdPart = await itemPartLabel(page, names[2], names);
  expect(partCount).toBe('3');
  expect(firstPart).toBe('Part 3');
  expect(secondPart).toBe('Part 1');
  expect(thirdPart).toBe('Part 2');
  await expectPartsMatch(page, split!);
});

test('removing an item clears the saved split and keeps the other assignments', async ({ page, request }, testInfo) => {
  const { orderId, order, names } = await orderWithItems(request, `Split clear ${stampOf(testInfo.project.name)}`, [
    9, 6, 3,
  ]);
  const [a, b, c] = itemIdsOf(order, names);
  await saveSplit(request, orderId, [[a], [b, c]]);
  await openDetail(page, orderId);
  const section = splitSection(page);
  const thirdPart = await itemPartLabel(page, names[2], names);
  expect(thirdPart).toBe('Part 2');
  await expect(section.getByTestId('split-message')).toHaveCount(0);

  await page.getByRole('button', { name: `Remove ${names[2]}`, exact: true }).click();

  // R14: the cleared message; the draft keeps the remaining items' parts and drops the removed item.
  await expect(section.getByTestId('split-message')).toHaveText(CLEARED_MESSAGE);
  await expect(section.getByTestId('split-item-part')).toHaveCount(2);
  const remainingNames = names.slice(0, 2);
  const firstPart = await itemPartLabel(page, names[0], remainingNames);
  const secondPart = await itemPartLabel(page, names[1], remainingNames);
  expect(firstPart).toBe('Part 1');
  expect(secondPart).toBe('Part 2');
  const splitAfterRemove = await getSplit(request, orderId);
  expect(splitAfterRemove, 'R5: removing an item clears the saved split').toBeNull();
});

for (const itemCount of [0, 1]) {
  test(`an open order with ${itemCount} item(s) shows the too-few-items message`, async ({ page, request }, testInfo) => {
    const orderId = await createOrder(request);
    for (let i = 0; i < itemCount; i++) {
      const item = await createMenuItem(request, `Split few ${stampOf(testInfo.project.name)} ${i}`, 4.5);
      await addItem(request, orderId, item.id, 1);
    }

    await page.goto(`/orders/${orderId}`);

    await expect(page.getByTestId('split-too-few-items')).toHaveText(TOO_FEW_ITEMS_MESSAGE);
  });
}

for (const status of ['Paid', 'Cancelled'] as const) {
  test(`a ${status} order shows its saved split read-only`, async ({ page, request }, testInfo) => {
    const { orderId, order, names } = await orderWithItems(request, `Split ${status} ${stampOf(testInfo.project.name)}`, [
      60, 40,
    ]);
    const [a, b] = itemIdsOf(order, names);
    const saved = await saveSplit(request, orderId, [[a], [b]]);
    await (status === 'Paid' ? payOrder(request, orderId) : cancelOrder(request, orderId));

    await openDetail(page, orderId);

    // R3/R14: the split can still be read; no builder, no buttons.
    const section = splitSection(page);
    await expect(section).toBeVisible();
    await expectPartsMatch(page, saved);
    await expectPartColumn(page, 'total', ['$65.33', '$43.55']);
    await expect(section.getByTestId('split-part-count')).toHaveCount(0);
    await expect(section.getByTestId('split-item-part')).toHaveCount(0);
    await expect(section.getByTestId('split-save')).toHaveCount(0);
    await expect(section.getByTestId('split-remove')).toHaveCount(0);
    await expect(section.getByRole('button')).toHaveCount(0);
    await expect(section.getByRole('combobox')).toHaveCount(0);
  });

  test(`a ${status} order with no saved split hides the split section`, async ({ page, request }, testInfo) => {
    const { orderId } = await orderWithItems(request, `Split none ${status} ${stampOf(testInfo.project.name)}`, [5, 6]);
    await (status === 'Paid' ? payOrder(request, orderId) : cancelOrder(request, orderId));

    await openDetail(page, orderId);

    await expect(splitSection(page)).toHaveCount(0);
  });
}

test('the split builder and parts fit at 375 px with no horizontal scroll', async ({ page, request }, testInfo) => {
  const { orderId, order, names } = await orderWithItems(request, `Split phone ${stampOf(testInfo.project.name)}`, [
    1234.56, 987.65, 45.1,
  ]);
  const [a, b, c] = itemIdsOf(order, names);
  const split = await saveSplit(request, orderId, [[a, c], [b]]);

  await openDetail(page, orderId);
  await expectPartsMatch(page, split);
  await page.screenshot({ path: testInfo.outputPath('split-phone.png'), fullPage: true });

  if (isPhone(page)) {
    const section = splitSection(page);
    await expectNoHorizontalPageScroll(page);
    await expectDetailFitsPhone(page);
    await expectControlsOnScreen(page, section.getByTestId('split-part-count'), 'Parts select');
    await expectControlsOnScreen(page, section.getByTestId('split-item-part'), 'Part N selects');
    for (const field of ['subtotal', 'discount', 'surcharge', 'tax', 'tip', 'total']) {
      await expectAllOnScreen(page, section.getByTestId(`split-part-${field}`), `part ${field} cells`);
    }
    await expectAllOnScreen(page, section.getByTestId('split-save'), 'Save split button', 'data-testid');
    await expectAllOnScreen(page, section.getByTestId('split-remove'), 'Remove split button', 'data-testid');
  }
});
