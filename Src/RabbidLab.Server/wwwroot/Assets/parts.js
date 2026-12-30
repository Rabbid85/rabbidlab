// Small parts and wording every page shares. One copy, here, on RabbidLab next to what console.js provides (dates are there, with when). Pages use these and never keep their own.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, toast, closeX } = R;
  const COLOURS = R.palette.slice(0, 9); // the grey at the end is left to roles

  // Side panel parts: head (picture, name, subtitle), a section with heading, a strip of label/value pairs, a facts list, a quick action, and the empty-list line.
  const pictureHead = (picture, title, sub) => `<div class="dw-head">${picture}<div class="dw-name"><h2 id="dw-title">${esc(title)}</h2><p>${esc(sub)}</p></div>${closeX}</div>`;
  const head = (icon, title, sub) => pictureHead(`<span class="pic dw-pic">${svg(icon)}</span>`, title, sub);
  const section = (title, body, right = '') => `<section class="dw-sec"><div class="dw-sec-head"><h3>${title}</h3>${right}</div>${body}</section>`;
  const strip = (pairs) => `<div class="dw-strip">${pairs.map(([l, v]) => `<div><span class="l">${esc(l)}</span><span class="v">${v}</span></div>`).join('')}</div>`;
  const facts = (rows, wide = '') => `<ul class="does ${wide}">${rows.filter(Boolean).map(([k, v]) => `<li><b>${esc(k)}</b><span>${v}</span></li>`).join('')}</ul>`;
  const qa = (attr, icon, label) => `<button type="button" class="dw-qa" ${attr}>${svg(icon)}<span>${esc(label)}</span></button>`;
  const none = (text) => `<p class="muted dw-empty">${esc(text)}</p>`;

  // Marks: a badge in a tone, a chip, quiet text, a number and its label at the top of a page, a tile's letter and colour.
  const badge = (text, tone) => `<span class="ubadge ${tone}">${esc(text)}</span>`;
  const chip = (text, cls = '', icon = '') => `<span class="uchip ${cls}">${icon ? svg(icon) : ''}${esc(text)}</span>`;
  const muted = (text) => `<span class="muted">${esc(text)}</span>`;
  const stat = (num, label) => `<div><b>${num === null ? '<i class="sk sk-num"></i>' : num}</b><span>${esc(label)}</span></div>`;
  const letter = (name) => esc((String(name).match(/[A-Za-z0-9]/) || ['?'])[0].toUpperCase());
  const colour = (name) => COLOURS[[...String(name)].reduce((n, c) => (n * 31 + c.charCodeAt(0)) >>> 0, 7) % COLOURS.length];

  const ell = (text, cls = '') => `<span class="ell ${cls}">${esc(text)}</span>`;

  function nameCell(icon, name, note = '') {
    return `<div class="who"><span class="pic">${svg(icon)}</span><b class="ell">${esc(name)}</b>${note}</div>`;
  }

  function modified(changed, by) {
    return section('Modified', facts([
      ['When', esc(R.when(changed))],
      by && ['By', esc(by)],
    ]));
  }

  function settingRow(name, about, control) {
    return `
      <div class="ds-row">
        <div class="ds-l">
          <b>${name}</b>
          <span>${about}</span>
        </div>
        <div class="ds-r">${control}</div>
      </div>`;
  }

  function formPart(number, title, body, about = '', right = '') {
    return `
      <section class="jb-part">
        <div class="jb-ph">
          <h3>${number ? `<i>${number}</i>` : ''}${title}</h3>
          ${right}
        </div>
        ${about ? `<p class="jb-about">${about}</p>` : ''}
        ${body}
      </section>`;
  }

  function options(choices, selected) {
    return choices.map(([value, label]) => `
      <option value="${esc(value)}"${String(value) === String(selected) ? ' selected' : ''}>${esc(label)}</option>`).join('');
  }

  // ["13:30", "1:30 PM"] for every half hour of the day
  const halfHours = Array.from({ length: 48 }, (_, index) => {
    const time = new Date(2000, 0, 1, 0, index * 30);
    const value = `${String(time.getHours()).padStart(2, '0')}:${String(time.getMinutes()).padStart(2, '0')}`;
    return [value, R.clock(time)];
  });

  // "New group…" goes on top of a list, with a line under it
  function newChoice(value, label) {
    return `<option class="adds" value="${esc(value)}">${esc(label)}</option><hr>`;
  }

  const software = {
    categories: ['Browsers', 'Developer tools', 'Admin tools', 'Utilities', 'Office', 'Media', 'Runtimes', 'Other'],
    types: { winget: 'winget package', msi: 'Windows Installer (MSI)', exe: 'Executable (EXE)', script: 'PowerShell script' },
    shortTypes: { winget: 'winget', msi: 'MSI', exe: 'EXE', script: 'Script' },
    restarts: { required: 'Restart only if the installer requires it', never: 'Never restart', always: 'Always restart after install' },
    detections: { product: 'MSI product code', file: 'File', registry: 'Registry key', script: 'Detection script' },
    icon: (type) => ({ script: 'code', winget: 'download' }[type] || 'box'),
    version: (item) => item.version || (item.type === 'winget' ? 'Latest' : ''),
  };

  // Wording helpers: a number with its noun, computers counted and named, a list in words, minutes, and case-insensitive text comparison.
  const count = (n, one, many = `${one}s`) => `${n.toLocaleString()} ${n === 1 ? one : many}`;
  const many = (n, one = 'computer') => `${n.toLocaleString()} ${one}${n === 1 ? '' : 's'}`;
  const manyOrNone = (n) => (n ? many(n) : 'None');
  const names = (list) => (list.length <= 4 ? list.map((c) => c.computer).join(', ') : many(list.length));
  const listed = (xs, word = 'and') => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} ${word} ${xs[xs.length - 1]}`);
  const mins = (m) => (m === 60 ? '1 hour' : m === 1 ? '1 minute' : `${m} minutes`);
  // -1 is yesterday, 0 today, 1 tomorrow
  const midnight = (date) => new Date(date).setHours(0, 0, 0, 0);
  const daysFromToday = (date) => Math.round((midnight(date) - midnight(Date.now())) / 86400000);
  // Today, Yesterday or Nov 3
  function dayWord(iso) {
    const date = new Date(iso);
    const isThisYear = date.getFullYear() === new Date().getFullYear();
    const written = { month: 'short', day: 'numeric', year: isThisYear ? undefined : 'numeric' };
    return { 0: 'Today', '-1': 'Yesterday' }[daysFromToday(date)] || date.toLocaleDateString([], written);
  }

  const dayAndTime = (iso) => `${dayWord(iso)} ${R.clock(iso)}`;
  const lowerFirst = (text) => text.charAt(0).toLowerCase() + text.slice(1);
  const upperFirst = (text) => text.charAt(0).toUpperCase() + text.slice(1);
  const sameText = (a, b) => String(a).toLowerCase() === String(b).toLowerCase();

  // "Name (copy)", then "Name (copy 2)" when that one is taken
  function copyName(name, others) {
    const isTaken = (text) => others.some((other) => sameText(other.name, text));
    let copy = `${name} (copy)`;
    for (let number = 2; isTaken(copy); number += 1) {
      copy = `${name} (copy ${number})`;
    }
    return copy.slice(0, 80);
  }

  function duration(seconds) {
    if (seconds < 60) {
      return `${Math.round(seconds * 10) / 10} s`;
    }
    return `${Math.floor(seconds / 60)} min ${Math.round(seconds % 60)} s`;
  }

  // the pressed one in a row of buttons, by its data- value
  function press(row, name, value) {
    for (const button of row.querySelectorAll(`[data-${name}]`)) {
      button.setAttribute('aria-pressed', String(button.dataset[name] === String(value)));
    }
  }

  // browsers have no clipboard over plain http, the old way still works there
  function copyOldWay(text) {
    const box = document.createElement('textarea');
    box.value = text;
    // nothing behind an open window can be selected
    const windows = document.querySelectorAll('dialog:modal');
    (windows[windows.length - 1] || document.body).append(box);
    box.select();
    const isCopied = document.execCommand('copy');
    box.remove();
    return isCopied;
  }

  async function copyText(text, what) {
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      if (!copyOldWay(text)) {
        toast('Could not copy to the clipboard.', 'Select the text and press Ctrl+C.', { tone: 'warn' });
        return;
      }
    }
    toast(`Copied ${what}.`);
  }

  function saveFile(name, parts, type = 'application/octet-stream') {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob(parts, { type }));
    link.download = name;
    link.click();
    // the browser is still reading it
    setTimeout(() => URL.revokeObjectURL(link.href), 60000);
  }

  function csvCell(value) {
    // excel runs anything that starts like a formula, the quote stops it
    const text = String(value ?? '').replace(/^[=+\-@\t\r]/, "'$&");
    return /[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
  }

  // the first line is the headings
  function saveCsv(name, lines) {
    const text = lines.map((line) => line.map(csvCell).join(',')).join('\r\n');
    // without the mark at the start excel gets the accents wrong
    saveFile(`${name}.csv`, [`\uFEFF${text}`], 'text/csv');
  }

  // Whether a client's version is older than one that can do something.
  const below = (version, than) => {
    const [a, b] = [version || '0', than].map((v) => v.split('.').map(Number));
    for (let i = 0; i < 3; i++) if ((a[i] || 0) !== b[i]) return (a[i] || 0) < b[i];
    return false;
  };
  const BRAKE = 10; // more computers than this, and how many has to be typed

  // What this browser keeps: a plain value, or anything as JSON (nothing takes it away). Never an error.
  const stored = (key) => { try { return localStorage.getItem(key); } catch { return null; } };
  const store = (key, value) => { try { localStorage.setItem(key, value); } catch { /* private window, gone when it closes */ } };
  const saved = (k) => { try { return JSON.parse(localStorage.getItem(k) || 'null'); } catch { return null; } };
  const save = (k, v) => { try { if (v == null) localStorage.removeItem(k); else localStorage.setItem(k, JSON.stringify(v)); } catch { /* not kept, then */ } };

  // What this person opened last in this browser, the newest first: { id, name, ... }, with when. Nothing is kept during a preview.
  const recent = (kind) => {
    const key = () => `rabbidlab.recent.${kind}.${R.me()?.username || ''}`;
    const list = () => saved(key()) || [];
    return { list, add: (x) => { if (!R.me()?.preview) save(key(), [{ ...x, at: new Date().toISOString() }, ...list().filter((y) => y.id !== x.id)].slice(0, 12)); } };
  };
  // A page's part on Overview. The page says what it has, and home-pages.js draws it.
  const pageParts = {};
  const homePart = (id, p) => { pageParts[id] = p; };

  // A change that failed says so, unless it was only cancelled.
  const oops = (e) => { if (!e.cancelled) toast('The operation failed.', e.message, { tone: 'warn' }); };

  // The Off and On box (input.switch, console.css) is one checkbox drawn as two buttons: a click on the half already pressed changes nothing.
  let pressedHalf = null; // [the box, whether the press was on its On half]
  document.addEventListener('pointerdown', (e) => {
    const box = e.target.closest?.('input.switch');
    pressedHalf = box ? [box, e.clientX >= box.getBoundingClientRect().left + box.offsetWidth / 2] : null;
  }, true);
  document.addEventListener('click', (e) => {
    if (!pressedHalf || pressedHalf[0] !== e.target) return;
    if (pressedHalf[1] !== e.target.checked) { e.preventDefault(); e.stopPropagation(); } // the click has already flipped it; this puts it back
    pressedHalf = null;
  }, true);

  Object.assign(R, { head, pictureHead, section, strip, facts, qa, none, badge, chip, muted, stat, letter, colour, count, many, names, listed, mins, daysFromToday, dayWord, dayAndTime, lowerFirst, upperFirst, sameText, below, BRAKE, stored, store, saved, save, recent, pageParts, homePart, oops, ell, settingRow, formPart, options, newChoice, halfHours, software, nameCell, modified, manyOrNone, copyName, duration, press, copyText, saveFile, saveCsv });
})();
