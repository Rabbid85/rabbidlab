// the Exchange page: mailboxes, distribution lists, contacts, mail flow rules and quarantine
(() => {
  const R = window.RabbidLab;
  const { esc, badge, facts, muted, none, sameText, stamp, toMs } = R;
  const { byName, column, textColumn, nameColumn, dayColumn, enabledBadge, forwardsTo } = R.cloud.parts;

  const PORTAL = 'https://admin.exchange.microsoft.com/#';
  const RULE_MODES = { Enforce: 'Enforce', Audit: 'Test', AuditAndNotify: 'Test with Policy Tips' };

  const shownWord = (row) => (row.hidden ? 'Hidden' : 'Shown');

  function addressesOf(mailbox) {
    if (!mailbox.addresses.length) {
      return none('No other addresses.');
    }
    return facts(mailbox.addresses.map((address) => [
      address,
      sameText(address, mailbox.address) ? badge('Primary', 'green') : muted('Alias'),
    ]));
  }

  const mailboxes = {
    name: 'Mailboxes',
    one: 'Mailbox',
    noun: 'mailboxes',
    icon: 'mail',
    path: '/api/cloud/exchange/mailboxes',
    sort: byName,
    views: [
      { key: 'all', label: 'All mailboxes' },
      { key: 'user', label: 'User', where: (mailbox) => mailbox.kind === 'User' },
      { key: 'shared', label: 'Shared', where: (mailbox) => mailbox.kind === 'Shared' },
      { key: 'room', label: 'Room', where: (mailbox) => mailbox.kind === 'Room' },
      { key: 'equipment', label: 'Equipment', where: (mailbox) => mailbox.kind === 'Equipment' },
      { key: 'forwarding', label: 'Forwarding', tone: 'amber', where: (mailbox) => Boolean(mailbox.forwarding) },
      { key: 'hidden', label: 'Hidden from address lists', where: (mailbox) => mailbox.hidden },
    ],
    cols: [
      nameColumn('Display name', 220, 'mail'),
      textColumn('address', 'Email address', 250, { on: true }),
      textColumn('kind', 'Mailbox type', 120, { on: true }),
      textColumn('forwarding', 'Forwarding', 200, {
        on: true,
        cell: (mailbox) => (mailbox.forwarding ? badge(forwardsTo(mailbox), 'amber') : muted('None')),
      }),
      column('hidden', 'Address lists', 120, shownWord, {
        on: true,
        cell: (mailbox) => (mailbox.hidden ? badge('Hidden', 'grey') : muted('Shown')),
      }),
      column('archive', 'Archive', 100, (mailbox) => (mailbox.archive === 'Active' ? 'Active' : 'None')),
      column('litigation', 'Litigation hold', 120, (mailbox) => (mailbox.litigation ? 'On' : 'Off')),
      textColumn('alias', 'Alias', 140),
      dayColumn('created', 'Created'),
    ],
    tab: { key: 'addresses', label: 'Email addresses', count: (mailbox) => mailbox.addresses.length, body: addressesOf },
    link: () => `${PORTAL}/mailboxes`,
  };

  const groups = {
    name: 'Distribution lists',
    one: 'Distribution list',
    noun: 'lists',
    icon: 'users',
    path: '/api/cloud/exchange/groups',
    sort: byName,
    views: [
      { key: 'all', label: 'All' },
      { key: 'dl', label: 'Distribution lists', where: (group) => group.kind === 'Distribution list' },
      { key: 'security', label: 'Mail-enabled security', where: (group) => group.kind !== 'Distribution list' },
      { key: 'outside', label: 'Open to outside senders', tone: 'amber', where: (group) => group.outside },
    ],
    cols: [
      nameColumn('Display name', 230, 'users'),
      textColumn('address', 'Email address', 250, { on: true }),
      textColumn('kind', 'Group type', 170, { on: true }),
      column('outside', 'Outside senders', 140, (group) => (group.outside ? 'Allowed' : 'Blocked'), {
        on: true,
        cell: (group) => (group.outside ? badge('Allowed', 'amber') : muted('Blocked')),
      }),
      column('owners', 'Owners', 220, (group) => group.owners.join(', '), { on: true }),
    ],
    link: () => `${PORTAL}/groups`,
  };

  const contacts = {
    name: 'Contacts',
    one: 'Contact',
    noun: 'contacts',
    icon: 'user',
    path: '/api/cloud/exchange/contacts',
    sort: byName,
    views: [],
    cols: [
      nameColumn('Display name', 230, 'user'),
      textColumn('address', 'Email address', 260, { on: true }),
      column('hidden', 'Address lists', 120, shownWord, { on: true }),
    ],
    link: () => `${PORTAL}/contacts`,
  };

  const rules = {
    name: 'Mail flow rules',
    one: 'Mail flow rule',
    noun: 'rules',
    icon: 'signpost',
    path: '/api/cloud/exchange/rules',
    sort: { key: 'priority', dir: 1 },
    views: [
      { key: 'all', label: 'All rules' },
      { key: 'enabled', label: 'Enabled', where: (rule) => rule.state === 'Enabled' },
      { key: 'disabled', label: 'Disabled', tone: 'grey', where: (rule) => rule.state !== 'Enabled' },
    ],
    cols: [
      nameColumn('Rule', 260, 'signpost'),
      textColumn('state', 'Status', 110, { on: true, cell: (rule) => enabledBadge(rule.state === 'Enabled') }),
      column('priority', 'Priority', 90, (rule) => rule.priority ?? 0, { on: true }),
      column('mode', 'Mode', 150, (rule) => RULE_MODES[rule.mode] || rule.mode || '', { on: true }),
      column('description', 'Description', 420, (rule) => (rule.description || '').replace(/\s+/g, ' ').trim(), { on: true }),
    ],
    link: () => `${PORTAL}/transportrules`,
  };

  const quarantine = {
    name: 'Quarantine',
    one: 'Quarantined message',
    noun: 'messages',
    icon: 'lock',
    path: '/api/cloud/exchange/quarantine',
    sort: { key: 'received', dir: -1 },
    views: [
      { key: 'all', label: 'All messages' },
      { key: 'held', label: 'Not released', tone: 'amber', where: (message) => !message.released },
      { key: 'released', label: 'Released', where: (message) => message.released },
    ],
    cols: [
      textColumn('subject', 'Subject', 280, {
        fixed: true,
        cell: (message) => R.nameCell('lock', message.subject || '(No subject)'),
      }),
      textColumn('sender', 'Sender', 220, { on: true }),
      column('to', 'Recipient', 220, (message) => message.to.join(', '), { on: true }),
      textColumn('why', 'Reason', 120, { on: true }),
      column('received', 'Received', 160, (message) => toMs(message.received), {
        on: true,
        text: (message) => message.received || '',
        cell: (message) => esc(stamp(message.received)),
      }),
      column('released', 'Released', 100, (message) => (message.released ? 'Yes' : 'No'), {
        on: true,
        cell: (message) => (message.released ? badge('Yes', 'green') : muted('No')),
      }),
      dayColumn('expires', 'Deleted on', 130),
    ],
    portal: 'Microsoft Defender',
    link: () => 'https://security.microsoft.com/quarantine',
  };

  R.cloud.services.exchange = {
    name: 'Exchange',
    icon: 'mail',
    portal: 'the Exchange admin center',
    note: ({ exchange, role }) => (exchange ? '' : `Rabbid Lab’s app does not have the ${role} role, so Exchange Online refuses it. `
      + 'Give the role to the app in the Microsoft Entra admin center, under Roles and administrators, or disconnect and connect again.'),
    lists: { mailboxes, groups, contacts, rules, quarantine },
  };
})();
