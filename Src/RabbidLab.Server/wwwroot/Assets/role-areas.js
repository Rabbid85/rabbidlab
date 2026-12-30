// A role's permissions by area: a level for each area that opens on its ticks. The side panel and New role both draw this
(() => {
  const R = window.RabbidLab;
  const { esc, svg, none, listed, people } = R;

  const LEVELS = { none: 'No access', view: 'View only', all: 'Everything', some: 'Some' };
  const WARNINGS = {
    'seats.scripts.edit': 'Runs any code as SYSTEM',
    'seats.shell': 'Runs code as SYSTEM',
    'seats.installs': 'Runs code as SYSTEM',
    'seats.workflows': 'Runs code as SYSTEM',
    'seats.registry': 'Changes the computer',
    'seats.files': 'Changes the computer',
    'access.roles': 'Changes who can do what',
    'access.members': 'Changes who can do what',
    'ad.connect': 'Holds the service account',
    'gpo.change': 'Reaches every computer in the domain',
  };
  // these are for looking too, their names just don't end in .view
  const ALSO_VIEW = ['alerts.banner', 'seats.new'];
  const PLACES = {
    ad: ['tree', 'Where these work is set on each assignment.'],
    seats: ['monitor', 'Which computers these work on is set under Device access.'],
  };

  const find = (key) => people.data.catalog.find((area) => area.key === key);
  const viewsOf = (area) => area.actions.map((action) => action.key).filter((key) => key.endsWith('.view') || ALSO_VIEW.includes(key));

  function levelOf(area, has) {
    const on = area.actions.filter((action) => has(action.key));
    if (!on.length) {
      return 'none';
    }
    if (on.length === area.actions.length) {
      return 'all';
    }
    const views = viewsOf(area);
    return on.length === views.length && views.every(has) ? 'view' : 'some';
  }

  // --- changing a set of permissions ---
  // Approve new computers is no use without View new computers, so they go on and off together
  function settleNeeds(permissions, key, isOn) {
    const actions = people.data.catalog.flatMap((area) => area.actions).filter((action) => action.needs?.length);
    if (isOn) {
      actions.filter((action) => action.key === key).forEach((action) => action.needs.forEach((need) => permissions.add(need)));
    } else {
      actions.filter((action) => action.needs.includes(key)).forEach((action) => permissions.delete(action.key));
    }
  }

  function setPermission(permissions, key, isOn) {
    if (isOn) {
      permissions.add(key);
    } else {
      permissions.delete(key);
    }
    settleNeeds(permissions, key, isOn);
  }

  // turns on only what I may give
  function setLevel(permissions, area, level) {
    const views = viewsOf(area);
    for (const { key } of area.actions) {
      const isWanted = level === 'all' || (level === 'view' && views.includes(key));
      if (!isWanted) {
        permissions.delete(key);
      } else if (people.may(key)) {
        permissions.add(key);
      }
    }
    area.actions.forEach(({ key }) => settleNeeds(permissions, key, permissions.has(key)));
  }

  function openMenu(button, area, has, pick) {
    const now = levelOf(area, has);
    const views = viewsOf(area).length;
    const total = area.actions.length;
    const item = (act, hint) => ({ act, label: LEVELS[act], hint: act === now ? 'Now' : hint, disabled: act === now });
    R.actions.open(button, {
      items: [
        item('none', ''),
        ...(views && views < total ? [item('view', `${views} of ${total}`)] : []),
        item('all', `All ${total}`),
        '-',
        { act: 'pick', label: 'Choose one by one' },
      ],
      pick,
    });
  }

  // --- in words ---
  function sentence(name, has) {
    const areas = people.data.catalog.map(({ name, actions }) => ({
      name,
      on: actions.filter((action) => has(action.key)).length,
      total: actions.length,
    }));
    const given = areas.filter((area) => area.on);
    if (!given.length) {
      return `${name} can do nothing yet. Give it a level in the areas it is for.`;
    }

    const full = given.filter((area) => area.on === area.total).map((area) => area.name);
    const part = given.filter((area) => area.on < area.total).map((area) => `${area.name} (${area.on} of ${area.total})`);
    const others = areas.length - given.length;
    return [
      `${name} can do ${people.allPermissions().filter(has).length} of the ${people.allPermissions().length} things.`,
      full.length ? `Everything in ${listed(full)}.` : '',
      part.length ? `Part of ${listed(part)}.` : '',
      others ? `Nothing in ${R.count(others, 'other area')}.` : '',
    ].filter(Boolean).join(' ');
  }

  function summary(area, has) {
    const on = area.actions.filter((action) => has(action.key)).map((action) => action.name);
    if (!on.length) {
      return 'Nothing here.';
    }
    if (on.length === area.actions.length) {
      return on.length === 1 ? on[0] : `All ${on.length}.`;
    }
    return `${listed(on.slice(0, 3))}${on.length > 3 ? `, and ${on.length - 3} more` : ''}.`;
  }

  // --- drawing ---
  // o: at (starts the data- names), has(key), had(key) before the changes, open, find, why (nobody may change it), withPlaces
  function permissionLine(o, action) {
    const { key, name } = action;
    const isOn = o.has(key);
    const isMine = people.may(key);
    const warning = WARNINGS[key] ? `<i class="pp-risk">${esc(WARNINGS[key])}</i>` : '';
    const change = isOn === o.had(key) ? '' : `<i class="pp-chg ${isOn ? 'add' : 'cut'}">${isOn ? 'Will be added' : 'Will be removed'}</i>`;
    const about = `${action.about}${o.why || isMine ? '' : ' You cannot grant a permission your roles do not include.'}`;
    return `
      <label class="pp-p${isOn ? '' : ' off'}">
        <input type="checkbox" data-${o.at}-perm="${esc(key)}" aria-label="${esc(name)}"${isOn ? ' checked' : ''}${o.why || !isMine ? ' disabled' : ''}>
        ${people.twoLines(`${esc(name)}${warning}${change}`, esc(about), ' pp-wrap')}
      </label>`;
  }

  function areaCard(o, area, actions, isOpen) {
    const level = levelOf(area, o.has);
    const on = area.actions.filter((action) => o.has(action.key)).length;
    const place = isOpen && o.withPlaces && PLACES[area.key];
    const where = place ? `<p class="pp-where">${svg(place[0])}<span>${place[1]}</span></p>` : '';
    const lines = isOpen ? `<div class="pp-ain">${where}${actions.map((action) => permissionLine(o, action)).join('')}</div>` : '';
    return `
      <div class="pp-ar${isOpen ? ' open' : ''}">
        <div class="pp-arh">
          <button type="button" class="pp-aopen" data-${o.at}-aopen="${esc(area.key)}" aria-expanded="${isOpen}">
            ${svg('chevron-down')}
            <span class="pic">${svg(area.icon)}</span>
            ${people.twoLines(esc(area.name), esc(summary(area, o.has)))}
          </button>
          <button type="button" class="pp-lv lv-${level}" data-${o.at}-lv="${esc(area.key)}" aria-haspopup="menu" aria-expanded="false"${o.why ? ` disabled data-tip="${esc(o.why)}"` : ''}>
            <span>${LEVELS[level]}${level === 'some' ? `: ${on} of ${area.actions.length}` : ''}</span>
            ${svg('chevron-down')}
          </button>
        </div>
        ${lines}
      </div>`;
  }

  // while something is typed only the areas with a match show, already open
  function view(o) {
    const text = o.find.trim().toLowerCase();
    const isFound = (action) => `${action.name} ${action.about}`.toLowerCase().includes(text);
    const found = people.data.catalog
      .map((area) => ({ area, actions: area.actions.filter(isFound) }))
      .filter(({ actions }) => actions.length);
    if (!found.length) {
      return none(`No permission has "${o.find.trim()}" in its name or its sentence.`);
    }
    const cards = found.map(({ area, actions }) => areaCard(o, area, actions, !!text || o.open.has(area.key)));
    return `<div class="pp-areas">${cards.join('')}</div>`;
  }

  // o is what view() was drawn with
  function toggle(o, key) {
    if (o.find.trim()) {
      return;
    }
    if (!o.open.delete(key)) {
      o.open.add(key);
    }
  }

  R.roleAreas = { find, viewsOf, setPermission, setLevel, openMenu, sentence, view, toggle };
})();
