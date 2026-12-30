// Your own roles: Your roles and What you can do on Settings > Account, and one of them in the side panel. nothing changes here
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, get, section, strip, none, listed, day, skeleton } = R;
  if (!$('my-roles')) {
    return;
  }

  let mine = null; // what /api/me/roles said
  let reading = null;
  const open = new Set(); // areas opened under What you can do

  function read() {
    reading ||= get('/api/me/roles')
      .then((answer) => {
        mine = answer;
        return answer;
      })
      .finally(() => {
        reading = null;
      });
    return reading;
  }

  // --- how it reached you, where it counts, until when ---
  const groupsOf = (role) => role.through.filter((member) => member.kind === 'group').map((member) => member.name);
  const isForEveryone = (role) => role.through.some((member) => member.kind === 'everyone');

  function throughWhat(role) {
    const groups = groupsOf(role);
    if (groups.length) {
      return listed(groups);
    }
    if (isForEveryone(role)) {
      return 'Everyone in Active Directory';
    }
    if (role.through.length) {
      return 'Your account';
    }
    return role.id === 'admin' ? 'Windows administrators' : 'Everyone has it';
  }

  function howYouHaveIt(role) {
    const groups = groupsOf(role);
    if (groups.length) {
      return `You have it through ${listed(groups)}, ${groups.length === 1 ? 'an AD group' : 'AD groups'}.`;
    }
    if (isForEveryone(role)) {
      return 'Everyone in Active Directory has it.';
    }
    if (role.through.length) {
      return 'It was given to your account.';
    }
    return role.id === 'admin' ? 'Administrators of this server in Windows have it.' : 'Everyone who signs in has it.';
  }

  function where(role) {
    if (role.id === 'admin') {
      return 'Everything';
    }
    // only Active Directory tasks stop at OUs
    if (!role.permissions.some((key) => mine.scoped.includes(key))) {
      return 'The whole lab';
    }
    // one assignment without OUs is enough to reach everything
    const members = role.through.length ? role.through : [{ scope: [] }];
    const places = members.map((member) => (member.scope.length ? member.scope : role.scope));
    if (places.some((scope) => !scope.length)) {
      return 'All of Active Directory';
    }
    return listed([...new Set(places.flat().map((place) => place.path))]);
  }

  function until(role) {
    const ends = role.through.map((member) => member.ends);
    return ends.length && ends.every(Boolean) ? day(ends.sort().pop()) : 'No end date';
  }

  // "View and run: Workstations and Laptops. View: Servers", the highest level first
  function byLevel(names, items) {
    const levels = [...new Set(items.map((item) => item.level))].filter((level) => level > 0).sort((a, b) => b - a);
    return levels
      .map((level) => `${names[level]}: ${listed(items.filter((item) => item.level === level).map((item) => item.name))}`)
      .join('. ');
  }

  function reach(names, items, everything, nothing) {
    if (!items) {
      return everything;
    }
    const text = byLevel(names, items);
    return text ? `${text}.` : nothing;
  }

  // --- Settings > Account ---
  const total = () => mine.catalog.reduce((sum, area) => sum + area.actions.length, 0);
  const mark = (isYes) => `<span class="pp-mk ${isYes ? 'yes' : 'no'}">${svg(isYes ? 'check' : 'x')}</span>`;

  const permissionRow = (action, isYes, end = '') => `
    <li class="pp-li">
      ${mark(isYes)}
      ${R.people.twoLines(esc(action.name), esc(action.about))}
      ${end}
    </li>`;

  function areaHtml(area, has) {
    const { key, name, icon, actions } = area;
    const count = actions.filter((action) => has.has(action.key)).length;
    const isOpen = open.has(key);
    const some = count ? `${count} of ${actions.length}` : 'Nothing';
    const yesOrNo = (action) => (has.has(action.key) ? '<span class="my-yes">Yes</span>' : '<span class="my-no">No</span>');
    const rows = () => actions.map((action) => permissionRow(action, has.has(action.key), yesOrNo(action))).join('');
    return `
      <div class="my-area${count ? '' : ' none'}">
        <button type="button" class="my-ah" data-my-area="${esc(key)}" aria-expanded="${isOpen}">
          ${svg(icon)}
          <b>${esc(name)}</b>
          <span>${count === actions.length ? 'All of it' : some}</span>
          ${svg('chevron-down', 'chev')}
        </button>
        ${isOpen ? `<ul>${rows()}</ul>` : ''}
      </div>`;
  }

  const roleRow = (role) => `
    <div class="ds-row my-role">
      <div class="ds-l">
        <button type="button" class="rchip" data-my-role="${esc(role.id)}" data-color="${esc(role.color)}">${esc(role.name)}</button>
        <span>${esc(howYouHaveIt(role))}</span>
      </div>
      <div class="ds-r my-facts">
        <span><small>Counts for</small>${esc(where(role))}</span>
        <span><small>Until</small>${esc(until(role))}</span>
      </div>
    </div>`;

  function endLoading() {
    skeleton($('my-roles'), '');
    skeleton($('my-can'), '');
  }

  function drawPage() {
    endLoading();
    $('my-roles').innerHTML = mine.roles.map(roleRow).join('');
    const has = new Set(mine.roles.flatMap((role) => role.permissions));
    const words = has.size === total()
      ? 'You can do everything.'
      : `You can do ${has.size} of the ${total()} things, from all your roles together.`;
    $('my-can').innerHTML = `<p class="hint">${words}</p>${mine.catalog.map((area) => areaHtml(area, has)).join('')}`;
    R.paint($('my-roles'));
  }

  async function showPage() {
    try {
      await read();
      drawPage();
    } catch (error) {
      endLoading();
      $('my-roles').innerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
      $('my-can').innerHTML = '';
    }
  }

  // --- one of them in the side panel ---
  function areasHtml(has, isYes) {
    return mine.catalog.map((area) => {
      const count = area.actions.filter((action) => has.has(action.key)).length;
      const actions = area.actions.filter((action) => has.has(action.key) === isYes);
      if (!actions.length) {
        return '';
      }
      return `
        <div class="pp-area">
          <p class="pp-ah">${svg(area.icon)}<b>${esc(area.name)}</b><span>${count} of ${area.actions.length}</span></p>
          <ul>${actions.map((action) => permissionRow(action, isYes)).join('')}</ul>
        </div>`;
    }).join('');
  }

  function drawRole(role) {
    const has = new Set(role.permissions);
    const picture = `<span class="pic dw-pic pp-rpic" data-color="${esc(role.color)}">${svg('shield')}</span>`;
    const text = (words) => `<p class="dw-how">${esc(words)}</p>`;
    const computers = reach(mine.levels, role.computers, 'Every computer, in every group.', 'It has no level in any group of computers.');
    const policies = reach(mine.policyLevels, role.policies,
      'Every device policy, to view, edit and delete.', 'It has no level for any device policy.');
    const scripts = reach(mine.scriptLevels, role.scripts,
      'Every script in every category, to view, run, edit and delete.', 'It runs no scripts.');
    const amount = role.id === 'admin' ? 'Administrator can do everything.' : `${role.name} lets you do ${has.size} of the ${total()} things.`;
    R.panel.body.innerHTML = `
      ${R.pictureHead(picture, role.name, 'One of your roles')}
      ${strip([
        ['You have it through', esc(throughWhat(role))],
        ['Counts for', esc(where(role))],
        ['Until', esc(until(role))],
      ])}
      ${section('Computers', text(computers))}
      ${section('Device policies', text(policies))}
      ${section('Scripts', text(scripts))}
      <p class="dw-how pp-lede">${esc(amount)}</p>
      ${section(`${svg('check')}Can <small>${has.size}</small>`, areasHtml(has, true) || none('Nothing yet.'))}
      ${section(`${svg('x')}Can't <small>${total() - has.size}</small>`,
        areasHtml(has, false) || none(`Nothing. ${role.name} has every permission.`))}`;
    R.paint(R.panel.body);
    R.panel.open('myrole', `r:${role.id}`);
  }

  async function openRole(id) {
    try {
      const role = (mine || await read()).roles.find((other) => other.id === id);
      if (role) {
        drawRole(role);
      }
    } catch (error) {
      R.toast('Could not read your roles.', error.message, { tone: 'warn' });
    }
  }

  // --- events ---
  const isAccount = (page, part) => page === 'settings' && (part || 'account') === 'account';

  document.addEventListener('rabbidlab:show', ({ detail }) => {
    if (isAccount(detail[0], detail[1])) {
      showPage();
    }
  });

  // your roles changed, what was read is old
  document.addEventListener('rabbidlab:me', () => {
    mine = null;
    if (isAccount(R.where()[0], R.where()[1])) {
      showPage();
    }
  });

  $('my-can').addEventListener('click', ({ target }) => {
    const key = target.closest('[data-my-area]')?.dataset.myArea;
    if (!key) {
      return;
    }
    if (!open.delete(key)) {
      open.add(key);
    }
    drawPage();
  });

  // the chips are in the account menu too
  document.addEventListener('click', ({ target }) => {
    const chip = target.closest('[data-my-role]');
    if (chip) {
      openRole(chip.dataset.myRole);
    }
  });

  R.ahead(showPage);
})();
