// Which computers a job or a workflow runs on: the list to add them, the condition, and who comes out of it
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, toast, options } = R;

  const CONDITIONS = [
    ['always', 'Every one of them'],
    ['name', 'Computers named'],
    ['windows', 'OS name contains'],
    ['notwindows', 'OS name does not contain'],
    ['nobody', 'Computers with no user signed in'],
  ];
  const WITH_TEXT = ['name', 'windows', 'notwindows'];
  const MAX_SHOWN = 100;
  const MAX_ADDED = 500;
  const MAX_ON_CARD = 7;
  const NO_MATCH = 9;

  const needsText = (job) => WITH_TEXT.includes(job.if);
  const typedText = (job) => (job.ifText || '').trim();

  // * and ? like in a file name, everything else is plain text
  function namePattern(text) {
    const pattern = text
      .replace(/[.+^${}()|[\]\\]/g, '\\$&')
      .replace(/\*/g, '.*')
      .replace(/\?/g, '.');
    return new RegExp(`^${pattern}$`, 'i');
  }

  function conditionOf(job) {
    const text = typedText(job).toLowerCase();
    const hasOs = (computer) => (computer.os || '').toLowerCase().includes(text);
    switch (job.if) {
      case 'name': {
        const pattern = namePattern(text);
        return (computer) => pattern.test(computer.computer);
      }
      case 'windows':
        return hasOs;
      case 'notwindows':
        return (computer) => !hasOs(computer);
      case 'nobody':
        return (computer) => !computer.user;
      default:
        return () => true;
    }
  }

  // lower is better: starts with it, a word starts with it, has it somewhere
  function rank(typed, name) {
    const text = String(name || '').toLowerCase();
    if (text.startsWith(typed)) {
      return 0;
    }
    if (text.split(/[\s.+-]+/).some((word) => word.startsWith(typed))) {
      return 1;
    }
    return text.includes(typed) ? 2 : NO_MATCH;
  }

  function byRank(places, rankOf) {
    return places
      .map((place) => ({ place, rank: rankOf(place) }))
      .filter((match) => match.rank < NO_MATCH)
      .sort((a, b) => a.rank - b.rank)
      .map((match) => match.place);
  }

  function userText({ online, user }, nobody) {
    if (!online) {
      return 'Off';
    }
    return user ? `${user} is signed in` : nobody;
  }

  const countOff = (computers) => computers.filter((computer) => !computer.online).length;

  function countText(computers) {
    const off = countOff(computers);
    return `${count(computers.length, 'computer')}${off ? ` · ${off} off` : ''}`;
  }

  function card(computers) {
    const off = countOff(computers);
    const left = computers.length - MAX_ON_CARD;
    const rows = computers.slice(0, MAX_ON_CARD).map((computer) => `
      <div class="jb-pc">
        <b class="ell">${esc(computer.computer)}</b>
        <span class="ell">${esc(userText(computer, 'Online'))}</span>
      </div>`);
    return `
      <p class="jb-wsum">
        <b>${esc(count(computers.length, 'computer'))}</b>
        <span>${computers.length - off} online · ${off} off</span>
      </p>
      ${rows.length ? `<div class="jb-pcs">${rows.join('')}</div>` : ''}
      ${left > 0 ? `<p class="jb-more">and ${left} more</p>` : ''}`;
  }

  function condition(job) {
    const isName = job.if === 'name';
    const text = !needsText(job) ? '' : `
      <input data-pl-text value="${esc(job.ifText || '')}" maxlength="100" placeholder="${isName ? 'SHOP-*' : 'Server'}" autocomplete="off" spellcheck="false" aria-label="${isName ? 'Name, where * is a wildcard' : 'Text'}">`;
    return `
      <div class="jb-sentence jb-cond">
        <span>Run on</span>
        <select data-pl-if aria-label="Which of them">${options(CONDITIONS, job.if)}</select>
        ${text}
      </div>`;
  }

  // what the condition still needs
  function unmet(job) {
    if (!needsText(job) || typedText(job)) {
      return '';
    }
    return job.if === 'name' ? 'Enter a computer name, for example SHOP-*.' : 'Enter the text to look for in the OS name.';
  }

  // a key is 'all', g:<group id> or p:<computer id>
  function listOf(job, key) {
    return key.startsWith('g:') ? job.groups : job.clients;
  }

  const idOf = (key) => key.slice(2);
  const has = (job, key) => (key === 'all' ? job.all : listOf(job, key).includes(idOf(key)));

  // false when it's full
  function toggle(job, key) {
    if (key === 'all') {
      job.all = !job.all;
      return true;
    }

    const ids = listOf(job, key);
    const index = ids.indexOf(idOf(key));
    if (index >= 0) {
      ids.splice(index, 1);
      return true;
    }
    if (ids.length >= MAX_ADDED) {
      toast(`You can add up to ${MAX_ADDED} computers one by one.`, 'Add a group for more.', { tone: 'warn' });
      return false;
    }
    ids.push(idOf(key));
    return true;
  }

  // catalog() has the groups and computers they can pick from
  R.places = (catalog) => {
    const findGroup = (id) => catalog().groups.find((group) => group.id === id);
    const findComputer = (id) => catalog().computers.find((computer) => computer.id === id);
    const groupName = (id) => findGroup(id)?.name;

    const allPlace = () => ({
      key: 'all',
      icon: 'devices',
      name: 'All computers',
      about: countText(catalog().computers),
      parents: [],
    });

    const groupPlace = (group) => ({
      key: `g:${group.id}`,
      icon: 'folder',
      name: group.name,
      about: countText(catalog().computers.filter((computer) => computer.chain.includes(group.id))),
      parents: group.parent ? [group.parent] : [],
    });

    const computerPlace = (computer) => ({
      key: `p:${computer.id}`,
      icon: /server/i.test(computer.os || '') ? 'server' : 'monitor',
      name: computer.computer,
      about: `${computer.os || 'Windows'} · ${userText(computer, 'Nobody signed in')}`,
      parents: computer.chain,
      computer,
    });

    // what already covers it, all computers or a group it's in
    function coveredBy(job, place) {
      if (place.key === 'all') {
        return '';
      }
      if (job.all) {
        return 'All computers';
      }
      const group = place.parents.find((id) => job.groups.includes(id));
      return groupName(group) || '';
    }

    function of(job) {
      return [
        ...(job.all ? [allPlace()] : []),
        ...job.groups.map(findGroup).filter(Boolean).map(groupPlace),
        ...job.clients.map(findComputer).filter(Boolean).map(computerPlace),
      ];
    }

    function on(job) {
      const isAdded = ({ id, chain }) => job.all || job.clients.includes(id) || chain.some((group) => job.groups.includes(group));
      return catalog().computers.filter(isAdded).filter(conditionOf(job));
    }

    // --- the list to add from ---
    function findGroups(typed, { only, erases }) {
      if (only) {
        return [];
      }
      const all = erases ? [] : [allPlace()];
      return byRank([...all, ...catalog().groups.map(groupPlace)], (place) => rank(typed, place.name));
    }

    // by name first, then by who's signed in or the group it's in
    function findComputers(typed, { erases }) {
      const computers = catalog().computers.filter((computer) => !erases || !computer.never);
      const places = computers.map(computerPlace).sort((a, b) => a.name.localeCompare(b.name));
      return byRank(places, (place) => {
        const about = `${place.computer.user || ''} ${place.parents.map(groupName).join(' ')}`;
        return Math.min(rank(typed, place.name), about.toLowerCase().includes(typed) ? 3 : NO_MATCH);
      });
    }

    function offer(job, place, isNested) {
      const isAdded = has(job, place.key);
      const covered = isAdded ? '' : coveredBy(job, place);
      const isIn = isAdded || covered;
      return `
        <button type="button" class="jb-ci${isIn ? ' in' : ''}${isNested ? ' jb-deep' : ''}" data-pl-add="${esc(place.key)}"${covered ? ' disabled' : ''}>
          ${svg(place.icon)}
          <span>
            <b>${esc(place.name)}</b>
            <small>${esc(covered ? `In ${covered}` : place.about)}</small>
          </span>
          ${isIn ? svg('check', 'jb-cck') : '<i></i>'}
        </button>`;
    }

    const heading = (name, places) => (places.length ? `<p class="jb-cg">${name}<small>${places.length}</small></p>` : '');
    const listNote = (text) => `<p class="jb-cnone">${text}</p>`;

    // only: no groups. erases: nothing that would erase a server
    function offers(job, text, { only = false, erases = false } = {}) {
      const typed = text.trim().toLowerCase();
      const groups = findGroups(typed, { only, erases });
      const computers = findComputers(typed, { erases });
      if (typed && !groups.length && !computers.length) {
        return listNote(`Nothing matches “${esc(text.trim())}”.`);
      }

      const left = computers.length - MAX_SHOWN;
      return [
        heading('Groups', groups),
        ...groups.map((place) => offer(job, place, !typed && place.parents.length > 0)),
        only ? '' : heading('Computers', computers),
        ...computers.slice(0, MAX_SHOWN).map((place) => offer(job, place, false)),
        left > 0 ? listNote(`${left} more. Keep typing to narrow the list.`) : '',
        catalog().computers.length ? '' : listNote('No approved computers yet.'),
      ].join('');
    }

    function button(job, isOpen, rules = {}) {
      const name = rules.only ? 'Add computers' : 'Add computers or groups';
      const find = rules.only ? 'Find a computer or a person' : 'Find a computer, a group or a person';
      const menu = !isOpen ? '' : `
        <div class="jb-menu">
          <label class="jb-find">
            ${svg('search')}
            <input data-pl-find placeholder="${find}" autocomplete="off" spellcheck="false" aria-label="${find}">
          </label>
          <div class="jb-clist" data-pl-list>${offers(job, '', rules)}</div>
        </div>`;
      return `
        <button type="button" class="jb-add" data-pl-open aria-expanded="${isOpen}">${svg('plus')}${name}</button>
        ${menu}`;
    }

    // --- the ones added ---
    function aboutLine(job, place, erases) {
      if (erases && place.computer?.never) {
        return `${place.computer.never}, so it is not reimaged`;
      }
      const covered = coveredBy(job, place);
      return covered ? `Already in ${covered}` : place.about;
    }

    function lines(job, { erases = false, empty = '' } = {}) {
      const rows = of(job).map((place) => `
        <li class="jb-step jb-pcl">
          <span class="jb-sic">${svg(place.icon)}</span>
          <div class="jb-sb">
            <b>${esc(place.name)}</b>
            <span class="muted ell">${esc(aboutLine(job, place, erases))}</span>
          </div>
          <button type="button" class="icon" data-pl-x="${esc(place.key)}" aria-label="Remove ${esc(place.name)}" data-tip="Remove">${svg('x')}</button>
        </li>`);
      return rows.join('') || `<li class="jb-none">No computers yet. ${empty || 'Select Add computers or groups.'}</li>`;
    }

    return { of, on, has, toggle, offers, button, lines, condition, unmet, card };
  };

  Object.assign(R.places, { rank, NO_MATCH });
})();
