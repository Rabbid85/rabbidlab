// Recycle Bin: what was deleted from AD, restoring it, and enabling the bin
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, badge, day, daysAgo, nameCell, say, toMs } = R;
  const { directory } = R;
  const { KIND_ICONS, kindWord, myName } = directory;
  const { column } = R.directoryParts;

  let bin = null; // the last answer: whether it's on, for how long, and what's in it

  const lastPlace = (item) => item.wasIn || directory.info.state.domain;
  const iconOf = (item) => KIND_ICONS[item.kind] || 'folder';
  const isKind = (kind) => (item) => item.kind === kind;

  async function load() {
    bin = await R.get('/api/ad/recycle');
    directory.more.recycle = bin.more;
    return bin.items;
  }

  // --- the line over the list ---
  function banner() {
    if (!bin) {
      return '';
    }

    const problem = bin.problem ? `<span class="warn">${esc(bin.problem)}</span>` : '';
    if (bin.on) {
      const kept = `Deleted users, groups and computers can be restored with all their attributes for ${bin.lifetime} days.`;
      return `${svg('check')}<span><b>The AD Recycle Bin is enabled.</b> ${kept}</span>${problem}`;
    }

    const enable = '<button type="button" class="small primary" data-banner="enable">Enable</button>';
    return `
      ${svg('alert')}<span><b>The AD Recycle Bin is not enabled.</b> Restored objects lose their group memberships and most attributes.</span>
      ${R.has('ad.connect') ? enable : ''}
      ${problem}`;
  }

  $('dir-banner').addEventListener('click', (event) => {
    if (!event.target.closest('[data-banner="enable"]')) {
      return;
    }
    $('rb-user').value = myName();
    $('rb-password').value = '';
    say('rb-problem', '');
    $('recycle-dialog').showModal();
    $(myName() ? 'rb-password' : 'rb-user').focus();
  });

  function closeEnable() {
    $('rb-password').value = '';
    $('recycle-dialog').close();
  }

  async function enable() {
    R.doing($('rb-go'), 'Enabling');
    try {
      await R.send('/api/ad/recycle/enable', { username: $('rb-user').value.trim(), password: $('rb-password').value });
      closeEnable();
      say('dir-note', 'AD Recycle Bin enabled. Objects deleted from now on can be restored with all their attributes.');
      await directory.reload();
    } catch (error) {
      say('rb-problem', error.message);
    } finally {
      R.doing($('rb-go'));
    }
  }

  $('rb-cancel').addEventListener('click', closeEnable);
  $('rb-go').addEventListener('click', enable);

  // --- the side panel ---
  function drawPanel(item) {
    const { fact } = R;
    const { facts } = R.directoryPanel;
    const restoreButton = `<button type="button" class="primary" data-dwr-restore>${svg('history')}Restore</button>`;
    const restore = R.section('Restore', `
      <p class="dw-how">The object is restored to its last known location with its group memberships and attributes.</p>
      <div class="dws-foot">${restoreButton}</div>`);
    return `
      ${R.head(iconOf(item), item.name, lastPlace(item))}
      <div class="dw-status">${badge('Deleted', 'red')}</div>
      ${facts('Deleted', [
        fact('Logon name', esc(item.username || '')),
        fact('Last known location', esc(lastPlace(item))),
        fact('Deleted', item.deleted ? esc(day(item.deleted)) : ''),
      ])}
      ${R.has('ad.change') ? restore : ''}`;
  }

  async function restore(item) {
    R.busy($('dw-body'), `Restoring ${item.name}…`);
    try {
      await R.send('/api/ad/recycle/restore', { dn: item.dn });
      R.panel.close();
      R.toast(`${item.name} restored.`, `Restored to ${lastPlace(item)}.`);
      await directory.reload();
    } catch (error) {
      say('dir-problem', error.message);
    } finally {
      R.busy($('dw-body'), '');
    }
  }

  function clickPanel(event, item) {
    if (event.target.closest('[data-dwr-restore]')) {
      restore(item);
    }
  }

  directory.pages.recycle = {
    title: 'Recycle Bin',
    icon: 'trash',
    nouns: ['deleted object', 'deleted objects'],
    every: 60000,
    stats: ['all', 'users', 'groups', 'computers'],
    key: (item) => item.dn,
    load,
    find: (item) => [item.name, item.wasIn, item.username],
    sort: { key: 'deleted', dir: -1 },
    views: [
      ['View', [
        { key: 'all', label: 'All objects' },
        { key: 'users', label: 'Users', where: isKind('user') },
        { key: 'groups', label: 'Groups', where: isKind('group') },
        { key: 'computers', label: 'Computers', where: isKind('computer') },
        { key: 'ous', label: 'OUs', quiet: true, where: isKind('ou') },
      ]],
    ],
    csv: [
      ['Name', (item) => item.name],
      ['Type', (item) => item.kind],
      ['Last known location', (item) => item.wasIn],
      ['Deleted', (item) => item.deleted],
      ['Distinguished name', (item) => item.dn],
    ],
    cols: [
      column('name', 'Name', 240, (item) => item.name, { fixed: true, cell: (item) => nameCell(iconOf(item), item.name) }),
      column('username', 'Logon name', 160, (item) => item.username),
      column('kind', 'Type', 110, (item) => item.kind, { on: true, cell: (item) => esc(kindWord(item.kind)) }),
      column('wasIn', 'Last known location', 220, lastPlace, { on: true }),
      column('deleted', 'Deleted', 130, (item) => toMs(item.deleted), {
        on: true,
        cell: (item) => (item.deleted ? esc(daysAgo(item.deleted)) : '-'),
      }),
      column('dn', 'Distinguished name', 320, (item) => item.dn),
    ],
    banner,
    drawPanel,
    clickPanel,
  };
})();
