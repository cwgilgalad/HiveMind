// Renders the HiveMind mockups to screenshots/ in light and dark (ten PNGs).
//
// Playwright is not a dependency of this repository. Install it anywhere outside the repo, then
// point Node at it, for example:
//   NODE_PATH=<dir>/node_modules PLAYWRIGHT_BROWSERS_PATH=<dir>/browsers node design/mockups/screenshot.cjs
//
// The run fails (exit code 1) on any console error, page error, request that is not file://,
// page whose load takes more than 1000 ms, or interaction that does not reach the state it needs.
'use strict';

const fs = require('fs');
const path = require('path');
const { pathToFileURL } = require('url');
const { chromium } = require('playwright');

const ROOT = __dirname;
const OUT = path.join(ROOT, 'screenshots');
const SCHEMES = ['light', 'dark'];
const PAGES = ['index', 'search', 'pending'];
const LOAD_BUDGET_MS = 1000;

const failures = [];
const timings = [];

function fail(msg) {
  failures.push(msg);
  console.error('FAIL ' + msg);
}

function pageUrl(name) {
  return pathToFileURL(path.join(ROOT, name + '.html')).href;
}

async function check(page, what, fn, arg) {
  const ok = await page.evaluate(fn, arg);
  if (!ok) fail(what);
  return ok;
}

async function open(context, name, label) {
  const page = await context.newPage();
  page.on('console', (m) => { if (m.type() === 'error') fail(label + ': console error: ' + m.text()); });
  page.on('pageerror', (e) => fail(label + ': page error: ' + e.message));
  page.on('requestfailed', (r) => {
    if (r.url().startsWith('file:')) fail(label + ': could not load ' + r.url());
  });
  await page.route('**/*', (route) => {
    const url = route.request().url();
    if (url.startsWith('file:')) return route.continue();
    fail(label + ': blocked a request that is not file://: ' + url);
    return route.abort();
  });
  await page.goto(pageUrl(name), { waitUntil: 'load' });
  const ms = await page.evaluate(() => {
    const nav = performance.getEntriesByType('navigation')[0];
    return nav ? Math.round(nav.loadEventEnd) : -1;
  });
  timings.push({ page: label, loadEventEnd: ms });
  if (ms < 0 || ms > LOAD_BUDGET_MS) fail(label + ': loadEventEnd ' + ms + ' ms (budget ' + LOAD_BUDGET_MS + ' ms)');
  return page;
}

async function shoot(page, file) {
  await page.screenshot({ path: path.join(OUT, file), animations: 'disabled' });
  console.log('wrote screenshots/' + file);
}

async function run(browser, scheme) {
  const context = await browser.newContext({
    viewport: { width: 1440, height: 900 },
    deviceScaleFactor: 2,
    colorScheme: scheme
  });

  // The three pages as they first appear. The search scan starts streaming 2.5 s after load,
  // so this shot shows the starting count.
  for (const name of PAGES) {
    const page = await open(context, name, name + '-' + scheme);
    await page.mouse.move(1, 899);
    await shoot(page, name + '-' + scheme + '.png');
    await page.close();
  }

  // Edit menu open with its New submenu: Alt+E, Down (skips the disabled Redo), Right.
  {
    const label = 'index-menu-' + scheme;
    const page = await open(context, 'index', label);
    await page.keyboard.press('Alt+e');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowRight');
    await page.waitForTimeout(150);
    await check(page, label + ': New submenu open with Key focused', () => {
      const a = document.activeElement;
      const sub = a && a.closest('.menu');
      const parent = sub && sub.parentElement && sub.parentElement.querySelector('[aria-haspopup="menu"]');
      return !!(a && /^Key\b/.test(a.textContent.trim()) && parent &&
        parent.getAttribute('aria-expanded') === 'true');
    });
    await shoot(page, label + '.png');
    await page.close();
  }

  // Tooltips: a keyboard-focus tip on Back, then a hover tip on the ghost row. The page has one
  // live tooltip, so the first tip is copied into a static, aria-hidden element for this picture.
  {
    const label = 'index-tooltip-' + scheme;
    const page = await open(context, 'index', label);
    await page.keyboard.press('Shift');
    await page.focus('#nav-back');
    await page.waitForTimeout(100);
    const backTip = await check(page, label + ': keyboard tip on Back', () => {
      const t = document.getElementById('tip');
      return !!(t && !t.hidden && /Back/.test(t.textContent));
    });
    if (backTip) {
      await page.evaluate(() => {
        const t = document.getElementById('tip');
        const copy = t.cloneNode(true);
        copy.removeAttribute('id');
        copy.removeAttribute('role');
        copy.setAttribute('aria-hidden', 'true');
        document.body.appendChild(copy);
      });
    }
    const box = await page.locator('#ghost').boundingBox();
    await page.mouse.move(box.x + 120, box.y + box.height / 2);
    await page.waitForTimeout(700);
    await check(page, label + ': hover tip on the ghost row', () => {
      const t = document.getElementById('tip');
      return !!(t && !t.hidden && /Known but not set/.test(t.textContent));
    });
    await shoot(page, label + '.png');
    await page.close();
  }

  await context.close();
}

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const browser = await chromium.launch();
  try {
    for (const scheme of SCHEMES) await run(browser, scheme);
  } catch (e) {
    fail('run aborted: ' + (e && e.message ? e.message : e));
  } finally {
    await browser.close();
  }
  console.log('\nloadEventEnd (ms):');
  for (const t of timings) console.log('  ' + t.page.padEnd(22) + String(t.loadEventEnd).padStart(5));
  if (failures.length) {
    console.error('\n' + failures.length + ' failure(s).');
    process.exit(1);
  }
  console.log('\nAll screenshots written, no errors.');
})();
