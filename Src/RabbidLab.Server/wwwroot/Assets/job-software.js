// Software, Install software: the packages and software groups on the page, and finding more
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { esc, count, listed, software } = R;

  const SHOWN = 8;
  const NO_MATCH = 9;

  const isGroup = (step) => step.kind === 'swgroup';
  const isAdded = (kind, id) => J.page.job.steps.some((step) => step.kind === kind && step.pick === id);

  // every package in order, the ones of a group where the group is
  function packagesOf(job) {
    return job.steps
      .flatMap((step) => (isGroup(step) ? J.findGroup(step.pick)?.apps || [] : [step.pick]))
      .map(J.findPackage)
      .filter(Boolean);
  }

  // the group on the page that brings this package too
  function groupWith(job, packageId) {
    const groups = job.steps.filter(isGroup).map((step) => J.findGroup(step.pick));
    return groups.find((group) => group?.apps.includes(packageId));
  }

  function installName(job) {
    const names = job.steps
      .filter((step) => isGroup(step) || !groupWith(job, step.pick))
      .map((step) => (isGroup(step) ? J.findGroup(step.pick) : J.findPackage(step.pick))?.name)
      .filter(Boolean);
    if (!names.length) {
      return '';
    }
    return `Install ${names.length < 3 ? listed(names) : count(packagesOf(job).length, 'package')}`;
  }

  // --- a line on the page ---
  function groupLine(group) {
    return {
      icon: 'folder',
      name: group?.name || '(deleted software group)',
      about: group ? `Software group · ${count(group.apps.length, 'package')}` : '',
    };
  }

  function packageLine(item, id) {
    if (!item) {
      return { icon: 'box', name: '(deleted app)', about: '' };
    }
    const group = groupWith(J.page.job, id);
    return {
      icon: software.icon(item.type),
      name: item.name,
      about: group
        ? `Also in ${group.name}`
        : [software.shortTypes[item.type], software.version(item)].filter(Boolean).join(' · '),
    };
  }

  function softwareRow(step) {
    const { icon, name, about } = isGroup(step)
      ? groupLine(J.findGroup(step.pick))
      : packageLine(J.findPackage(step.pick), step.pick);
    return {
      icon,
      name,
      body: `
        <div class="jb-sb">
          <b>${esc(name)}</b>
          <span class="muted ell">${esc(about)}</span>
        </div>`,
    };
  }

  // --- Add software ---
  // by name first, then by publisher
  function search(text) {
    const { rank } = R.places;
    const typed = text.trim().toLowerCase();
    const groups = J.catalog.swgroups.filter((group) => !typed || rank(typed, group.name) < NO_MATCH);
    if (!typed) {
      return { groups, packages: [] };
    }

    const packages = J.catalog.apps
      .map((item) => ({ item, rank: Math.min(rank(typed, item.name), rank(typed, item.publisher) + 3) }))
      .filter((found) => found.rank < NO_MATCH)
      .sort((a, b) => a.rank - b.rank || a.item.name.localeCompare(b.item.name))
      .map((found) => found.item);
    return { groups, packages };
  }

  function offer({ kind, id, ...line }) {
    return J.offerLine({
      ...line,
      attribute: `data-jb-software="${esc(JSON.stringify({ kind, pick: id }))}"`,
      isAdded: isAdded(kind, id),
    });
  }

  function insideGroup(group) {
    const names = group.apps.map((id) => J.findPackage(id)?.name).filter(Boolean);
    const first = names.length > 3 ? `${names.slice(0, 2).join(', ')} and ${names.length - 2} more` : listed(names);
    return `${count(group.apps.length, 'package')}: ${first}`;
  }

  function groupOffers(groups) {
    if (!groups.length) {
      return '';
    }
    const lines = groups.map((group) => offer({
      kind: 'swgroup',
      id: group.id,
      icon: 'folder',
      name: group.name,
      about: insideGroup(group),
    }));
    return J.offerHeading('Software groups', groups.length) + lines.join('');
  }

  // nobody wants to scroll through the whole library, so it's empty until they type
  function packageOffers(packages, text) {
    if (!text) {
      return J.offerHeading('Packages', J.catalog.apps.length)
        + J.noOffers('Type a name or publisher to find a package.');
    }
    if (!packages.length) {
      return J.offerHeading('Packages', 0) + J.noOffers(`No packages match “${text}”.`);
    }

    const lines = packages.slice(0, SHOWN).map((item) => offer({
      kind: 'install',
      id: item.id,
      icon: software.icon(item.type),
      name: item.name,
      about: [item.publisher, software.shortTypes[item.type], item.version].filter(Boolean).join(' · '),
    }));
    const left = packages.length - SHOWN;
    const more = left > 0 ? J.noOffers(`${left} more. Keep typing to narrow the list.`) : '';
    return J.offerHeading('Packages', packages.length) + lines.join('') + more;
  }

  function softwareOffers(text) {
    const { groups, packages } = search(text);
    return groupOffers(groups) + packageOffers(packages, text.trim());
  }

  // for Enter, the first one that isn't on the page
  function firstOffer(text) {
    const { groups, packages } = search(text);
    const steps = [
      ...groups.map((group) => ({ kind: 'swgroup', pick: group.id })),
      ...packages.slice(0, SHOWN).map((item) => ({ kind: 'install', pick: item.id })),
    ];
    return steps.find((step) => !isAdded(step.kind, step.pick));
  }

  Object.assign(J, { packagesOf, installName, softwareRow, softwareOffers, firstOffer });
})();
