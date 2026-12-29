// finding a domain admin that's there already: the list under the box, and the Browse window.
// this server's computer account reads AD here, no sign-in yet
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, sameText, directory, serviceAccount } = R;
  const { domainName } = serviceAccount;

  const user = $('dset-user');

  function readAccounts(filter) {
    return R.get(`/api/ad/look/accounts?${new URLSearchParams({ domain: domainName(), ...filter })}`);
  }

  const nameWords = (account) => (account.enabled ? account.username : `${account.username} (disabled)`);

  function use(username) {
    user.value = username;
    // same as typing it: tested and read again
    user.dispatchEvent(new Event('input'));
    stopSearch();
    $('dset-password').focus();
  }

  // --- the list under the box ---
  let timer = 0;
  let search = 0;
  let found = [];

  function stopSearch() {
    clearTimeout(timer);
    search += 1;
    $('dset-drop').hidden = true;
  }

  function foundHtml(text) {
    if (!found.length) {
      const none = text ? 'No matching accounts.' : 'No service accounts found. Type a name to search.';
      return `<p class="drop-note">${none}</p>`;
    }

    const rows = found.map((account, index) => R.option(
      ` data-acct="${index}"`,
      `<span class="pic">${svg('user')}</span>`,
      nameWords(account),
      [account.name, account.description, account.where].filter(Boolean).join(' · '),
    ));
    const head = text ? '' : '<p class="drop-note">Service accounts in Active Directory</p>';
    return head + rows.join('');
  }

  async function showFound(text, number) {
    let html;
    try {
      const accounts = await readAccounts({ q: text });
      if (number !== search) {
        return;
      }
      found = accounts;
      html = foundHtml(text);
    } catch (error) {
      html = `<p class="drop-note">${esc(error.message)}</p>`;
    }

    if (number === search) {
      $('dset-drop').innerHTML = html;
      $('dset-drop').hidden = document.activeElement !== user;
    }
  }

  function startSearch() {
    if (!serviceAccount.isOwn()) {
      return;
    }

    clearTimeout(timer);
    search += 1;
    const number = search;
    const text = user.value.trim();
    timer = setTimeout(() => showFound(text, number), text ? 250 : 0);
  }

  user.addEventListener('input', startSearch);
  user.addEventListener('focus', startSearch);
  user.addEventListener('click', () => {
    if ($('dset-drop').hidden) {
      startSearch();
    }
  });
  user.addEventListener('blur', () => {
    setTimeout(() => {
      $('dset-drop').hidden = true;
    }, 150);
  });
  // keeps the box focused while picking
  $('dset-drop').addEventListener('mousedown', (event) => event.preventDefault());
  $('dset-drop').addEventListener('click', (event) => {
    const row = event.target.closest('[data-acct]');
    if (row) {
      use(found[Number(row.dataset.acct)].username);
    }
  });

  // --- the Browse window ---
  const dialog = $('acctpick-dialog');
  const page = $('acctpick-page');
  const find = $('acctpick-find');
  const answers = new Map(); // by search or OU: { isLoading }, { problem } or { accounts }

  let ous = [];
  let openOu = '';
  let selected = '';
  let findTimer = 0;

  async function read(key, filter) {
    answers.set(key, { isLoading: true });
    try {
      answers.set(key, { accounts: await readAccounts(filter) });
    } catch (error) {
      answers.set(key, { problem: error.message });
    }

    if (dialog.open) {
      draw();
    }
  }

  function headHtml(text) {
    const ou = ous.find((one) => sameText(one.dn, openOu));
    let title = ou?.label || domainName();
    let about = ou ? `${domainName()} / ${ou.path}` : domainName();
    if (text) {
      title = 'Search results';
      about = `Accounts matching “${text}” in ${domainName()}`;
    }
    return `
      <header class="sub-head">
        <h2>${esc(title)}</h2>
        <p>${esc(about)}</p>
      </header>`;
  }

  function accountHtml(account, showsPlace) {
    const about = [account.name, account.description, showsPlace && account.where].filter(Boolean).join(' · ');
    const on = sameText(selected, account.username) ? ' on' : '';
    const off = account.enabled ? '' : ' data-off';
    return `
      <button type="button" class="op-item ap-acct${on}" data-ap-acct="${esc(account.username)}"${off}>
        ${svg('user')}
        <b>${esc(nameWords(account))}</b>
        <small>${esc(about)}</small>
      </button>`;
  }

  function accountsHtml({ isLoading, problem, accounts }, text) {
    if (isLoading) {
      return `<div class="op-items ap-items">${'<i class="sk op-sk"></i>'.repeat(6)}</div>`;
    }
    if (problem) {
      return `<p class="hint problem">${esc(problem)}</p>`;
    }
    if (!accounts.length) {
      const none = 'No user accounts in this OU. Select another OU on the left, or search by name.';
      return `<p class="op-count">${text ? 'No matching accounts.' : none}</p>`;
    }
    return `
      <p class="op-count">${R.count(accounts.length, 'account')}</p>
      <div class="op-items ap-items">${accounts.map((account) => accountHtml(account, !!text)).join('')}</div>`;
  }

  function draw() {
    $('acctpick-list').innerHTML = `
      <p class="rail-label">${esc(domainName())}</p>
      ${R.ouTree.html(ous, openOu)}`;

    const text = find.value.trim();
    const key = (text ? `?${text}` : openOu).toLowerCase();
    if (!answers.has(key)) {
      read(key, text ? { q: text } : { place: openOu });
    }
    page.innerHTML = headHtml(text) + accountsHtml(answers.get(key), text);
    $('acctpick-use').disabled = !selected;
  }

  // most people keep them in an OU called Service Accounts
  function firstOu() {
    const ou = ous.find((one) => /^service accounts?$/i.test(one.label))
      || ous.find((one) => /^CN=Users,/i.test(one.dn))
      || ous[0];
    return ou?.dn || '';
  }

  async function open() {
    const domain = domainName();
    if (!domain) {
      say('dset-problem', 'Enter the domain first.');
      $('dset-domain').focus();
      return;
    }

    ous = [];
    selected = user.value.trim();
    answers.clear();
    find.value = '';
    $('acctpick-list').innerHTML = '<i class="sk op-sk"></i>'.repeat(6);
    page.innerHTML = '';
    $('acctpick-use').disabled = true;
    dialog.showModal();

    try {
      const places = await R.get(`/api/ad/look/places?domain=${encodeURIComponent(domain)}`);
      ous = places.map((place) => ({
        dn: place.dn,
        name: directory.nameOf(place.dn),
        label: place.name,
        path: place.path,
        parent: directory.parentOf(place.dn),
      }));
    } catch (error) {
      $('acctpick-list').innerHTML = '';
      page.innerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
      return;
    }

    openOu = firstOu();
    draw();
    find.focus();
  }

  function choose() {
    if (selected) {
      dialog.close();
      use(selected);
    }
  }

  $('dset-browse').addEventListener('click', open);
  $('acctpick-list').addEventListener('click', (event) => {
    const row = event.target.closest('[data-ou]');
    if (row) {
      openOu = row.dataset.ou;
      find.value = '';
      draw();
    }
  });
  find.addEventListener('input', () => {
    clearTimeout(findTimer);
    findTimer = setTimeout(draw, 250);
  });
  page.addEventListener('click', (event) => {
    const row = event.target.closest('[data-ap-acct]');
    if (row) {
      selected = row.dataset.apAcct;
      draw();
    }
  });
  page.addEventListener('dblclick', (event) => {
    if (event.target.closest('[data-ap-acct]')) {
      choose();
    }
  });
  $('acctpick-use').addEventListener('click', choose);
  $('acctpick-cancel').addEventListener('click', () => dialog.close());
  $('acctpick-x').addEventListener('click', () => dialog.close());
})();
