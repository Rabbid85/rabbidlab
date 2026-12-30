// cells and columns the Microsoft cloud lists share
(() => {
  const R = window.RabbidLab;
  const { esc, badge, count, day, muted, nameCell, toMs } = R;
  const { column } = R.directoryParts;

  const monoCell = (text) => `<span class="mono muted ell">${esc(text || '')}</span>`;
  const enabledBadge = (isEnabled) => (isEnabled ? badge('Enabled', 'green') : badge('Disabled', 'grey'));
  const byName = { key: 'name', dir: 1 };

  const textColumn = (key, label, w, options) => column(key, label, w, (row) => row[key] || '', options);

  function nameColumn(label, w, icon, nameOf = (row) => row.name || '') {
    return column('name', label, w, nameOf, { fixed: true, cell: (row) => nameCell(icon, nameOf(row)) });
  }

  function dayColumn(key, label, w = 120) {
    return column(key, label, w, (row) => toMs(row[key]), {
      text: (row) => row[key] || '',
      cell: (row) => esc(day(row[key])),
    });
  }

  function monoColumn(key, label, w, options) {
    return textColumn(key, label, w, { cell: (row) => monoCell(row[key]), ...options });
  }

  function enabledColumn() {
    return column('enabled', 'Account', 110, (row) => (row.enabled ? 'Enabled' : 'Disabled'), {
      on: true,
      cell: (row) => enabledBadge(row.enabled),
    });
  }

  function sourceColumn() {
    return column('source', 'Source', 140, (row) => (row.synced ? 'Synced from AD' : 'Cloud only'), { on: true });
  }

  const isUnlicensed = (user) => !user.licenses && !user.guest;

  // Entra ID and Microsoft 365 both list the users
  const userColumns = [
    nameColumn('Name', 220, 'user'),
    textColumn('upn', 'User principal name', 260, { on: true }),
    enabledColumn(),
    column('licenses', 'Licences', 100, (user) => user.licenses, {
      on: true,
      cell: (user) => (user.licenses ? esc(String(user.licenses)) : badge('None', 'amber')),
    }),
    sourceColumn(),
    column('type', 'User type', 100, (user) => (user.guest ? 'Guest' : 'Member'), { on: true }),
    textColumn('title', 'Job title', 160),
    textColumn('department', 'Department', 150),
    textColumn('mail', 'Email', 230),
    dayColumn('created', 'Created'),
    monoColumn('id', 'Object ID', 290),
  ];

  const forwardsTo = (mailbox) => (mailbox.forwarding || '').replace(/^smtp:/i, '');
  const subscriptions = (number) => count(number, 'subscription');

  R.cloud.parts = {
    byName,
    monoCell,
    enabledBadge,
    column,
    textColumn,
    nameColumn,
    dayColumn,
    monoColumn,
    enabledColumn,
    sourceColumn,
    userColumns,
    isUnlicensed,
    forwardsTo,
    subscriptions,
  };
})();
