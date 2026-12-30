// what every page shares: pieces of HTML, wording and files
(() => {
  const R = window.RabbidLab;
  const { esc, svg, toast, closeX, saved, save } = R;

  // more computers than this, and how many has to be typed
  const BRAKE = 10;

  function pictureHead(picture, title, sub) {
    return `
      <div class="dw-head">
        ${picture}
        <div class="dw-name">
          <h2 id="dw-title">${esc(title)}</h2>
          <p>${esc(sub)}</p>
        </div>
        ${closeX}
      </div>`;
  }

  const head = (icon, title, sub) => pictureHead(`<span class="pic dw-pic">${svg(icon)}</span>`, title, sub);

  // title, body and right are html
  function section(title, body, right = '') {
    return `
      <section class="dw-sec">
        <div class="dw-sec-head">
          <h3>${title}</h3>
          ${right}
        </div>
        ${body}
      </section>`;
  }

  // the values of strip, facts and fact are html
  function strip(pairs) {
    const parts = pairs.map(([label, value]) => `
      <div>
        <span class="l">${esc(label)}</span>
        <span class="v">${value}</span>
      </div>`);
    return `<div class="dw-strip">${parts.join('')}</div>`;
  }

  function facts(rows, className = '') {
    const lines = rows.filter(Boolean).map(([label, value]) => `
      <li>
        <b>${esc(label)}</b>
        <span>${value}</span>
      </li>`);
    return `<ul class="does ${className}">${lines.join('')}</ul>`;
  }

  function fact(label, value, isWide = false) {
    return `
      <div class="dw-fact${isWide ? ' wide' : ''}">
        <span class="l">${esc(label)}</span>
        <span class="v">${value || muted('Not set')}</span>
      </div>`;
  }

  function modified(changed, by) {
    return section('Modified', facts([
      ['When', esc(R.when(changed))],
      by && ['By', esc(personName(by))],
    ]));
  }

  function qa(attributes, icon, label) {
    return `
      <button type="button" class="dw-qa" ${attributes}>
        ${svg(icon)}
        <span>${esc(label)}</span>
      </button>`;
  }

  function qaLink(attributes, icon, label) {
    return `
      <a class="dw-qa" ${attributes}>
        ${svg(icon)}
        <span>${esc(label)}</span>
      </a>`;
  }

  // canOpen puts the arrow at the end, right is html before it
  function panelRow({ icon, name, about, className = '', attributes = '', right = '', canOpen = false }) {
    return `
      <div class="mrow ${canOpen ? 'acc-row' : ''} ${className}" ${attributes}>
        <span class="pic small">${svg(icon)}</span>
        <div class="two">
          <b>${esc(name)}</b>
          ${about === undefined ? '' : `<small>${esc(about)}</small>`}
        </div>
        ${right}
        ${canOpen ? svg('right', 'acc-go') : ''}
      </div>`;
  }

  const none = (text) => `<p class="muted dw-empty">${esc(text)}</p>`;

  const badge = (text, tone) => `<span class="ubadge ${tone}">${esc(text)}</span>`;
  const chip = (text, className = '', icon = '') => `<span class="uchip ${className}">${icon ? svg(icon) : ''}${esc(text)}</span>`;
  const muted = (text) => `<span class="muted">${esc(text)}</span>`;
  const ell = (text, className = '') => `<span class="ell ${className}">${esc(text)}</span>`;

  // a number at the top of a page, null while it's being read
  function stat(number, label) {
    return `
      <div>
        <b>${number === null ? '<i class="sk sk-num"></i>' : number}</b>
        <span>${esc(label)}</span>
      </div>`;
  }

  // the grey at the end is left to roles
  const COLOURS = R.palette.slice(0, 9);

  // the letter and the colour of a tile without a picture
  const letter = (name) => esc((String(name).match(/[A-Za-z0-9]/) || ['?'])[0].toUpperCase());

  function colour(name) {
    const sum = [...String(name)].reduce((total, character) => (total * 31 + character.charCodeAt(0)) >>> 0, 7);
    return COLOURS[sum % COLOURS.length];
  }

  const pictureCell = (picture, name, note = '') => `<div class="who">${picture}<b class="ell">${esc(name)}</b>${note}</div>`;
  const nameCell = (icon, name, note) => pictureCell(`<span class="pic">${svg(icon)}</span>`, name, note);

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

  // "New group…" goes on top of a list, with a line under it
  function newChoice(value, label) {
    return `<option class="adds" value="${esc(value)}">${esc(label)}</option><hr>`;
  }

  // ["13:30", "1:30 PM"] for every half hour of the day
  const halfHours = Array.from({ length: 48 }, (_, index) => {
    const time = new Date(2000, 0, 1, 0, index * 30);
    const value = `${String(time.getHours()).padStart(2, '0')}:${String(time.getMinutes()).padStart(2, '0')}`;
    return [value, R.clock(time)];
  });

  // the pressed one in a row of buttons, by its data- value
  function press(row, name, value) {
    for (const button of row.querySelectorAll(`[data-${name}]`)) {
      button.setAttribute('aria-pressed', String(button.dataset[name] === String(value)));
    }
  }

  const software = {
    categories: ['Browsers', 'Developer tools', 'Admin tools', 'Utilities', 'Office', 'Media', 'Runtimes', 'Other'],
    types: {
      winget: 'winget package',
      msi: 'Windows Installer (MSI)',
      exe: 'Executable (EXE)',
      script: 'PowerShell script',
    },
    shortTypes: { winget: 'winget', msi: 'MSI', exe: 'EXE', script: 'Script' },
    restarts: {
      required: 'Restart only if the installer requires it',
      never: 'Never restart',
      always: 'Always restart after install',
    },
    detections: {
      product: 'MSI product code',
      file: 'File',
      registry: 'Registry key',
      script: 'Detection script',
    },
    icon: (type) => ({ script: 'code', winget: 'download' }[type] || 'box'),
    version: (item) => item.version || (item.type === 'winget' ? 'Latest' : ''),
  };

  const count = (number, one, many = `${one}s`) => `${number.toLocaleString()} ${number === 1 ? one : many}`;
  const many = (number, one = 'computer') => count(number, one);
  const manyOrNone = (number) => (number ? many(number) : 'None');
  const names = (computers) => (computers.length <= 4 ? computers.map((one) => one.computer).join(', ') : many(computers.length));

  function listed(words, word = 'and') {
    if (words.length < 2) {
      return words.join('');
    }
    return `${words.slice(0, -1).join(', ')} ${word} ${words.at(-1)}`;
  }

  // "PC01, PC02, PC03 and 12 more" for more than most of them
  function shortList(words, most, shown = most) {
    if (words.length <= most) {
      return listed(words);
    }
    return `${words.slice(0, shown).join(', ')} and ${words.length - shown} more`;
  }

  const lowerFirst = (text) => text.charAt(0).toLowerCase() + text.slice(1);
  const upperFirst = (text) => text.charAt(0).toUpperCase() + text.slice(1);
  const sameText = (one, other) => String(one).toLowerCase() === String(other).toLowerCase();

  // sign-in names are kept as they were typed: anthony is shown as Anthony, sam.reed as Sam.Reed. PersonName.cs does the same
  function personName(name) {
    const full = name || '';
    const account = full.split('\\').at(-1);
    if (account.includes('@') || account !== account.toLowerCase()) {
      return full;
    }
    const shown = account.replace(/(?<=^|[ ._-])\p{Ll}/gu, (letter) => letter.toUpperCase());
    return full.slice(0, full.length - account.length) + shown;
  }

  // "Name (copy)", then "Name (copy 2)" when that one is taken
  function copyName(name, others) {
    const isTaken = (text) => others.some((other) => sameText(other.name, text));
    let copy = `${name} (copy)`;
    for (let number = 2; isTaken(copy); number += 1) {
      copy = `${name} (copy ${number})`;
    }
    return copy.slice(0, 80);
  }

  const mins = (minutes) => (minutes === 60 ? '1 hour' : count(minutes, 'minute'));

  function duration(seconds) {
    if (seconds < 60) {
      return `${Math.round(seconds * 10) / 10} s`;
    }
    return `${Math.floor(seconds / 60)} min ${Math.round(seconds % 60)} s`;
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

  const MOST_RECENT = 12;

  // what this person opened last, the newest first
  function recent(kind) {
    const key = () => `rabbidlab.recent.${kind}.${R.me()?.username || ''}`;
    const list = () => saved(key()) || [];

    function add(item) {
      // a preview is somebody else's screen
      if (R.me()?.preview) {
        return;
      }
      const others = list().filter((other) => other.id !== item.id);
      save(key(), [{ ...item, at: new Date().toISOString() }, ...others].slice(0, MOST_RECENT));
    }

    return { list, add };
  }

  // a page says what it has for Overview, home-pages.js draws it
  const pageParts = {};
  function homePart(id, part) {
    pageParts[id] = part;
  }

  function oops(error) {
    if (!error.cancelled) {
      toast('The operation failed.', error.message, { tone: 'warn' });
    }
  }

  // is this client too old for something that came with a later version
  function below(version, than) {
    const wanted = than.split('.').map(Number);
    const parts = (version || '0').split('.').map(Number);
    for (let index = 0; index < 3; index += 1) {
      const part = parts[index] || 0;
      if (part !== wanted[index]) {
        return part < wanted[index];
      }
    }
    return false;
  }

  // the Off and On box is one tick box drawn as two buttons, a click on the half that's already pressed changes nothing
  let pressed = null;

  document.addEventListener('pointerdown', (event) => {
    const box = event.target.closest?.('input.switch');
    if (!box) {
      pressed = null;
      return;
    }
    const middle = box.getBoundingClientRect().left + box.offsetWidth / 2;
    pressed = { box, isOnHalf: event.clientX >= middle };
  }, true);

  document.addEventListener('click', (event) => {
    if (pressed?.box !== event.target) {
      return;
    }
    // the click has flipped it already, stopping it here puts it back
    if (pressed.isOnHalf !== event.target.checked) {
      event.preventDefault();
      event.stopPropagation();
    }
    pressed = null;
  }, true);

  Object.assign(R, {
    BRAKE,
    head,
    pictureHead,
    section,
    strip,
    facts,
    fact,
    modified,
    qa,
    qaLink,
    panelRow,
    none,
    badge,
    chip,
    muted,
    ell,
    stat,
    letter,
    colour,
    pictureCell,
    nameCell,
    settingRow,
    formPart,
    options,
    newChoice,
    halfHours,
    press,
    software,
    count,
    many,
    manyOrNone,
    names,
    listed,
    shortList,
    lowerFirst,
    upperFirst,
    personName,
    sameText,
    copyName,
    mins,
    duration,
    saveFile,
    saveCsv,
    recent,
    pageParts,
    homePart,
    oops,
    below,
  });
})();
