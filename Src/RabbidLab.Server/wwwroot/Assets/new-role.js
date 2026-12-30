// New role: what it starts from on the left (blank, a template or a copy), the whole role on the right. Nothing is made until Create role
(() => {
  const R = window.RabbidLab;
  const { $, esc, none, say, sameText, people } = R;
  const { groups, policies, scripts, kinds } = R.roleLevels;

  const dialog = $('newrole-dialog');

  // groups, policies and scripts are the levels it gets in all of them, nothing means none
  const TEMPLATES = [
    { id: 'none', name: 'New role', about: 'Blank. Nothing is turned on.', permissions: () => [] },
    {
      id: 'help',
      name: 'Help desk',
      about: 'First-line support: resets passwords, looks at a workstation, runs scripts on it. No command line, files or registry.',
      permissions: () => ['overview.view', 'links.view', 'sensors.view', 'alerts.banner', 'seats.view', 'seats.processes', 'seats.screen', 'ad.view', 'ad.password'],
      groups: { levels: { workstations: 2 }, newGroups: 0 },
      scripts: 1,
    },
    {
      id: 'it',
      name: 'IT staff',
      about: 'Day-to-day administration: every tool on a computer, and users and groups. No roles, settings, script editing or new computers.',
      permissions: () => [
        'overview.view', 'links.view', 'sensors.view', 'alerts.banner', 'network.view',
        'seats.view', 'seats.wmi', 'seats.actions', 'seats.printers', 'seats.processes', 'seats.services', 'seats.events',
        'seats.shell', 'seats.files', 'seats.registry', 'seats.drives', 'seats.screen', 'seats.installs',
        'ad.view', 'ad.create', 'ad.password', 'ad.enable', 'ad.groups', 'ad.change', 'ad.delete',
        'gpo.view', 'gpo.link', 'windows.view',
      ],
      groups: { levels: { servers: 2, dcs: 1, workstations: 3 }, newGroups: 0 },
      policies: 1,
      scripts: 1,
    },
    {
      id: 'read',
      name: 'Read-only',
      about: 'For an auditor or a manager: sees every page, changes nothing.',
      permissions: () => people.data.catalog.flatMap(R.roleAreas.viewsOf),
      groups: { levels: { servers: 1, workstations: 1 }, newGroups: 1 },
      policies: 1,
    },
    {
      id: 'all',
      name: 'Everything',
      about: 'Every permission your roles let you give. Turn off what it should not do.',
      permissions: people.allPermissions,
      groups: { levels: { servers: 4, workstations: 4 }, newGroups: 4 },
      policies: 3,
      scripts: 4,
    },
  ];

  let role = null; // the one being made

  // --- what it starts from: a template's id, or role: and the id of one to copy ---
  const isCopy = (from) => from.startsWith('role:');
  const copiedId = (from) => from.slice('role:'.length);
  const sourceOf = (from) => (isCopy(from) ? people.role(copiedId(from)) : TEMPLATES.find((template) => template.id === from));

  function permissionsFrom(from) {
    const source = sourceOf(from);
    const permissions = isCopy(from) ? [...people.permissionsOf(source)] : source.permissions();
    const known = new Set(people.allPermissions());
    return new Set(permissions.filter((key) => known.has(key) && people.may(key)));
  }

  function levelsFrom(from) {
    const source = sourceOf(from);
    if (isCopy(from)) {
      return { groups: groups.of(source), policies: policies.of(source), scripts: scripts.of(source) };
    }
    return {
      groups: source.groups || groups.none,
      policies: { ...policies.none, newPolicies: source.policies || 0 },
      scripts: { ...scripts.none, every: source.scripts || 0 },
    };
  }

  function startFrom(from) {
    const { about } = sourceOf(from);
    const isTyped = role.about && role.about !== sourceOf(role.from).about;
    const levels = levelsFrom(from);
    role.from = from;
    role.permissions = permissionsFrom(from);
    role.levels = {
      groups: groups.capped(levels.groups),
      policies: policies.capped(levels.policies),
      scripts: scripts.capped(levels.scripts),
    };
    if (!isTyped) {
      role.about = from === 'none' ? '' : about;
    }
  }

  function startText() {
    const { name } = sourceOf(role.from);
    if (role.from === 'none') {
      return 'started blank';
    }
    return `started from ${isCopy(role.from) ? 'a copy of ' : ''}${name}`;
  }

  // --- drawing ---
  function sourceButton(from, name, about, permissions) {
    return `
      <button type="button" class="nr-src" data-nr-from="${esc(from)}" aria-pressed="${role.from === from}">
        <span class="nr-line"><b>${esc(name)}</b><i>${permissions} of ${people.allPermissions().length}</i></span>
        <small>${esc(about)}</small>
      </button>`;
  }

  function sourcesHtml() {
    const text = role.findSource.trim().toLowerCase();
    const isFound = (...texts) => texts.join(' ').toLowerCase().includes(text);
    const [blank, ...templates] = TEMPLATES;
    const isBlankFound = isFound(blank.name, blank.about, 'empty');
    const foundTemplates = templates.filter((template) => isFound(template.name, template.about));
    const foundRoles = people.data.roles.filter((r) => r.id !== 'admin' && isFound(r.name, r.about));
    if (!isBlankFound && !foundTemplates.length && !foundRoles.length) {
      return none(`No template or role has "${role.findSource.trim()}" in its name or description.`);
    }

    const templateButton = ({ id, name, about }) => sourceButton(id, name, about, permissionsFrom(id).size);
    const copyButton = ({ id, name, about }) => sourceButton(`role:${id}`, name, about || 'As it is now.', permissionsFrom(`role:${id}`).size);
    const group = (title, buttons) => (buttons.length ? `<p class="nr-h">${title}</p>${buttons.join('')}` : '');
    return (isBlankFound ? templateButton(blank) : '')
      + group('A template', foundTemplates.map(templateButton))
      + group('A copy of a role', foundRoles.map(copyButton));
  }

  const hasNow = (key) => role.permissions.has(key);
  const areaOptions = () => ({ at: 'nr', has: hasNow, had: hasNow, open: role.open, find: role.findPermission, why: '' });

  // only the list, the find box over it keeps the focus
  function drawSources() {
    $('nr-list').innerHTML = sourcesHtml();
  }

  function drawAreas() {
    $('nr-areas').innerHTML = R.roleAreas.view(areaOptions());
  }

  function draw() {
    const name = role.name.trim();
    const isTaken = people.data.roles.some((r) => sameText(r.name, name));
    const levelsHtml = (kind) => kinds[kind].view({ at: 'nr', x: role.levels[kind] });
    drawSources();
    drawAreas();
    $('nr-access').innerHTML = levelsHtml('groups');
    $('nr-policies').innerHTML = levelsHtml('policies');
    $('nr-scripts').innerHTML = levelsHtml('scripts');
    $('nr-short').textContent = R.roleAreas.sentence(name || 'This role', hasNow);
    for (const button of $('nr-colors').children) {
      button.setAttribute('aria-checked', String(button.dataset.nrColor === role.color));
    }
    $('nr-sum').textContent = `${role.permissions.size} of ${people.allPermissions().length} things · ${startText()}`;
    $('nr-create').disabled = !name || isTaken;
    say('nr-problem', isTaken ? `A role called ${name} already exists.` : '');
  }

  // --- opening ---
  function open({ name = '', from = 'none' } = {}) {
    const colors = R.palette;
    role = {
      name,
      about: '',
      color: colors[(people.data.roles.length * 3) % colors.length],
      from,
      permissions: new Set(),
      levels: {},
      open: new Set(),
      findSource: '',
      findPermission: '',
    };
    startFrom(from);
    $('nr-name').value = role.name;
    $('nr-about').value = role.about;
    $('nr-ffind').value = '';
    $('nr-pfind').value = '';
    $('nr-colors').innerHTML = colors.map((color) => `<button type="button" role="radio" data-nr-color="${color}" data-color="${color}" aria-label="${color}"></button>`).join('');
    R.paint($('nr-colors'));
    draw();
    dialog.showModal();
    $('nr-name').focus();
  }

  // "Help desk copy", then "Help desk copy 2"
  function copy(source) {
    const base = `${source.name} copy`;
    let name = base;
    for (let number = 2; people.data.roles.some((r) => sameText(r.name, name)); number += 1) {
      name = `${base} ${number}`;
    }
    open({ name: name.slice(0, 40), from: `role:${source.id}` });
  }

  // --- making it ---
  function madeText(made) {
    const { name } = sourceOf(role.from);
    let start = '';
    if (isCopy(role.from)) {
      start = `It began as a copy of ${name}. `;
    } else if (role.from !== 'none') {
      start = `It began from the ${name} template. `;
    }
    return `It can do ${people.permissionsOf(made).size} of the ${people.allPermissions().length} things. ${start}Nobody has it yet.`;
  }

  async function create() {
    const body = {
      name: role.name.trim(),
      about: role.about.trim(),
      color: role.color,
      permissions: [...role.permissions],
      ...groups.body(role.levels.groups),
      ...policies.body(role.levels.policies),
      ...scripts.body(role.levels.scripts),
    };
    // a copy brings its OUs too
    if (isCopy(role.from) && role.permissions.size) {
      body.copy = copiedId(role.from);
    }

    R.doing($('nr-create'), 'Creating');
    try {
      const { id } = await R.send('/api/roles', body);
      await R.groups.reload();
      dialog.close();
      await people.refresh();
      const made = people.role(id);
      const isOnRoles = !R.where()[2][0];
      if (isOnRoles) {
        R.rolePanel.open(made, 'can');
      } else {
        location.hash = `#settings/people/role/${encodeURIComponent(id)}`;
      }
      R.toast(`${made.name} was made.`, madeText(made));
    } catch (error) {
      say('nr-problem', error.message);
    }
    R.doing($('nr-create'));
  }

  // --- the window ---
  function openLevelMenu(button) {
    const area = R.roleAreas.find(button.dataset.nrLv);
    R.roleAreas.openMenu(button, area, hasNow, (level) => {
      if (level === 'pick') {
        role.open.add(area.key);
      } else {
        R.roleAreas.setLevel(role.permissions, area, level);
      }
      draw();
    });
  }

  $('role-new').addEventListener('click', () => open());
  $('nr-cancel').addEventListener('click', () => dialog.close());
  $('nr-create').addEventListener('click', create);

  $('nr-list').addEventListener('click', (e) => {
    const button = e.target.closest('[data-nr-from]');
    if (button) {
      startFrom(button.dataset.nrFrom);
      $('nr-about').value = role.about;
      draw();
    }
  });

  $('nr-colors').addEventListener('click', (e) => {
    if (e.target.dataset.nrColor) {
      role.color = e.target.dataset.nrColor;
      draw();
    }
  });

  $('nr-areas').addEventListener('click', (e) => {
    const areaButton = e.target.closest('[data-nr-aopen]');
    const levelButton = e.target.closest('[data-nr-lv]');
    if (areaButton) {
      R.roleAreas.toggle(areaOptions(), areaButton.dataset.nrAopen);
      drawAreas();
    } else if (levelButton) {
      openLevelMenu(levelButton);
    }
  });

  $('nr-areas').addEventListener('change', (e) => {
    R.roleAreas.setPermission(role.permissions, e.target.dataset.nrPerm, e.target.checked);
    draw();
  });

  for (const [name, kind] of Object.entries(kinds)) {
    const attribute = `data-nr-${kind.attribute}`;
    dialog.addEventListener('click', (e) => {
      const button = e.target.closest(`[${attribute}]:enabled`);
      if (button) {
        kind.menu(button, button.getAttribute(attribute), role.levels[name], role.name.trim() || 'this role', (next) => {
          role.levels[name] = next;
          draw();
        });
      }
    });
  }

  dialog.addEventListener('input', ({ target }) => {
    if (target.id === 'nr-name') {
      role.name = target.value;
      draw();
    } else if (target.id === 'nr-about') {
      role.about = target.value;
    } else if (target.id === 'nr-ffind') {
      role.findSource = target.value;
      drawSources();
    } else if (target.id === 'nr-pfind') {
      role.findPermission = target.value;
      drawAreas();
    }
  });

  R.newRole = { open, copy };
})();
