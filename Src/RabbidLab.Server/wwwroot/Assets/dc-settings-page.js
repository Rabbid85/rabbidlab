// Domain health, On each computer: the list of settings. What's in it and its side panel are dc-settings-banner.js and dc-settings-panel.js
(() => {
  const R = window.RabbidLab;
  const { $, count, nameCell, say } = R;
  const { directory, dcSettings } = R;
  const { lists, open } = directory;
  const { mutedCell, column } = R.directoryParts;

  const KINDS = [
    ['all', 'All computers'],
    ['dc', 'Domain controllers'],
    ['server', 'Servers'],
    ['pc', 'PCs'],
  ];

  let panelKind = 'all'; // what the open setting was drawn for

  // the views are the kinds of computer
  const kind = () => (open.page === 'dcs' ? open.view : 'all');
  const resultOf = (setting) => dcSettings.resultOf(setting, kind());
  const goodOf = (setting) => `${resultOf(setting).good.length} of ${resultOf(setting).total}`;

  function goodOrder(setting) {
    const { good, total } = resultOf(setting);
    return total ? good.length / total : 2;
  }

  async function readAgain(names) {
    let words = 'Reading each domain controller…';
    if (names) {
      words = names.length === 1 ? `Reading ${names[0]}…` : `Reading ${count(names.length, 'domain controller')}…`;
    }
    await R.refresh($('dir-refresh'), $('dir-lib'), words, async () => {
      try {
        lists.dcs = await dcSettings.load(true, names);
        say('dir-problem', '');
      } catch (error) {
        say('dir-problem', error.message);
      }
      if (open.page === 'dcs') {
        directory.draw();
      }
      if (R.directoryPanel.isOn('dcs')) {
        R.directoryPanel.draw();
      }
    });
  }

  // another kind picked down the left counts other computers in the open setting too
  function drawn() {
    if (R.directoryPanel.isOn('dcs') && panelKind !== kind()) {
      R.directoryPanel.draw();
    }
  }

  function drawPanel(setting) {
    panelKind = kind();
    return dcSettings.panel(setting, lists.dcs, panelKind);
  }

  $('dir-banner').addEventListener('click', (event) => {
    if (event.target.closest('[data-banner="dcs-paths"]') && lists.dcs) {
      dcSettings.copyPaths(lists.dcs);
    }
  });

  directory.pages.dcs = {
    title: 'Domain health',
    icon: 'server',
    nouns: ['setting', 'settings'],
    // quicker while the server is still reading the DCs
    every: () => (lists.dcs?.info?.reading ? 5000 : 5 * 60000),
    refreshing: 'Reading each domain controller…',
    numbers: (list) => dcSettings.stats(list, kind()),
    key: (setting) => setting.key,
    load: dcSettings.load,
    find: (setting) => [
      setting.name,
      setting.recommended,
      ...resultOf(setting).off,
      ...Object.values(setting.values || {}).map((read) => read.value),
    ],
    sort: { key: 'severity', dir: 1 },
    views: [
      ['Computers', KINDS.map(([key, label]) => ({
        key,
        label,
        where: (setting) => dcSettings.applies(setting, key),
        // counts its computers, not the settings
        number: () => dcSettings.computersOf(lists.dcs, key).length,
      }))],
    ],
    csv: [
      ['Setting', (setting) => setting.name],
      ['Severity', (setting) => setting.severity],
      ['Current', (setting) => dcSettings.current(setting, kind())],
      ['Recommended', (setting) => setting.recommended],
      ['Compliant on', goodOf],
      ['Not compliant on', (setting) => resultOf(setting).off.join('; ')],
      ['Could not be read on', (setting) => resultOf(setting).unread.join('; ')],
      ['Read from', (setting) => setting.readFrom],
      ['Policy setting', (setting) => setting.policy],
      ['Value', (setting) => setting.setTo],
    ],
    cols: [
      column('name', 'Setting', 240, (setting) => setting.name, {
        fixed: true,
        cell: (setting) => nameCell('shield', setting.name),
      }),
      column('severity', 'Severity', 90, (setting) => dcSettings.severityOrder(setting) * 1000 - resultOf(setting).off.length, {
        on: true,
        filter: true,
        cell: dcSettings.severityCell,
        text: (setting) => setting.severity,
      }),
      column('current', 'Current', 172, (setting) => dcSettings.current(setting, kind()), {
        on: true,
        cell: (setting) => dcSettings.currentCell(setting, kind()),
      }),
      column('recommended', 'Recommended', 124, (setting) => setting.recommended, {
        on: true,
        cell: (setting) => mutedCell(setting.recommended),
      }),
      column('good', 'Compliant on', 116, goodOrder, {
        on: true,
        cell: (setting) => dcSettings.countCell(setting, kind()),
        text: goodOf,
      }),
      column('off', 'Not compliant on', 190, (setting) => -resultOf(setting).off.length, {
        on: true,
        cell: (setting) => dcSettings.namesCell(resultOf(setting).off),
        text: (setting) => resultOf(setting).off.join(', '),
      }),
      column('unread', 'Could not be read on', 220, (setting) => -resultOf(setting).unread.length, {
        cell: (setting) => dcSettings.namesCell(resultOf(setting).unread),
        text: (setting) => resultOf(setting).unread.join(', '),
      }),
      column('readFrom', 'Read from', 260, (setting) => setting.readFrom, { cell: (setting) => mutedCell(setting.readFrom) }),
      column('policy', 'Policy setting', 320, (setting) => setting.policy),
    ],
    banner: () => (lists.dcs?.info ? dcSettings.banner(lists.dcs, kind()) : ''),
    drawn,
    drawPanel,
    clickPanel: (event, setting) => dcSettings.click(event, setting, lists.dcs, readAgain, kind()),
    typedInPanel: (event, setting) => dcSettings.input(event, setting, lists.dcs, kind()),
  };
})();
