// the Overview tab of a user, group or computer: its details, with what can be done about them
(() => {
  const R = window.RabbidLab;
  const { esc, svg, day, daysAgo } = R;
  const { whereOf } = R.directory;
  const { groupType, lastDay, passwordWords } = R.directoryParts;

  // value is html
  function fact(label, value, isWide = false) {
    return `
      <div class="dw-fact${isWide ? ' wide' : ''}">
        <span class="l">${esc(label)}</span>
        <span class="v">${value || R.muted('Not set')}</span>
      </div>`;
  }

  function facts(title, items, links = '') {
    return R.section(esc(title), `<div class="dw-facts">${items.join('')}</div>`, links ? `<div class="dw-links">${links}</div>` : '');
  }

  const textFact = (label, value, isWide) => fact(label, esc(value || ''), isWide);
  const dayFact = (label, iso) => fact(label, iso ? esc(day(iso)) : '');
  const membersWords = (group) => (group.moreMembers ? '1,500 or more' : group.members.toLocaleString());

  // links and switches for one row. Commands your role can't run, or that are never sent for this row, leave no link
  function controlsFor(page, row) {
    const canRun = (command) => R.directoryCommands.canRun(command, page, row);

    function link(command, icon, label) {
      return canRun(command) ? `<button type="button" class="dw-link" data-dw-cmd="${command}">${svg(icon)}${esc(label)}</button>` : '';
    }

    // the last two are what turning it on and off runs
    function toggle(label, isOn, [turnOn, turnOff]) {
      return `
        <label class="dw-fact dw-sw">
          <span>${esc(label)}</span>
          <input type="checkbox" class="switch" data-dw-on="${turnOn}" data-dw-off="${turnOff}"
            ${isOn ? 'checked' : ''} ${canRun(turnOn) ? '' : 'disabled'}>
        </label>`;
    }

    const flag = (label, isOn, name) => toggle(label, Boolean(isOn), [`flag-on:${name}`, `flag-off:${name}`]);

    return { link, toggle, flag };
  }

  function userDetails(user) {
    const { link, toggle, flag } = controlsFor('users', user);
    const expires = user.accountExpires ? `End of ${lastDay(user.accountExpires)}` : 'Never';

    return `
      ${facts('Account', [
        fact('Pre-Windows 2000 logon name', `<span class="mono">${esc(user.username)}</span>`),
        textFact('User principal name', user.upn),
        textFact('Last sign-in', daysAgo(user.lastSignIn)),
        dayFact('Created', user.created),
        textFact('Account expires', expires),
        textFact('Locked out', user.locked ? 'Yes' : 'No'),
        textFact('Organizational unit', whereOf(user), true),
      ], [
        link('expiry', 'calendar', user.accountExpires ? 'Change expiration' : 'Set expiration'),
        user.accountExpires ? link('expiry-clear', 'calendar', 'Remove expiration') : '',
        link('move', 'move', 'Move'),
        link('rename', 'edit', 'Rename'),
      ].join(''))}
      ${facts('Password', [
        textFact('Password', passwordWords(user)),
        dayFact('Last set', user.passwordSet),
        flag('Must change at next sign-in', user.mustChange, 'mustchange'),
        flag('Never expires', user.neverExpires, 'noexpiry'),
      ], [
        link('password', 'key', 'Reset password'),
        link('flag-on:cannotchange', 'lock', 'Prevent password change'),
        link('flag-off:cannotchange', 'unlock', 'Allow password change'),
      ].join(''))}
      ${facts('Contact and organization', [
        textFact('Display name', user.name),
        textFact('Email', user.email),
        textFact('Job title', user.title),
        textFact('Department', user.department),
        textFact('Company', user.company),
        textFact('Office', user.office),
        textFact('Phone', user.phone),
        textFact('Manager', user.manager),
        textFact('Description', user.description, true),
      ], link('edit', 'edit', 'Edit'))}
      ${facts('Security', [
        flag('Account is sensitive and cannot be delegated', user.sensitive, 'sensitive'),
        flag('Smart card required', user.smartcard, 'smartcard'),
        flag('Reversible encryption', user.reversible, 'reversible'),
        flag('Kerberos DES only', user.desOnly, 'des'),
        // AD keeps it the other way around
        toggle('Kerberos preauthentication required', !user.noPreauth, ['flag-off:preauth', 'flag-on:preauth']),
      ])}`;
  }

  function editAndMove({ link }) {
    return link('edit', 'edit', 'Edit') + link('move', 'move', 'Move');
  }

  function groupDetails(group) {
    return facts('Group', [
      textFact('Group type', groupType(group)),
      textFact('Group scope', group.scope),
      textFact('Members', membersWords(group)),
      textFact('Email', group.email),
      textFact('Organizational unit', whereOf(group), true),
      textFact('Description', group.description, true),
      textFact('Notes', group.notes, true),
    ], editAndMove(controlsFor('groups', group)));
  }

  function computerDetails(computer) {
    return facts('Computer', [
      textFact('DNS host name', computer.host),
      textFact('Operating system', [computer.os, computer.osVersion].filter(Boolean).join(' ')),
      textFact('Last sign-in', daysAgo(computer.lastSignIn)),
      dayFact('Created', computer.created),
      textFact('Location', computer.location),
      textFact('Organizational unit', whereOf(computer), true),
      textFact('Description', computer.description, true),
    ], editAndMove(controlsFor('computers', computer)));
  }

  const DETAILS = { users: userDetails, groups: groupDetails, computers: computerDetails };

  function pane(page, row) {
    return `${DETAILS[page](row)}<p class="hint dw-dn">${esc(row.dn)}</p>`;
  }

  R.directoryDetails = { pane, fact, facts, membersWords };
})();
