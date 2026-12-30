// what the Microsoft cloud pages show on the Overview
(() => {
  const R = window.RabbidLab;
  const { count, get } = R;
  const { cloud } = R;
  const { forwardsTo, isUnlicensed } = cloud.parts;

  const byName = (a, b) => (a.name || '').localeCompare(b.name || '');
  const needsLicence = (user) => user.enabled && isUnlicensed(user);
  const freeOf = (licence) => licence.total - licence.used;

  function accountWord(user) {
    if (user.guest) {
      return 'Guest';
    }
    return user.enabled ? 'Enabled' : 'Disabled';
  }

  function homePart(service, listName, { none, sort, row, ...rest }) {
    const { name, icon, lists } = cloud.services[service];
    const list = lists[listName];
    R.homePart(service, {
      group: 'Microsoft cloud',
      title: name,
      icon,
      can: cloud.canView,
      open: [name, `#${service}`],
      every: 300000,
      read: async () => ((await get('/api/cloud')).connected ? { list: await get(list.path) } : {}),
      none: (answer) => (answer.list ? none : 'Microsoft 365 is not connected yet.'),
      rows: (answer) => (answer.list || []).toSorted(sort).map((item) => ({ id: cloud.keyOf(item), ...row(item) })),
      go: (key) => R.after(
        `#${service}/${listName}`,
        () => cloud.findRow(list, key),
        () => cloud.panel.openRow(service, listName, key),
      ),
      ...rest,
    });
  }

  homePart('entra', 'users', {
    about: 'Users and their licences, the ones without first',
    cols: ['User', 'Licences', 'Account', 'Source'],
    none: 'No users yet.',
    sort: (a, b) => needsLicence(b) - needsLicence(a) || byName(a, b),
    row: (user) => ({
      tone: needsLicence(user) ? 'warn' : '',
      icon: 'user',
      name: user.name || user.upn,
      v: [
        { text: user.licenses ? count(user.licenses, 'licence') : 'No licence', n: user.licenses },
        accountWord(user),
        user.synced ? 'Synced from AD' : 'Cloud only',
      ],
    }),
  });

  homePart('exchange', 'mailboxes', {
    about: 'Mailboxes, the ones that forward mail first',
    cols: ['Mailbox', 'Forwarding', 'Email address', 'Type'],
    none: 'No mailboxes yet.',
    sort: (a, b) => Boolean(b.forwarding) - Boolean(a.forwarding) || byName(a, b),
    row: (mailbox) => ({
      tone: mailbox.forwarding ? 'warn' : '',
      name: mailbox.name || mailbox.address,
      v: [
        mailbox.forwarding ? `Forwards to ${forwardsTo(mailbox)}` : 'Not forwarded',
        mailbox.address,
        mailbox.kind,
      ],
    }),
  });

  homePart('m365', 'licences', {
    about: 'Licences in use, and how many are left',
    cols: ['Licence', 'In use', 'Left'],
    none: 'No licences yet.',
    sort: (a, b) => freeOf(a) - freeOf(b) || byName(a, b),
    row: (licence) => ({
      tone: licence.total && freeOf(licence) <= 0 ? 'bad' : '',
      name: licence.name || licence.part,
      v: [
        { text: `${licence.used.toLocaleString()} of ${licence.total.toLocaleString()}`, n: licence.used },
        { text: freeOf(licence) <= 0 ? 'None left' : `${freeOf(licence).toLocaleString()} left`, n: freeOf(licence) },
      ],
    }),
  });

  homePart('azure', 'machines', {
    about: 'Virtual machines, running or stopped',
    cols: ['Virtual machine', 'Status', 'Size', 'Location'],
    none: 'No virtual machines yet.',
    sort: (a, b) => (b.power === 'Running') - (a.power === 'Running') || byName(a, b),
    row: (machine) => ({
      tone: machine.power === 'Stopped, still billed' ? 'warn' : '',
      icon: 'server',
      name: machine.name,
      v: [machine.power, machine.size, machine.location],
    }),
  });
})();
