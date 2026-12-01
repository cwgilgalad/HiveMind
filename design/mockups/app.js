/* HiveMind clickable mockups: the one script shared by all three pages.
   No framework, no build step, no external requests, ASCII only.
   It loads in <head> without defer, so a saved theme applies before the first paint.
   Everything else runs on DOMContentLoaded. The menu, tooltip, tree and list code is written once
   here; the pages hold only their own content. */
(function () {
  'use strict';

  /* ---------- Theme: system by default, or the saved choice ---------- */
  var THEME_KEY = 'hivemind-mockup-theme';
  var root = document.documentElement;
  var darkQuery = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;

  function readTheme() {
    var v = null;
    try { v = localStorage.getItem(THEME_KEY); } catch (e) { v = null; }
    return v === 'light' || v === 'dark' ? v : 'system';
  }
  function saveTheme(v) {
    try {
      if (v === 'system') localStorage.removeItem(THEME_KEY); else localStorage.setItem(THEME_KEY, v);
    } catch (e) { /* storage blocked: the choice lasts until the page closes */ }
  }
  function applyTheme(v) {
    if (v === 'light' || v === 'dark') root.setAttribute('data-theme', v);
    else root.removeAttribute('data-theme');
  }
  function shownTheme() {
    return root.getAttribute('data-theme') || (darkQuery && darkQuery.matches ? 'dark' : 'light');
  }
  var themeChoice = readTheme();
  applyTheme(themeChoice);

  /* ---------- Helpers ---------- */
  var PAGE = 'index';
  function $(s, r) { return (r || document).querySelector(s); }
  function $$(s, r) { return Array.prototype.slice.call((r || document).querySelectorAll(s)); }
  function esc(s) {
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }
  function go(url) { window.location.href = url; }

  /* ---------- Icons: 16x16 stroke paths, drawn once into a hidden sprite ---------- */
  var ICONS = {
    back: 'M13 8H3M7 4 3 8l4 4',
    fwd: 'M3 8h10M9 4l4 4-4 4',
    up: 'M8 13V3M4 7l4-4 4 4',
    refresh: 'M13 8a5 5 0 1 1-1.6-3.7M13 2.5v2.8h-2.8',
    chev: 'M6 4l4 4-4 4',
    chevd: 'M4 6l4 4 4-4',
    search: 'M7 2.5a4.5 4.5 0 1 1 0 9 4.5 4.5 0 0 1 0-9zM10.3 10.3l3.2 3.2',
    x: 'M4 4l8 8M12 4l-8 8',
    plus: 'M8 3v10M3 8h10',
    min: 'M3 8h10',
    max: 'M3.5 3.5h9v9h-9z',
    star: 'M8 2l1.8 3.8 4.2.5-3.1 2.9.8 4.1L8 11.3l-3.7 2 .8-4.1L2 6.3l4.2-.5z',
    hash: 'M6.5 2.5l-1 11M10.5 2.5l-1 11M2.5 6h11M2.5 10h11',
    pc: 'M2 3h12v8H2zM5.5 14h5M8 11v3',
    hive: 'M8 1.8l5.5 3.1v6.2L8 14.2l-5.5-3.1V4.9zM2.5 4.9L8 8l5.5-3.1M8 8v6.2',
    folder: 'M2 4h4.2l1.5 1.6H14v6.9H2z',
    globe: 'M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM2 8h12M8 2c2.2 2.2 2.2 9.8 0 12M8 2c-2.2 2.2-2.2 9.8 0 12',
    disk: 'M2.5 9.5h11V13h-11zM2.5 9.5l1.8-6h7.4l1.8 6M11 11.3h.01',
    camera: 'M2 5h3l1.2-1.5h3.6L11 5h3v7.5H2zM8 6.5a2.3 2.3 0 1 0 0 4.6 2.3 2.3 0 0 0 0-4.6z',
    filter: 'M2.5 3.5h11L9.5 8.3v4.2l-3 1.5V8.3z',
    columns: 'M2.5 3h11v10h-11zM6.3 3v10M9.8 3v10',
    info: 'M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM8 7.3V11M8 5h.01',
    shield: 'M8 1.5l5 2v4.2c0 3-2.1 5.4-5 6.8-2.9-1.4-5-3.8-5-6.8V3.5zM5.8 8l1.5 1.5 3-3',
    low: 'M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM5.4 8.2l1.8 1.8 3.4-3.6',
    med: 'M8 2.2l6.2 11H1.8zM8 6.5v3.2M8 11.4h.01',
    high: 'M5.5 1.8h5l3.7 3.7v5l-3.7 3.7h-5l-3.7-3.7v-5zM8 4.8v4M8 11.2h.01',
    crit: 'M5.5 1.8h5l3.7 3.7v5l-3.7 3.7h-5l-3.7-3.7v-5zM6 6l4 4M10 6l-4 4',
    lock: 'M4 7.3h8v6.2H4zM5.6 7.3V5.4a2.4 2.4 0 0 1 4.8 0v1.9',
    clock: 'M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM8 4.6V8l2.4 1.5',
    note: 'M3.5 1.8h6l3 3v9.4h-9zM9.5 1.8v3h3M5.5 8h5M5.5 10.6h5',
    sun: 'M8 5.3a2.7 2.7 0 1 0 0 5.4 2.7 2.7 0 0 0 0-5.4zM8 1.3v1.4M8 13.3v1.4M1.3 8h1.4M13.3 8h1.4M3.3 3.3l1 1M11.7 11.7l1 1M3.3 12.7l1-1M11.7 4.3l1-1',
    moon: 'M13.2 9.6A5.6 5.6 0 0 1 6.4 2.8a5.6 5.6 0 1 0 6.8 6.8z',
    panel: 'M2.5 3h11v10h-11zM10 3v10',
    check: 'M3.5 8.5l3 3 6-7',
    dot: ['M8 8h.01', 'stroke-width="5"'],
    more: ['M3.5 8h.01M8 8h.01M12.5 8h.01', 'stroke-width="2.5"'],
    ghost: ['M8 2.5a5.5 5.5 0 1 0 0 11 5.5 5.5 0 0 0 0-11z', 'stroke-dasharray="2.2 2"'],
    stop: 'M4.5 4.5h7v7h-7z',
    undo: 'M5 3.5L2.5 6 5 8.5M2.5 6h7a3.5 3.5 0 0 1 0 7H7',
    user: 'M8 2.3a2.6 2.6 0 1 0 0 5.2 2.6 2.6 0 0 0 0-5.2zM3 13.7c.6-2.6 2.6-4.1 5-4.1s4.4 1.5 5 4.1',
    db: 'M8 2c2.8 0 5 .9 5 2s-2.2 2-5 2-5-.9-5-2 2.2-2 5-2zM3 4v8c0 1.1 2.2 2 5 2s5-.9 5-2V4M3 8c0 1.1 2.2 2 5 2s5-.9 5-2',
    rec: 'M8 4.3a3.7 3.7 0 1 0 0 7.4 3.7 3.7 0 0 0 0-7.4z',
    save: 'M3 2.5h8l2.5 2.5v8.5H3zM5.5 2.5v3h5v-3M5.5 13.5v-4h5v4',
    copy: 'M5.5 5.5h8v8h-8zM2.5 10.5v-8h8',
    str: 'M3 4h10M3 8h10M3 12h6',
    tilde: 'M2.5 9.2c1.4-2.4 3-2.6 5.5-1.2s4.1 1.2 5.5-1.2',
    logo: 'M8 1.2l5.9 3.4v6.8L8 14.8l-5.9-3.4V4.6zM8 5l2.6 1.5v3L8 11l-2.6-1.5v-3z'
  };
  function svg(name, cls) {
    return '<svg class="i' + (cls ? ' ' + cls : '') + '" aria-hidden="true" focusable="false"><use href="#i-' +
      name + '"></use></svg>';
  }
  function buildSprite() {
    var s = '';
    Object.keys(ICONS).forEach(function (k) {
      var v = ICONS[k], d = typeof v === 'string' ? v : v[0], extra = typeof v === 'string' ? '' : ' ' + v[1];
      s += '<symbol id="i-' + k + '" viewBox="0 0 16 16"><path d="' + d + '"' + extra + '></path></symbol>';
    });
    var box = document.createElement('div');
    box.innerHTML = '<svg class="sprite" aria-hidden="true" focusable="false">' + s + '</svg>';
    document.body.insertBefore(box.firstChild, document.body.firstChild);
  }
  /* Pages write <i data-i="name"></i>; this swaps each for the inline SVG. It builds the SVG with
     DOM calls, not markup, and takes each link from a table of the ICONS names, so the page's
     attribute text is never parsed as HTML or used as a URL. An unknown name is left alone. */
  function placeIcons() {
    var NS = 'http://www.w3.org/2000/svg';
    var links = {};
    Object.keys(ICONS).forEach(function (k) { links[k] = '#i-' + k; });
    $$('i[data-i]').forEach(function (i) {
      var name = i.getAttribute('data-i');
      if (!Object.prototype.hasOwnProperty.call(links, name)) return;
      var s = document.createElementNS(NS, 'svg');
      s.setAttribute('class', 'i' + (i.className ? ' ' + i.className : ''));
      s.setAttribute('aria-hidden', 'true');
      s.setAttribute('focusable', 'false');
      var u = document.createElementNS(NS, 'use');
      u.setAttribute('href', links[name]);
      s.appendChild(u);
      i.parentNode.replaceChild(s, i);
    });
  }

  /* ---------- Toasts: polite, self-dismissing, never take focus ---------- */
  var toastBox = null;
  function toast(html, ms) {
    if (!toastBox) return null;
    var t = document.createElement('div');
    t.className = 'toast';
    t.innerHTML = html;
    while (toastBox.children.length > 2) toastBox.removeChild(toastBox.firstChild);
    toastBox.appendChild(t);
    setTimeout(function () { if (t.parentNode) t.parentNode.removeChild(t); }, ms || 4000);
    return t;
  }
  function say(text) { toast(svg('info') + '<span>' + esc(text) + '</span>'); }
  function notWired(cmd) { say('Not wired up in the mockup: ' + String(cmd).replace(/\.\.\.$/, '')); }

  /* ---------- Shared chrome: title bar, address bar, status bar, navigation tree ---------- */
  function titlebar(el) {
    var act = PAGE === 'search' ? 1 : 0;
    var tabs = [['index.html', 'W32Time', 'folder'], ['search.html', 'Search: tls', 'search']];
    var h = '<div class="logo">' + svg('logo') + '<span class="vh">HiveMind</span></div>' +
      '<nav class="tabs" aria-label="Open tabs">';
    tabs.forEach(function (t, i) {
      var on = i === act;
      h += '<div class="tab' + (on ? ' active' : '') + '"><a class="tab-link" href="' + t[0] + '"' +
        (on ? ' aria-current="page"' : '') + '>' + svg(t[2]) + '<span>' + esc(t[1]) + '</span></a>' +
        '<button type="button" class="btn-icon tab-x" aria-label="Close tab ' + esc(t[1]) +
        '" data-tip="Close tab (Ctrl+W)" data-a="Close tab">' + svg('x') + '</button></div>';
    });
    h += '<button type="button" class="btn-icon tab-new" aria-label="New tab" data-tip="New tab (Ctrl+T)"' +
      ' data-a="New tab">' + svg('plus') + '</button></nav><div class="drag"></div>' +
      '<button type="button" class="btn-icon tb-btn" id="theme-btn" data-act="themeToggle"' +
      ' data-tip="Switch theme"></button><span class="cap-sep" aria-hidden="true"></span>' +
      cap('min', 'Minimize') + cap('max', 'Maximize') + cap('x', 'Close');
    el.innerHTML = h;
  }
  function cap(icon, name) {
    return '<button type="button" class="cap" aria-label="' + name + '" data-tip="' + name + '" data-a="' +
      name + ' window">' + svg(icon) + '</button>';
  }

  function navBtn(id, icon, name, key, attrs) {
    return '<button type="button" class="btn-icon" id="' + id + '" aria-label="' + name +
      '" aria-keyshortcuts="' + ariaKeys(key) + '" data-tip="' + name + ' (' + key + ')" ' + attrs + '>' +
      svg(icon) + '</button>';
  }
  function addressBar(el) {
    var crumbs = (document.body.getAttribute('data-crumbs') || 'Computer').split('|');
    var h = navBtn('nav-back', 'back', 'Back', 'Alt+Left', PAGE === 'index' ? 'data-a="Back"' : 'data-act="back"') +
      navBtn('nav-fwd', 'fwd', 'Forward', 'Alt+Right', 'aria-disabled="true"') +
      navBtn('nav-up', 'up', 'Parent key', 'Alt+Up', 'data-a="Parent key"') +
      navBtn('nav-refresh', 'refresh', 'Refresh', 'F5', 'data-a="Refresh"') +
      '<nav class="crumbs" aria-label="Address"><ol>';
    crumbs.forEach(function (c, i) {
      var last = i === crumbs.length - 1;
      h += '<li>' + (i ? svg('chev', 'sep-i') : '') + '<button type="button" class="crumb"' +
        (last ? ' aria-current="location"' : ' data-a="Go to ' + esc(c) + '"') + '>' + esc(c) + '</button></li>';
    });
    h += '</ol><button type="button" class="btn-icon" aria-label="Recent locations" data-a="Recent locations"' +
      ' data-tip="Recent locations. To type or paste a path in any format, press Ctrl+L.">' + svg('chevd') +
      '</button></nav><button type="button" class="searchbtn" data-act="search" aria-keyshortcuts="Control+K"' +
      ' data-tip="Search names, data and meanings across the registry (Ctrl+K)">' + svg('search') +
      '<span>Search everything</span><kbd>Ctrl+K</kbd></button>';
    if ($('#insp')) {
      h += '<button type="button" class="btn-icon" id="insp-btn" aria-label="Inspector" aria-pressed="true"' +
        ' aria-keyshortcuts="Control+I" data-act="insp" data-tip="Inspector (Ctrl+I)">' + svg('panel') + '</button>';
    }
    el.innerHTML = h;
  }

  function seg(id, icon, text, tip, cmd) {
    return '<button type="button" class="seg" id="' + id + '" data-a="' + cmd + '" data-tip="' + tip + '">' +
      svg(icon) + '<span>' + text + '</span></button>';
  }
  function statusBar(el) {
    var sep = '<span class="sep" aria-hidden="true">|</span>';
    el.innerHTML = '<a class="tray" href="pending.html" aria-keyshortcuts="Control+Shift+Enter" data-tip="Changes' +
      ' staged but not yet written. Review them, add a ticket note, then apply. Nothing changes until you do.">' +
      '<span class="pill" id="pend-n">' + base + '</span><span>pending changes - Review</span>' +
      '<kbd>Ctrl+Shift+Enter</kbd></a><span class="grow"></span>' +
      seg('seg-user', 'user', 'Standard user', 'HiveMind runs without admin rights. Changes that need them ask when you apply.',
        'Elevation details') + sep +
      seg('seg-index', 'db', 'Index: ready', 'The search index is up to date, so Search everything is instant. It is encrypted' +
        ' and skips SAM and SECURITY.', 'Index settings') + sep +
      seg('seg-rec', 'rec', 'Rec: off', 'Not recording. Record (Ctrl+R) captures what an app or installer changes in the' +
        ' registry.', 'Record');
  }

  /* [label, icon, children, flags]; flags: o = open, s = selected. */
  var TREE = [
    ['Favorites', 'star', [['Services', 'folder'], ['TLS 1.0 Server', 'folder'], ['Explorer Advanced', 'folder']]],
    ['Smart folders', 'hash', [['Changed this week', 'hash'], ['Services set to Disabled', 'hash']]],
    ['This PC', 'pc', [
      ['HKCR', 'hive', [['*', 'folder'], ['.reg', 'folder'], ['CLSID', 'folder']]],
      ['HKCU', 'hive', [['Control Panel', 'folder'], ['Environment', 'folder'], ['SOFTWARE', 'folder']]],
      ['HKLM', 'hive', [
        ['SAM', 'lock'], ['SECURITY', 'lock'],
        ['SOFTWARE', 'folder', [['Classes', 'folder'], ['Contoso', 'folder'], ['Microsoft', 'folder'],
          ['Policies', 'folder']]],
        ['SYSTEM', 'folder', [
          ['CurrentControlSet', 'folder', [
            ['Control', 'folder', [['Lsa', 'folder'], ['SecurityProviders', 'folder']]],
            ['Services', 'folder', [['Tcpip', 'folder'], ['W32Time', 'folder', null, 's'], ['WinDefend', 'folder'],
              ['WinRM', 'folder']], 'o']
          ], 'o'],
          ['Setup', 'folder', [['Status', 'folder']]]
        ], 'o']
      ], 'o'],
      ['HKU', 'hive', [['.DEFAULT', 'folder'], ['S-1-5-18', 'folder']]],
      ['HKCC', 'hive', [['Software', 'folder'], ['System', 'folder']]]
    ], 'o'],
    ['Remote', 'globe', [['WS-0142', 'pc']]],
    ['Offline', 'disk', [['Open a hive file...', 'plus']]],
    ['Snapshots', 'camera', [['Before patching (Nov 12)', 'camera']]]
  ];
  var treeId = 0;
  function treeHtml(nodes, depth) {
    return nodes.map(function (n) {
      var label = n[0], icon = n[1], kids = n[2], flags = n[3] || '', id = 'tl' + (++treeId);
      var locked = icon === 'lock';
      var a = ' role="treeitem" tabindex="-1" aria-labelledby="' + id + '" data-path="' + esc(label) + '"';
      if (kids) a += ' aria-expanded="' + (flags.indexOf('o') >= 0 ? 'true' : 'false') + '"';
      if (flags.indexOf('s') >= 0 && PAGE !== 'search') a += ' aria-selected="true"';
      if (depth === 0) a += ' data-sec="1"';
      if (locked) a += ' data-tip="No access: only SYSTEM can read this hive. HiveMind never indexes it."';
      return '<li' + a + '><div class="ti' + (depth === 0 ? ' tsec' : '') + '"><span class="tw">' +
        (kids ? svg('chev') : '') + '</span>' + svg(locked ? 'folder' : icon, 'ic') + (locked ? svg('lock', 'lock') : '') +
        '<span id="' + id + '">' + esc(label) + (locked ? '<span class="vh"> (no access)</span>' : '') + '</span></div>' +
        (kids ? '<ul role="group">' + treeHtml(kids, depth + 1) + '</ul>' : '') + '</li>';
    }).join('');
  }

  /* ---------- Menus: one table drives the menu bar, its shortcuts and the README ----------
     'Label|Shortcut|action', '!' prefix = disabled, '-' = separator,
     {s: submenu}, {c: checkbox}, {r: radio, g: group, v: value}. No action = "not wired up" toast. */
  var MENUS = [
    ['File', 'F', [
      'New tab|Ctrl+T', 'Close tab|Ctrl+W', '-',
      'Import...', 'Export...|Ctrl+E',
      {s: 'Export as', items: ['Registry file (.reg)...', 'CSV...', 'JSON...', 'XML...', 'HTML report...',
        'PowerShell script...', 'C# code...']}, '-',
      'Load hive...', '!Unload hive', 'Open hive file (read-only)...', 'Open offline installation...', '-',
      'Connect network registry...', '!Disconnect network registry', '-',
      'Print...', '-', 'Exit|Alt+F4'
    ]],
    ['Edit', 'E', [
      'Undo staged edit|Ctrl+Z|undo', '!Redo staged edit|Ctrl+Y', '-',
      {s: 'New', items: ['Key', '-', 'String value', 'DWORD (32-bit) value', 'QWORD (64-bit) value', 'Binary value',
        'Multi-string value', 'Expandable string value']},
      'Modify...', 'Modify raw...', 'Edit as text...', 'Rename|F2', 'Delete|Del', '-',
      'Copy|Ctrl+C', 'Paste|Ctrl+V', 'Copy path|Ctrl+Shift+C',
      {s: 'Copy path as', items: ['Short path (HKLM\\...)', 'Full path (HKEY_LOCAL_MACHINE\\...)',
        'PowerShell path (HKLM:\\...)', '.reg file header', 'Native path (\\REGISTRY\\...)', 'Escaped for code']}, '-',
      'Permissions...', '-',
      'Find...|Ctrl+F', 'Find next|F3', 'Search everything...|Ctrl+K|search', '-',
      'Review and apply...|Ctrl+Shift+Enter|review', 'Save pending changes as file...', 'Discard pending changes...'
    ]],
    ['View', 'V', [
      {c: 'Inspector', k: 'Ctrl+I', act: 'insp', on: true}, {c: 'Status bar', act: 'status', on: true}, '-',
      {c: 'Expert mode'}, 'Columns...',
      {s: 'Density', items: [{r: 'Compact', g: 'density', v: 'compact', on: true},
        {r: 'Comfortable', g: 'density', v: 'comfortable'}]},
      {s: 'Theme', items: [{r: 'System', g: 'theme', v: 'system', act: 'theme'},
        {r: 'Light', g: 'theme', v: 'light', act: 'theme'}, {r: 'Dark', g: 'theme', v: 'dark', act: 'theme'}]}, '-',
      {s: 'Registry view', items: [{r: '64-bit', g: 'bits', v: '64', on: true},
        {r: '32-bit (WOW6432Node)', g: 'bits', v: '32'}]},
      {c: 'Native namespace (\\REGISTRY)'}, 'Split view', '-',
      'Expand all below|Num *', 'Refresh|F5'
    ]],
    ['Go', 'G', [
      'Back|Alt+Left|back', '!Forward|Alt+Right', 'Parent key|Alt+Up', '-',
      'Address bar|Ctrl+L, Alt+D', 'Go to anything...|Ctrl+P', 'Command palette...|Ctrl+Shift+P', '-',
      'Next tab|Ctrl+Tab', 'Previous tab|Ctrl+Shift+Tab', '-',
      {s: 'Sources', items: ['This PC', 'Remote machines', 'Offline hives and installations', 'Snapshots']},
      'History||history'
    ]],
    ['Favorites', 'A', [
      'Add to favorites...|Ctrl+D', '!Remove from favorites', 'Organize favorites...', 'Import regedit favorites...', '-',
      'Services|Ctrl+1', 'TLS 1.0 Server|Ctrl+2', 'Explorer Advanced|Ctrl+3', '-',
      'Save search as smart folder...', 'Organize smart folders...'
    ]],
    ['Tools', 'T', [
      'Record changes...|Ctrl+R', 'Open capture...', '-',
      'Take snapshot...', 'Restore from snapshot...', 'Create restore point...', 'Compare...', '-',
      'Permissions Studio...', 'Weak permissions audit', 'Startup entries', 'Who touches this key?', 'Space analyzer', '-',
      '.reg workbench...', 'Show equivalent command', 'Knowledge packs...', '-',
      '!Drop admin rights||drop', 'Settings...'
    ]],
    ['Help', 'H', [
      'Keyboard shortcuts', 'Show teaching tips again||tips', 'Why was this denied?||why', '-', 'Help topics|F1', 'About HiveMind'
    ]]
  ];
  var SHORTCUTS = {};
  function ariaKeys(k) {
    var map = {Ctrl: 'Control', Left: 'ArrowLeft', Right: 'ArrowRight', Up: 'ArrowUp', Del: 'Delete', 'Num *': '*'};
    return k.split(', ').map(function (c) {
      return c.split('+').map(function (p) { return map[p] || p; }).join('+');
    }).join(' ');
  }

  var menuBar = null, openTop = null, lastOutside = null, subTimer = 0, altArmed = false;
  var hooks = {}, staged = {}, base = 2;

  function parseItem(it) {
    if (typeof it !== 'string') return it;
    if (it === '-') return {sep: true};
    var dis = it.charAt(0) === '!', p = (dis ? it.slice(1) : it).split('|');
    return {t: p[0], k: p[1] || '', act: p[2] || '', dis: dis};
  }
  function itemsHtml(list) {
    return list.map(function (raw) {
      var it = parseItem(raw);
      if (it.sep) return '<div role="separator"></div>';
      var label = it.t || it.s || it.c || it.r, role = 'menuitem', a = '', sub = '', ic = '';
      if (it.c) { role = 'menuitemcheckbox'; ic = svg('check'); a += ' aria-checked="' + !!it.on + '"'; }
      if (it.r) {
        role = 'menuitemradio'; ic = svg('dot');
        a += ' aria-checked="' + !!it.on + '" data-g="' + it.g + '" data-v="' + it.v + '"';
      }
      if (it.s) {
        a += ' aria-haspopup="menu" aria-expanded="false"';
        sub = '<div class="menu sub" role="menu" aria-label="' + esc(label) + '" hidden>' + itemsHtml(it.items) + '</div>';
      }
      if (it.k) a += ' aria-keyshortcuts="' + ariaKeys(it.k) + '"';
      if (it.dis) a += ' aria-disabled="true"';
      if (it.act) a += ' data-act="' + it.act + '"';
      return '<div class="mw" role="none"><div class="mi" role="' + role + '" tabindex="-1" data-cmd="' + esc(label) +
        '"' + a + '><span class="mi-ic">' + ic + '</span><span>' + esc(label) + '</span><span class="mi-k">' +
        esc(it.k || '') + '</span><span class="mi-s">' + (it.s ? svg('chev') : '') + '</span></div>' + sub + '</div>';
    }).join('');
  }
  function buildMenubar(el) {
    el.setAttribute('role', 'menubar');
    el.setAttribute('aria-label', 'Main menu');
    el.innerHTML = MENUS.map(function (m, i) {
      var name = m[0], at = name.toLowerCase().indexOf(m[1].toLowerCase());
      return '<div class="mw" role="none"><button type="button" class="mb-item" role="menuitem" id="mb-' + i +
        '" tabindex="' + (i ? -1 : 0) + '" aria-haspopup="menu" aria-expanded="false" aria-keyshortcuts="Alt+' + m[1] +
        '" data-key="' + m[1] + '">' + name.slice(0, at) + '<span class="ak">' + name.charAt(at) + '</span>' +
        name.slice(at + 1) + '</button><div class="menu" role="menu" aria-labelledby="mb-' + i + '" hidden>' +
        itemsHtml(m[2]) + '</div></div>';
    }).join('');
    $$('.mi', el).forEach(function (mi) {
      var k = $('.mi-k', mi).textContent;
      if (k) k.split(', ').forEach(function (c) { if (!SHORTCUTS[c]) SHORTCUTS[c] = mi; });
    });
  }
  function tops() { return $$('.mb-item', menuBar); }
  function menuOf(t) { return t.nextElementSibling; }
  function itemsOf(menu) { return $$(':scope > .mw > .mi', menu); }
  function isOff(mi) { return mi.getAttribute('aria-disabled') === 'true'; }
  function usable(menu) { return itemsOf(menu).filter(function (m) { return !isOff(m); }); }
  function setOpen(t, open) {
    var m = menuOf(t);
    t.setAttribute('aria-expanded', open ? 'true' : 'false');
    m.hidden = !open;
    if (!open) $$('.mi[aria-expanded="true"]', m).forEach(function (s) { setOpen(s, false); });
  }
  function rove(t) { tops().forEach(function (b) { b.tabIndex = b === t ? 0 : -1; }); }
  function openTopMenu(t, into, last) {
    if (openTop && openTop !== t) setOpen(openTop, false);
    rove(t); setOpen(t, true); openTop = t;
    var u = usable(menuOf(t));
    (into && u.length ? u[last ? u.length - 1 : 0] : t).focus();
  }
  function closeMenus(restore) {
    if (openTop) setOpen(openTop, false);
    openTop = null;
    if (restore) leaveBar();
  }
  function leaveBar() {
    var r = lastOutside;
    if (r && r !== document.body && document.contains(r) && r.getClientRects().length) r.focus();
    else if (menuBar.contains(document.activeElement)) document.activeElement.blur();
  }
  function openSub(mi, into) {
    var m = menuOf(mi);
    itemsOf(mi.closest('.menu')).forEach(function (s) {
      if (s !== mi && s.getAttribute('aria-expanded') === 'true') setOpen(s, false);
    });
    setOpen(mi, true);
    m.classList.remove('flip');
    if (m.getBoundingClientRect().right > window.innerWidth - 4) m.classList.add('flip');
    if (into) { var u = usable(m); if (u[0]) u[0].focus(); }
  }
  function activate(mi) {
    if (isOff(mi)) return;
    closeMenus(true);
    runItem(mi);
  }
  function runItem(mi) {
    var cmd = mi.getAttribute('data-cmd');
    if (isOff(mi)) { say(cmd + ' is not available right now.'); return; }
    if (mi.getAttribute('data-g') === 'theme') setTheme(mi.getAttribute('data-v'));
    else run(mi.getAttribute('data-act'), cmd, mi);
  }
  function byKey(ch) {
    return tops().filter(function (b) { return b.getAttribute('data-key') === ch.toUpperCase(); })[0] || null;
  }
  function onBarKey(e) {
    var t = e.target, k = e.key, list = tops(), top = t.classList.contains('mb-item');
    if (!top && !t.classList.contains('mi')) return;
    var cur = top ? t : openTop, i = list.indexOf(cur);
    function sideways(d) {
      var n = list[(i + d + list.length) % list.length];
      if (top && !openTop) { rove(n); n.focus(); } else openTopMenu(n, !top);
    }
    if (top) {
      if (k === 'ArrowRight' || k === 'ArrowLeft') sideways(k === 'ArrowRight' ? 1 : -1);
      else if (k === 'ArrowDown' || k === 'Enter' || k === ' ') openTopMenu(t, true);
      else if (k === 'ArrowUp') openTopMenu(t, true, true);
      else if (k === 'Home' || k === 'End') { var e2 = list[k === 'Home' ? 0 : list.length - 1]; rove(e2); e2.focus(); }
      else if (k === 'Escape') { if (openTop) closeMenus(false); else leaveBar(); }
      else if (k === 'Tab') { closeMenus(false); return; }
      else if (k.length === 1 && !e.ctrlKey && !e.altKey && byKey(k)) openTopMenu(byKey(k), true);
      else return;
      e.preventDefault();
      return;
    }
    var menu = t.closest('.menu'), sub = menu.classList.contains('sub'), u = usable(menu), j = u.indexOf(t);
    var popup = t.getAttribute('aria-haspopup') === 'menu';
    if (k === 'ArrowDown') u[(j + 1) % u.length].focus();
    else if (k === 'ArrowUp') u[(j - 1 + u.length) % u.length].focus();
    else if (k === 'Home') u[0].focus();
    else if (k === 'End') u[u.length - 1].focus();
    else if (k === 'ArrowRight') { if (popup) openSub(t, true); else sideways(1); }
    else if (k === 'ArrowLeft') {
      if (sub) { var p = menu.previousElementSibling; setOpen(p, false); p.focus(); } else sideways(-1);
    } else if (k === 'Enter' || k === ' ') { if (popup) openSub(t, true); else activate(t); }
    else if (k === 'Escape') {
      if (sub) { var q = menu.previousElementSibling; setOpen(q, false); q.focus(); }
      else { closeMenus(false); cur.focus(); }
    } else if (k === 'Tab') closeMenus(true);
    else return;
    e.preventDefault();
  }
  function wireMenubar() {
    menuBar.addEventListener('keydown', onBarKey);
    menuBar.addEventListener('click', function (e) {
      var t = e.target.closest('.mb-item, .mi');
      if (!t) return;
      if (t.classList.contains('mb-item')) {
        if (openTop === t) { closeMenus(false); t.focus(); } else openTopMenu(t, false);
      } else if (t.getAttribute('aria-haspopup') === 'menu') openSub(t, false);
      else activate(t);
    });
    menuBar.addEventListener('mouseover', function (e) {
      var t = e.target.closest('.mb-item, .mi');
      if (!t) return;
      if (t.classList.contains('mb-item')) { if (openTop && openTop !== t) openTopMenu(t, false); return; }
      if (document.activeElement !== t) t.focus({preventScroll: true});
      var menu = t.closest('.menu');
      clearTimeout(subTimer);
      subTimer = setTimeout(function () {
        itemsOf(menu).forEach(function (s) {
          if (s !== t && s.getAttribute('aria-expanded') === 'true') setOpen(s, false);
        });
        if (t.getAttribute('aria-haspopup') === 'menu' && t.getAttribute('aria-expanded') !== 'true') openSub(t, false);
      }, 200);
    });
    document.addEventListener('mousedown', function (e) {
      if (openTop && !menuBar.contains(e.target)) closeMenus(false);
    }, true);
  }
  function toggleBar() {
    if (menuBar.contains(document.activeElement)) { closeMenus(false); leaveBar(); return; }
    ($('.mb-item[tabindex="0"]', menuBar) || tops()[0]).focus();
  }

  /* ---------- Tooltips (WCAG 1.4.13): hover after 500 ms, keyboard focus at once, Escape hides ---------- */
  var tip = null, tipFor = null, tipWait = null, showT = 0, hideT = 0, tipGone = null;
  function tipShow(el) {
    clearTimeout(showT); clearTimeout(hideT);
    tipWait = null;
    if (tipFor && tipFor !== el) tipFor.removeAttribute('aria-describedby');
    tipFor = el;
    tip.textContent = el.getAttribute('data-tip');
    el.setAttribute('aria-describedby', 'tip');
    tip.hidden = false;
    var r = el.getBoundingClientRect(), w = tip.offsetWidth, h = tip.offsetHeight;
    var x = r.width > 360 ? r.left + 32 : r.left + r.width / 2 - w / 2, y = r.bottom + 6;
    x = Math.min(Math.max(8, x), window.innerWidth - w - 8);
    if (y + h > window.innerHeight - 8) y = r.top - h - 6;
    tip.style.transform = 'translate(' + Math.round(x) + 'px,' + Math.round(Math.max(8, y)) + 'px)';
  }
  function tipHide() {
    clearTimeout(showT); clearTimeout(hideT);
    tipWait = null;
    if (tipFor) tipFor.removeAttribute('aria-describedby');
    tipFor = null;
    if (tip) tip.hidden = true;
  }
  function wireTips() {
    document.addEventListener('mouseover', function (e) {
      if (tip.contains(e.target)) { clearTimeout(hideT); return; }
      var el = e.target.closest('[data-tip]');
      if (el !== tipGone) tipGone = null;
      if (el && el === tipFor) { clearTimeout(hideT); return; }
      if (!el || el === tipWait || el === tipGone) return;
      clearTimeout(showT);
      tipWait = el;
      showT = setTimeout(function () { tipShow(el); }, tipFor ? 0 : 500);
    });
    document.addEventListener('mouseout', function (e) {
      var to = e.relatedTarget, from = e.target.closest('[data-tip]') || (tip.contains(e.target) ? tip : null);
      if (!from || (to && from.contains(to))) return;
      if (from === tipGone) tipGone = null;
      if (from === tipWait) { clearTimeout(showT); tipWait = null; }
      if (tipFor && !(to && (tip.contains(to) || tipFor.contains(to)))) hideT = setTimeout(tipHide, 150);
    });
    document.addEventListener('focusin', function (e) {
      var el = e.target;
      if (menuBar && !menuBar.contains(el)) lastOutside = el;
      if (!el.hasAttribute || !el.hasAttribute('data-tip')) return;
      var kb = true;
      try { kb = el.matches(':focus-visible'); } catch (x) { kb = true; }
      if (kb) tipShow(el);
    });
    document.addEventListener('focusout', function (e) { if (e.target === tipFor) tipHide(); });
    document.addEventListener('mousedown', function (e) {
      if (tipFor && !tip.contains(e.target)) { tipGone = tipFor.contains(e.target) ? tipFor : null; tipHide(); }
    });
    document.addEventListener('scroll', function () { if (tipFor) tipHide(); }, true);
    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && tipFor) { e.preventDefault(); e.stopPropagation(); tipGone = tipFor; tipHide(); }
    }, true);
  }

  /* ---------- Commands: menus, shortcuts and buttons all land here ---------- */
  function run(act, cmd, el) {
    switch (act) {
      case 'search':
        if (PAGE === 'search') { var q = $('#q'); if (q) { q.focus(); q.select(); } } else go('search.html');
        break;
      case 'review':
        if (PAGE === 'pending') { var ap = $('#apply'); if (ap && ap.getClientRects().length) ap.focus(); } else go('pending.html');
        break;
      case 'back':
        if (PAGE === 'index') notWired(cmd || 'Back');
        else if (window.history.length > 1) window.history.back();
        else go('index.html');
        break;
      case 'insp': if ($('#insp')) toggleInsp(); else notWired(cmd); break;
      case 'status': toggleStatus(); break;
      case 'history': if (hooks.history) hooks.history(); else go('index.html#history'); break;
      case 'tips': if (hooks.tips) hooks.tips(); else go('index.html#tips'); break;
      case 'why': if (hooks.why) hooks.why(true); else go('search.html#why'); break;
      case 'themeToggle': setTheme(shownTheme() === 'dark' ? 'light' : 'dark'); break;
      default:
        if (act && hooks[act]) hooks[act](el); else notWired(cmd || act || 'this command');
    }
  }
  function setTheme(v) { themeChoice = v; saveTheme(v); applyTheme(v); syncTheme(); }
  function syncTheme() {
    var shown = shownTheme(), to = shown === 'dark' ? 'light' : 'dark', b = $('#theme-btn');
    if (b) {
      b.innerHTML = svg(shown === 'dark' ? 'sun' : 'moon');
      b.setAttribute('aria-label', 'Switch to ' + to + ' theme');
      b.setAttribute('data-tip', 'Switch to ' + to + ' theme. View > Theme also offers System.');
    }
    $$('.mi[data-g="theme"]').forEach(function (m) {
      m.setAttribute('aria-checked', String(m.getAttribute('data-v') === themeChoice));
    });
  }
  function setChecks(act, on) {
    $$('.mi[data-act="' + act + '"]').forEach(function (m) { m.setAttribute('aria-checked', String(on)); });
  }
  function toggleInsp() {
    var app = $('#app'), off = app.classList.toggle('no-insp'), b = $('#insp-btn');
    if (b) b.setAttribute('aria-pressed', String(!off));
    setChecks('insp', !off);
    if (off && $('#insp').contains(document.activeElement) && b) b.focus();
  }
  function toggleStatus() {
    var off = $('#app').classList.toggle('no-status');
    setChecks('status', !off);
  }
  function setPending(n) {
    var p = $('#pend-n');
    if (p) p.textContent = String(n);
  }
  function countPending() { setPending(base + Object.keys(staged).length); }

  /* ---------- Keyboard shortcuts (spec 6.8), driven by the menu table ---------- */
  function combo(e) {
    var k = e.key, names = {ArrowLeft: 'Left', ArrowRight: 'Right', ArrowUp: 'Up', ArrowDown: 'Down', Delete: 'Del'};
    if (e.code === 'NumpadMultiply') return 'Num *';
    k = names[k] || (k.length === 1 ? k.toUpperCase() : k);
    return (e.ctrlKey ? 'Ctrl+' : '') + (e.altKey ? 'Alt+' : '') +
      (e.shiftKey && (e.ctrlKey || e.altKey || k.length > 1) ? 'Shift+' : '') + k;
  }
  function wireKeys() {
    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Alt') altArmed = false;
      if (e.defaultPrevented || !menuBar) return;
      if (e.key === 'Alt') { altArmed = !e.repeat; return; }
      if (e.key === 'F10' && !e.shiftKey && !e.ctrlKey && !e.altKey) { e.preventDefault(); toggleBar(); return; }
      if (e.altKey && !e.ctrlKey && !e.shiftKey && e.key.length === 1 && byKey(e.key)) {
        e.preventDefault(); openTopMenu(byKey(e.key), true); return;
      }
      if (menuBar.contains(e.target)) return;
      var c = combo(e), field = /^(INPUT|SELECT|TEXTAREA)$/.test(e.target.tagName);
      if (c === 'Escape') {
        if (PAGE !== 'index' && !e.target.closest('.note-row')) { e.preventDefault(); run('back', 'Back'); }
        return;
      }
      if (field && (!/^(Ctrl|Alt)\+/.test(c) || /^Ctrl\+[ACVXYZ]$/.test(c))) return;
      var mi = SHORTCUTS[c];
      if (mi) { e.preventDefault(); runItem(mi); }
    });
    document.addEventListener('keyup', function (e) {
      if (e.key === 'Alt' && altArmed) { altArmed = false; e.preventDefault(); toggleBar(); }
    });
  }

  /* ---------- Tree (APG tree view): arrows, Home/End, Enter; roving tabindex ---------- */
  function initTree(tree) {
    tree.innerHTML = treeHtml(TREE, 0);
    var first = $('[aria-selected="true"]', tree) || $('[role="treeitem"]', tree);
    first.tabIndex = 0;
    function shown() {
      return $$('[role="treeitem"]', tree).filter(function (li) {
        for (var p = li.parentElement.closest('[role="treeitem"]'); p; p = p.parentElement.closest('[role="treeitem"]')) {
          if (p.getAttribute('aria-expanded') === 'false') return false;
        }
        return true;
      });
    }
    function focusItem(li) {
      var cur = $('[role="treeitem"][tabindex="0"]', tree);
      if (cur && cur !== li) cur.tabIndex = -1;
      li.tabIndex = 0;
      li.focus();
    }
    function flip(li, open) {
      if (li.hasAttribute('aria-expanded')) li.setAttribute('aria-expanded', String(open));
    }
    function openItem(li) {
      if (li.hasAttribute('data-sec')) { flip(li, li.getAttribute('aria-expanded') !== 'true'); return; }
      if (li.getAttribute('aria-selected') === 'true') return;
      if (li.getAttribute('data-path') === 'W32Time') go('index.html');
      else notWired('Open ' + li.getAttribute('data-path'));
    }
    tree.addEventListener('keydown', function (e) {
      var li = e.target.closest('[role="treeitem"]');
      if (!li) return;
      var v = shown(), i = v.indexOf(li), open = li.getAttribute('aria-expanded'), k = e.key;
      if (k === 'ArrowDown') { if (v[i + 1]) focusItem(v[i + 1]); }
      else if (k === 'ArrowUp') { if (v[i - 1]) focusItem(v[i - 1]); }
      else if (k === 'Home') focusItem(v[0]);
      else if (k === 'End') focusItem(v[v.length - 1]);
      else if (k === 'ArrowRight') { if (open === 'false') flip(li, true); else if (open === 'true') focusItem(v[i + 1]); }
      else if (k === 'ArrowLeft') {
        if (open === 'true') flip(li, false);
        else { var p = li.parentElement.closest('[role="treeitem"]'); if (p) focusItem(p); }
      } else if (k === 'Enter' || k === ' ') openItem(li);
      else return;
      e.preventDefault();
    });
    tree.addEventListener('click', function (e) {
      var li = e.target.closest('[role="treeitem"]');
      if (!li) return;
      focusItem(li);
      if (e.target.closest('.tw')) flip(li, li.getAttribute('aria-expanded') !== 'true');
      else openItem(li);
    });
  }

  /* ---------- Value grids: rows rove with the arrows; Enter or click opens or stages ---------- */
  function moveTo(r) {
    var cur = $('.r[tabindex="0"]', r.closest('[role="grid"]'));
    if (cur && cur !== r) cur.tabIndex = -1;
    r.tabIndex = 0;
    r.focus();
  }
  function openRow(r) {
    var a = r.getAttribute('data-act');
    if (a) run(a, r.getAttribute('data-name'), r);
    else if (r.getAttribute('aria-selected') !== 'true') notWired('Open ' + (r.getAttribute('data-name') || 'this row'));
  }
  function initGrid(g) {
    var start = $('.r[aria-selected="true"]', g) || $('.r', g);
    if (start) start.tabIndex = 0;
    g.addEventListener('keydown', function (e) {
      var r = e.target;
      if (!r.classList || !r.classList.contains('r')) return;
      var rs = $$('.r', g).filter(function (x) { return !x.hidden; }), i = rs.indexOf(r), n = null, k = e.key;
      if (k === 'ArrowDown') n = rs[i + 1];
      else if (k === 'ArrowUp') n = rs[i - 1];
      else if (k === 'Home') n = rs[0];
      else if (k === 'End') n = rs[rs.length - 1];
      else if (k === 'Enter' || k === ' ') { e.preventDefault(); openRow(r); return; }
      else return;
      e.preventDefault();
      if (n) moveTo(n);
    });
    g.addEventListener('click', function (e) {
      var r = e.target.closest('.r');
      if (!r || e.target.closest('select, button, a, input')) return;
      moveTo(r);
      openRow(r);
    });
  }

  /* ---------- Tabs (Inspector Notes / History / Details) ---------- */
  function initTabs(list) {
    var tabs = $$('[role="tab"]', list);
    function pick(t) {
      tabs.forEach(function (x) {
        var on = x === t;
        x.setAttribute('aria-selected', String(on));
        x.tabIndex = on ? 0 : -1;
        document.getElementById(x.getAttribute('aria-controls')).hidden = !on;
      });
      t.focus();
    }
    list.addEventListener('click', function (e) { var t = e.target.closest('[role="tab"]'); if (t) pick(t); });
    list.addEventListener('keydown', function (e) {
      var i = tabs.indexOf(e.target), k = e.key, n = null;
      if (i < 0) return;
      if (k === 'ArrowRight') n = tabs[(i + 1) % tabs.length];
      else if (k === 'ArrowLeft') n = tabs[(i - 1 + tabs.length) % tabs.length];
      else if (k === 'Home') n = tabs[0];
      else if (k === 'End') n = tabs[tabs.length - 1];
      if (n) { e.preventDefault(); pick(n); }
    });
    list.pick = pick;
  }

  /* ---------- First-run teaching tips (spec 6.11), replayed from Help ---------- */
  var TIPS = [
    ['.searchbtn', 'Search everything', 'Find keys, values and settings by name, data or meaning. Ctrl+K works from anywhere.'],
    ['#insp', 'The Inspector', 'Explains the selected value: what it does, allowed values, risk and when it takes effect, with sources.'],
    ['.tray', 'Pending changes', 'Edits wait here first. Review them, add a ticket note, then apply them together.'],
    ['#seg-user', 'The admin shield', 'HiveMind runs as a standard user. A shield marks changes that ask for admin rights when you apply.']
  ];
  var teachBack = null;
  function teach(i) {
    var old = $('#teach');
    if (old) old.parentNode.removeChild(old);
    if (i >= TIPS.length) { if (teachBack && teachBack.focus) teachBack.focus(); teachBack = null; return; }
    if (i === 0) teachBack = document.activeElement;
    var t = TIPS[i], target = $(t[0]);
    if (!target || !target.getClientRects().length) { teach(i + 1); return; }
    var d = document.createElement('div');
    d.className = 'teach'; d.id = 'teach';
    d.setAttribute('role', 'dialog'); d.setAttribute('aria-labelledby', 'teach-h'); d.setAttribute('aria-describedby', 'teach-p');
    d.innerHTML = '<p class="muted">Tip ' + (i + 1) + ' of ' + TIPS.length + '</p><h2 id="teach-h">' + t[1] + '</h2><p id="teach-p">' +
      t[2] + '</p><div class="btns"><button type="button" class="btn btn-sm" data-t="end">Close</button>' +
      '<button type="button" class="btn btn-sm btn-primary" data-t="next">' + (i + 1 < TIPS.length ? 'Next' : 'Done') +
      '</button></div>';
    document.body.appendChild(d);
    var r = target.getBoundingClientRect(), w = d.offsetWidth, h = d.offsetHeight, x, y;
    if (r.height > 300) { x = r.left - w - 12; y = r.top + 24; }
    else { x = Math.min(Math.max(8, r.left), window.innerWidth - w - 8); y = r.bottom + 8; if (y + h > window.innerHeight - 8) y = r.top - h - 8; }
    d.style.transform = 'translate(' + Math.round(Math.max(8, x)) + 'px,' + Math.round(Math.max(8, y)) + 'px)';
    d.addEventListener('click', function (e) {
      var b = e.target.closest('[data-t]');
      if (b) teach(b.getAttribute('data-t') === 'next' ? i + 1 : TIPS.length);
    });
    d.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') { e.stopPropagation(); e.preventDefault(); teach(TIPS.length); }
    });
    $('[data-t="next"]', d).focus();
  }

  /* ---------- Buttons anywhere outside the menu bar: data-act runs a command, data-a is "not wired up" ---------- */
  function wireClicks() {
    document.addEventListener('click', function (e) {
      var el = e.target.closest('[data-act], [data-a]');
      if (!el || (menuBar && menuBar.contains(el)) || el.classList.contains('r')) return;
      if (el.getAttribute('aria-disabled') === 'true') return;
      var act = el.getAttribute('data-act');
      if (act) run(act, el.getAttribute('data-cmd') || el.getAttribute('aria-label') || el.textContent.trim(), el);
      else notWired(el.getAttribute('data-a'));
    });
  }

  /* ---------- index.html: W32Time, the Inspector, staging and undo ---------- */
  function initIndex() {
    var NAMES = {2: 'Automatic', 3: 'Manual', 4: 'Disabled'}, CUR = '3', undo = [];
    function stageStart(v, quiet) {
      var on = v !== CUR, row = $('#row-start'), sel = $('#start-sel');
      $$('#insp .v[data-v]').forEach(function (b) {
        var mine = on && b.getAttribute('data-v') === v, va = $('.va', b);
        b.classList.toggle('is-staged', mine);
        if (va) va.textContent = mine ? 'Staged' : 'Stage';
      });
      if (sel) sel.value = v;
      row.classList.toggle('staged', on);
      $('.stg', row).textContent = on ? 'Staged: ' + v : '';
      if (on) staged.start = v; else delete staged.start;
      countPending();
      if (!quiet) {
        say(on ? 'Staged Start = ' + v + ' (' + NAMES[v] + '). Review with Ctrl+Shift+Enter.'
          : 'Start is back to 3 (Manual). Nothing is staged for it.');
      }
    }
    function userStart(v, quiet) {
      var prev = staged.start || CUR;
      if (prev === v) return;
      undo.push(['Start = ' + v, function () { stageStart(prev, true); }]);
      stageStart(v, quiet);
    }
    function stageGhost(on) {
      $('#ghost').classList.toggle('staged', on);
      if (on) staged.ghost = '1'; else delete staged.ghost;
      countPending();
    }
    function showHistory() {
      if ($('#app').classList.contains('no-insp')) toggleInsp();
      var list = $('#insp [role="tablist"]');
      if (list && list.pick) list.pick($('#t-hist'));
    }
    hooks.stage = function (el) { userStart(el.getAttribute('data-v')); };
    hooks.ghost = function () {
      var on = !staged.ghost;
      undo.push([on ? 'DelayedAutostart = 1' : 'unstage DelayedAutostart', function () { stageGhost(!on); }]);
      stageGhost(on);
      say(on ? 'Staged DelayedAutostart = 1 (delayed start). Review with Ctrl+Shift+Enter.'
        : 'DelayedAutostart is no longer staged.');
    };
    hooks.revert = function () {
      userStart('2', true);
      say('Staged a revert of CHG-1038: Start 3 \u2192 2 (Automatic). Review with Ctrl+Shift+Enter.');
    };
    hooks.undo = function () {
      var u = undo.pop();
      if (!u) { say('Nothing staged here to undo.'); return; }
      u[1]();
      say('Undid the staged edit: ' + u[0] + '.');
    };
    hooks.history = showHistory;
    hooks.tips = function () { teach(0); };
    var sel = $('#start-sel');
    if (sel) sel.addEventListener('change', function () { userStart(sel.value); });
    var f = $('#filter');
    if (f) {
      f.addEventListener('input', function () {
        var q = f.value.trim().toLowerCase();
        $$('.centre .r').forEach(function (r) {
          r.hidden = q !== '' && (r.getAttribute('data-name') || '').toLowerCase().indexOf(q) < 0;
        });
      });
    }
    if (location.hash === '#history') showHistory();
    else if (location.hash === '#tips') setTimeout(function () { teach(0); }, 0);
  }

  /* ---------- search.html: streaming results, Stop, and the access-denied explanation ---------- */
  function initSearch() {
    var count = 1284, pct = 63, wait = 0, every = 0, ended = false;
    function fmt(n) { return n.toLocaleString('en-US'); }
    function end(how) {
      clearTimeout(wait); clearInterval(every);
      if (ended) return;
      ended = true;
      var stop = $('#stop');
      stop.setAttribute('aria-disabled', 'true');
      $('#stop-t').textContent = how === 'done' ? 'Done' : 'Stopped';
      $('#scan').textContent = how === 'done' ? 'scan complete' : 'scan stopped';
      say(how === 'done' ? 'Scan complete: ' + fmt(count) + ' found.'
        : 'Scan stopped at ' + fmt(count) + ' found. Results so far stay on screen.');
    }
    function tick() {
      count += 9 + (pct * 7) % 23;
      pct = Math.min(100, pct + 3);
      $('#count').textContent = fmt(count);
      $('#pct').textContent = pct + '%';
      $('#pbar').style.transform = 'scaleX(' + pct / 100 + ')';
      if (pct >= 100) end('done');
    }
    wait = setTimeout(function () { every = setInterval(tick, 700); }, 2500);
    function whyOpen(open) {
      var b = $('#why-btn'), p = $('#why');
      b.setAttribute('aria-expanded', String(open));
      p.hidden = !open;
      return p;
    }
    hooks.stop = function () { end('stopped'); };
    hooks.whyToggle = function (el) { whyOpen(el.getAttribute('aria-expanded') !== 'true'); };
    hooks.why = function (focus) { var p = whyOpen(true); if (focus) p.focus(); };
    hooks.chipX = function (el) {
      var chip = el.closest('.chip'), name = $('.chip-main', chip).textContent.trim();
      tipHide();
      chip.parentNode.removeChild(chip);
      $('#q').focus();
      say('Removed filter ' + name + '. The mockup keeps the same results.');
    };
    hooks.dismissInfo = function () { $('.infobar').hidden = true; whyOpen(false); $('#q').focus(); };
    hooks.ghost = function (el) {
      var on = !staged.ghost, name = el.getAttribute('data-name');
      if (on) staged.ghost = '1'; else delete staged.ghost;
      el.classList.toggle('staged', on);
      countPending();
      say(on ? 'Staged ' + name + ' = 1. Review with Ctrl+Shift+Enter.' : name + ' is no longer staged.');
    };
    if (location.hash === '#why') hooks.why(false);
  }

  /* ---------- pending.html: apply as one changeset, with undo and drop admin rights ---------- */
  function elevated(on) {
    var s = $('#seg-user');
    if (s) {
      s.innerHTML = svg(on ? 'shield' : 'user') + '<span>' + (on ? 'Elevated session' : 'Standard user') + '</span>';
      s.setAttribute('data-tip', on
        ? 'Admin rights are active for 5 minutes, then drop by themselves. Tools > Drop admin rights ends them now.'
        : 'HiveMind runs without admin rights. Changes that need them ask when you apply.');
    }
    $$('.mi[data-act="drop"]').forEach(function (m) {
      if (on) m.removeAttribute('aria-disabled'); else m.setAttribute('aria-disabled', 'true');
    });
  }
  function initPending() {
    function show(applied) {
      $('#rv-body').hidden = applied;
      $('#rv-foot').hidden = applied;
      $('#done').hidden = !applied;
      $('#rv-h').textContent = 'Pending changes (' + (applied ? 0 : 3) + ')';
      setPending(applied ? 0 : 3);
    }
    hooks.apply = function () {
      tipHide();
      show(true);
      elevated(true);
      $('#done').focus();
      toast(svg('check') + '<span>Applied 3 changes &middot; </span><button type="button" class="btn-link"' +
        ' data-act="undoApply">Undo</button>', 8000);
    };
    hooks.undoApply = function (el) {
      var t = el && el.closest('.toast');
      if (t) t.parentNode.removeChild(t);
      show(false);
      $('#apply').focus();
      say('Reverted changeset CHG-1042. Its 3 changes are pending again.');
    };
    hooks.drop = function () {
      elevated(false);
      say('Admin rights dropped. HiveMind is a standard user again.');
    };
    hooks.disc = function (el) {
      var open = el.getAttribute('aria-expanded') !== 'true';
      el.setAttribute('aria-expanded', String(open));
      document.getElementById(el.getAttribute('aria-controls')).hidden = !open;
    };
  }

  /* ---------- Start-up ---------- */
  function init() {
    PAGE = document.body.getAttribute('data-page') || 'index';
    base = PAGE === 'pending' ? 3 : 2;
    buildSprite();
    var el = $('#titlebar');
    if (el) titlebar(el);
    menuBar = $('#menubar');
    if (menuBar) buildMenubar(menuBar);
    el = $('#addr');
    if (el) addressBar(el);
    el = $('#status');
    if (el) statusBar(el);
    el = $('#tree');
    if (el) initTree(el);
    placeIcons();
    toastBox = document.createElement('div');
    toastBox.className = 'toasts';
    toastBox.id = 'toasts';
    toastBox.setAttribute('role', 'status');
    document.body.appendChild(toastBox);
    tip = document.createElement('div');
    tip.className = 'tip';
    tip.id = 'tip';
    tip.setAttribute('role', 'tooltip');
    tip.hidden = true;
    document.body.appendChild(tip);
    $$('[role="grid"]').forEach(initGrid);
    $$('[role="tablist"]').forEach(initTabs);
    syncTheme();
    if (darkQuery && darkQuery.addEventListener) darkQuery.addEventListener('change', syncTheme);
    if (PAGE === 'index') initIndex();
    else if (PAGE === 'search') initSearch();
    else if (PAGE === 'pending') initPending();
    if (menuBar) wireMenubar();
    wireTips();
    wireKeys();
    wireClicks();
    document.addEventListener('mousedown', function () { altArmed = false; }, true);
  }
  document.addEventListener('DOMContentLoaded', init);
})();
