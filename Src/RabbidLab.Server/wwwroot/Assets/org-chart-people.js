// the org chart's people: who reports to whom, from Manager in Active Directory
(() => {
  const R = window.RabbidLab;
  const { displayName } = R.directoryParts;

  const keyOf = (dn) => dn.toLowerCase();

  // disabled and built-in accounts aren't on the chart
  async function readUsers(maxAge) {
    const { users } = await R.keep('/api/ad/users', maxAge);
    return users.filter((user) => user.enabled && !user.system);
  }

  // managers first, then by name
  function sorter(reports) {
    const isManager = (user) => Number(reports.has(keyOf(user.dn)));
    return (a, b) => isManager(b) - isManager(a) || displayName(a).localeCompare(displayName(b));
  }

  function buildCompany(users) {
    const byKey = new Map(users.map((user) => [keyOf(user.dn), user]));
    const reports = new Map(); // manager's key, their people
    const managerOf = new Map(); // person's key, their manager's key
    for (const user of users) {
      const manager = user.managerDn && byKey.get(keyOf(user.managerDn));
      // AD lets you be your own manager
      if (manager && manager !== user) {
        const managerKey = keyOf(manager.dn);
        reports.set(managerKey, [...(reports.get(managerKey) || []), user]);
        managerOf.set(keyOf(user.dn), managerKey);
      }
    }

    const order = sorter(reports);
    for (const team of reports.values()) {
      team.sort(order);
    }

    const tops = users.filter(({ dn }) => reports.has(keyOf(dn)) && !managerOf.has(keyOf(dn))).sort(order);
    const reached = new Set();
    function reach(key) {
      if (!reached.has(key)) {
        reached.add(key);
        (reports.get(key) || []).forEach((user) => reach(keyOf(user.dn)));
      }
    }
    tops.forEach((user) => reach(keyOf(user.dn)));

    // two people who manage each other have no top, so one of them gets to be it
    for (const user of users) {
      const key = keyOf(user.dn);
      if (reports.has(key) && !reached.has(key)) {
        tops.push(user);
        reach(key);
      }
    }
    return { users, byKey, reports, managerOf, tops, order, alone: users.length - reached.size };
  }

  // the person and their managers, the top one last
  function chainOf(company, key) {
    const chain = new Set();
    for (let next = key; next && !chain.has(next); next = company.managerOf.get(next)) {
      chain.add(next);
    }
    return chain;
  }

  // the same company cut down to one person, everyone above them and their own reports
  function lineOf(company, key) {
    const chain = [...chainOf(company, key)].reverse();
    const reports = new Map(chain.slice(0, -1).map((above, index) => [above, [company.byKey.get(chain[index + 1])]]));
    const team = company.reports.get(key) || [];
    for (const person of [...team.map(({ dn }) => keyOf(dn)), key]) {
      if (company.reports.has(person)) {
        reports.set(person, company.reports.get(person));
      }
    }
    return { ...company, reports, tops: [company.byKey.get(chain[0])] };
  }

  // whose teams show at first: everyone's in a small company, else the top two levels
  function openAtFirst(company) {
    const levels = company.users.length <= 80 ? Infinity : 2;
    const open = new Set();
    function openTeam(user, level) {
      const key = keyOf(user.dn);
      if (level < levels && company.reports.has(key) && !open.has(key)) {
        open.add(key);
        company.reports.get(key).forEach((report) => openTeam(report, level + 1));
      }
    }
    company.tops.forEach((user) => openTeam(user, 0));
    return open;
  }

  R.orgPeople = { keyOf, readUsers, buildCompany, chainOf, lineOf, openAtFirst };
})();
