// The Add a link window: the form, the preview with the icon choices, and who sees it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, has, letter, colour } = R;
  const L = R.links;
  const F = L.form;
  const B = L.bulk;

  const dialog = $('link-dialog');

  // --- the preview ---
  const ICON_WORDS = { site: 'From the site', letter: 'First letter', upload: 'Uploaded image', none: 'None' };

  function iconButtons(name) {
    const picture = (icon) => `<span class="ld-face"><img src="${esc(icon)}" alt=""></span>`;
    const symbol = (icon) => `<span class="ld-face up">${svg(icon)}</span>`;
    const kind = F.iconKind();
    const choices = [
      ['site', F.siteIcon ? 'Site icon' : 'Get the site icon', F.siteIcon ? picture(F.siteIcon) : symbol('globe')],
      ['letter', 'First letter', `<span class="ld-face letter" data-color="${colour(name)}">${letter(name)}</span>`],
      ['upload', 'Upload an image', kind === 'upload' ? picture(F.icon) : symbol('upload')],
      ['none', 'No icon', '<span class="ld-face none"></span>'],
    ];
    const buttons = choices.map(([key, label, face]) => `
      <button type="button" data-icon="${key}" aria-pressed="${key === kind}" data-tip="${label}" aria-label="${label}">${face}</button>`);
    return `<div class="ld-strip">${buttons.join('')}<span>Icon: ${ICON_WORDS[kind]}</span></div>`;
  }

  function drawPreview() {
    const url = $('ln-url').value.trim();
    const host = url ? L.typedHost(url) : '';
    const typed = $('ln-name').value.trim() || host;
    const name = typed || 'Name';
    const about = $('ln-about').value.trim() || (typed ? '' : 'Description');
    const face = F.iconKind() === 'none' ? '<span class="ld-slot"></span>' : L.face({ name, icon: F.icon }, 'lic');
    $('ln-preview').innerHTML = `
      <div class="ltiles">
        <div class="ltile${typed ? '' : ' ld-ghost'}">
          <div class="lgo">
            ${face}
            <span class="lt">
              <b>${esc(name)}</b>
              <span>${esc(about)}</span>
              <code>${esc(url ? L.addressAndHost(F.ip, host) : 'address')}</code>
            </span>
          </div>
        </div>
      </div>
      ${iconButtons(name)}`;
    R.paint($('ln-preview'));
  }

  // under the address
  function showFound(isOk, text) {
    const line = $('ln-looking');
    const again = $('ln-url').value.trim() ? '<button type="button" class="link" data-again>Refresh</button>' : '';
    line.hidden = !text;
    line.classList.toggle('warn', !isOk);
    line.innerHTML = `${svg(isOk ? 'check' : 'alert')}<span>${esc(text)}</span>${again}`;
  }

  // --- who sees it ---
  const WHO_HINTS = {
    all: 'Everyone who can open Links sees it.',
    roles: 'Only people with these roles see it, and people who manage links.',
    me: 'Only you see it, wherever you sign in. The server checks it like any other link, so it shows whether the server can reach it.',
  };

  function drawWho() {
    R.press($('ln-who'), 'who', F.who);
    for (const button of $('ln-who').querySelectorAll('[data-who]')) {
      button.disabled = !F.canShowTo(button.dataset.who);
      button.dataset.tip = F.whyNot(button.dataset.who);
    }
    const roles = L.roles.map(({ id, name, color }) => `
      <label class="role-pick" data-color="${esc(color)}">
        <input type="checkbox" value="${esc(id)}"${F.roles.has(id) ? ' checked' : ''}>
        <span>${esc(name)}</span>
      </label>`);
    $('ln-roles').hidden = F.who !== 'roles';
    $('ln-roles').innerHTML = roles.join('');
    $('ln-who-hint').textContent = WHO_HINTS[F.who];
    // no alerts on a link only you see
    dialog.classList.toggle('ld-mine', F.who === 'me');
    R.paint($('ln-roles'));
  }

  $('ln-who').addEventListener('click', (e) => {
    const who = e.target.closest('[data-who]')?.dataset.who;
    if (who) {
      F.who = who;
      drawWho();
    }
  });
  $('ln-roles').addEventListener('change', ({ target }) => {
    if (target.checked) {
      F.roles.add(target.value);
    } else {
      F.roles.delete(target.value);
    }
  });

  // --- the group, one box for a single link and one for a list ---
  const groupBox = () => (B.isOn ? 'ln-many-group' : 'ln-group');

  function pickedGroup() {
    const id = groupBox();
    return $(id).value === L.NEW_GROUP ? $(`${id}-new`).value : $(id).value;
  }

  function fillGroups(id, group) {
    const makeNew = has('links.edit') ? R.newChoice(L.NEW_GROUP, 'New group…') : '';
    const choices = [['', L.NO_GROUP], ...L.groups.map((name) => [name, name])];
    $(id).innerHTML = makeNew + R.options(choices, group);
    $(`${id}-new`).value = '';
    $(`${id}-new`).hidden = true;
  }

  for (const id of ['ln-group', 'ln-many-group']) {
    $(id).addEventListener('change', () => {
      const isNew = $(id).value === L.NEW_GROUP;
      $(`${id}-new`).hidden = !isNew;
      if (isNew) {
        $(`${id}-new`).focus();
      }
    });
  }

  // --- the window ---
  function draw() {
    dialog.classList.toggle('many', B.isOn);
    R.press($('ln-mode'), 'mode', B.isOn ? 'many' : 'one');
    $('ln-dlead').textContent = B.isOn
      ? 'Paste the addresses, one per line or separated by commas. Each site is checked, then you select the ones to add.'
      : 'Paste the address. The name, icon and description are filled in from the site.';
    $('ln-save').textContent = B.isOn ? B.buttonText() : 'Add link';
    if (B.isOn) {
      B.draw();
    } else {
      drawPreview();
    }
  }

  const WINDOW = {
    url: 'ln-url',
    name: 'ln-name',
    about: 'ln-about',
    file: 'ln-icon-file',
    save: 'ln-save',
    problem: 'ln-dproblem',
    area: () => dialog.querySelector(B.isOn ? '.ld-list' : '.ld-grid'),
    draw,
    found: showFound,
    group: pickedGroup,
  };

  function setBulk(isOn) {
    B.isOn = isOn;
    say('ln-dproblem', '');
    draw();
    $(isOn ? 'ln-many' : 'ln-url').focus();
  }

  // the group they're looking at, when it's just one
  function filteredGroup() {
    const picked = L.filterBar.picked('group');
    return picked.length === 1 && picked[0] !== L.NO_GROUP ? picked[0] : '';
  }

  L.add = (group = filteredGroup()) => {
    for (const id of ['ln-url', 'ln-name', 'ln-about', 'ln-many']) {
      $(id).value = '';
    }
    B.isOn = false;
    B.clear();
    F.begin(WINDOW, null);
    fillGroups('ln-group', group);
    fillGroups('ln-many-group', group);
    drawWho();
    showFound(true, '');
    say('ln-dproblem', '');
    draw();
    R.watchLink.open();
    dialog.showModal();
    $('ln-url').focus();
  };

  async function save() {
    R.doing($('ln-save'), 'Saving');
    try {
      await F.save();
      dialog.close();
      L.refresh();
    } catch (err) {
      say('ln-dproblem', err.message);
    }
    R.doing($('ln-save'));
  }

  // --- clicks ---
  for (const id of ['ln-add', 'ln-new', 'ln-add-first']) {
    $(id).addEventListener('click', () => L.add());
  }
  $('ln-add-more').addEventListener('click', () => openMore($('ln-add-pair')));
  $('ln-new-more').addEventListener('click', () => openMore($('ln-new')));

  function openMore(button) {
    const does = {
      one: () => L.add(),
      many: () => {
        L.add();
        setBulk(true);
      },
      cat: R.portals.add,
    };
    R.actions.open(button, {
      items: [
        { act: 'one', label: 'Add a link' },
        { act: 'many', label: 'Bulk add' },
        '-',
        { act: 'cat', label: 'Add from the catalogue' },
      ],
      pick: (act) => does[act](),
    });
  }

  $('ln-mode').addEventListener('click', (e) => {
    const mode = e.target.closest('[data-mode]')?.dataset.mode;
    if (mode) {
      setBulk(mode === 'many');
    }
  });

  for (const id of ['ln-url', 'ln-name', 'ln-about']) {
    $(id).addEventListener('input', drawPreview);
  }
  $('ln-url').addEventListener('change', () => F.readSite(false));
  $('ln-url').addEventListener('paste', (e) => {
    const text = e.clipboardData.getData('text');
    const addresses = B.addressesIn(text);
    const isList = addresses.length > 1 && (/[\r\n]/.test(text.trim()) || addresses.every((part) => /[.:]/.test(part)));
    if (!isList || $('ln-url').value.trim()) {
      // it isn't in the box yet
      setTimeout(() => F.readSite(false));
      return;
    }
    e.preventDefault();
    B.clear();
    $('ln-many').value = addresses.join('\n');
    setBulk(true);
  });

  $('ln-looking').addEventListener('click', (e) => {
    if (e.target.closest('[data-again]')) {
      F.readSite(true);
    }
  });
  $('ln-preview').addEventListener('click', (e) => {
    const kind = e.target.closest('[data-icon]')?.dataset.icon;
    if (kind) {
      F.pickIcon(kind);
    }
  });
  F.takeUploads($('ln-icon-file'));

  $('ln-save').addEventListener('click', () => (B.isOn ? B.save() : save()));
  $('ln-cancel').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', F.stopReading);

  // --- Dev: test addresses ---
  const testAddress = (kind, number) => `https://${kind}-${String(number).padStart(2, '0')}.rabbidlab.test`;

  function fillTestAddress(kind) {
    $('ln-url').value = testAddress(kind, 1 + Math.floor(Math.random() * 99));
    $('ln-name').value = '';
    $('ln-about').value = '';
    F.icon = null;
    draw();
    F.readSite(true);
  }

  function fillTestList(number) {
    // every ninth one doesn't answer, and the third is one they have
    const addresses = Array.from({ length: number }, (_, index) => testAddress(index % 9 === 8 ? 'down' : 'up', index + 1));
    if (L.all.length) {
      addresses.splice(2, 0, L.all[0].url);
    }
    B.clear();
    $('ln-many').value = addresses.join('\n');
    draw();
  }

  $('ln-dev').addEventListener('click', (e) => {
    const fill = e.target.closest('[data-fill]')?.dataset.fill;
    if (fill === 'up' || fill === 'down') {
      fillTestAddress(fill);
    } else if (fill) {
      fillTestList(Number(fill));
    }
  });
})();
