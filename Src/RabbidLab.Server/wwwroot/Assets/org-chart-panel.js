// the org chart's side panel: one person, their manager and who reports to them
(() => {
  const R = window.RabbidLab;
  const { esc, svg, section, qa } = R;
  const { displayName, picture } = R.directoryParts;
  const { keyOf } = R.orgPeople;

  function personRow(user) {
    const name = displayName(user);
    const about = [user.title, user.department].filter(Boolean).join(' · ') || user.username;
    return `
      <div class="mrow acc-row" data-org-go="${esc(keyOf(user.dn))}">
        ${picture('user', name, 'small')}
        <div class="two">
          <b>${esc(name)}</b>
          <small>${esc(about)}</small>
        </div>
        ${svg('right', 'acc-go')}
      </div>`;
  }

  function peopleList(users, nobody) {
    return users.length ? `<div class="dw-list">${users.map(personRow).join('')}</div>` : R.none(nobody);
  }

  R.orgPanel = (company, key, isOnlyLine) => {
    const user = company.byKey.get(key);
    const name = displayName(user);
    const manager = company.byKey.get(company.managerOf.get(key));
    const reports = company.reports.get(key) || [];
    const details = [
      ['Username', user.username],
      ['Department', user.department || 'Not set'],
      ['Email', user.email],
      ['Office', user.office],
      ['Phone', user.phone],
    ].filter(([, value]) => value).map(([label, value]) => [label, esc(value)]);

    return `
      ${R.pictureHead(picture('user', name, 'dw-pic'), name, user.title || user.username)}
      <div class="dw-bar">
        ${isOnlyLine ? '' : qa(`data-org-focus="${esc(key)}"`, 'org', 'Show only this reporting line')}
        ${qa(`data-org-open="${esc(user.username)}"`, 'user', 'Open in Users')}
      </div>
      ${section('Details', R.facts(details))}
      ${section('Reports to', peopleList(manager ? [manager] : [], 'No manager set.'))}
      ${section(`Direct reports <small>${reports.length}</small>`, peopleList(reports, 'No direct reports.'))}`;
  };
})();
