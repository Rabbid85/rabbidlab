// the org chart as SVG, back to front: platforms, lines, buildings, then the names over all of it
(() => {
  const R = window.RabbidLab;
  const { esc, initials } = R;
  const { displayName } = R.directoryParts;
  const { chainOf } = R.orgPeople;
  const { DOWN, SLAB, toScreen, toGround } = R.orgLayout;

  const round = (number) => number.toFixed(1);
  const pointsOf = (points) => points.map((point) => point.map(round).join(',')).join(' ');
  const polygon = (look, points) => `<polygon class="${look}" points="${pointsOf(points)}"/>`;

  // a flat box on the ground with its two front sides. u and v are the middle
  function box(look, { u, v, halfWidth, halfLength, thickness }) {
    const back = toScreen(u - halfWidth, v - halfLength);
    const right = toScreen(u + halfWidth, v - halfLength);
    const front = toScreen(u + halfWidth, v + halfLength);
    const left = toScreen(u - halfWidth, v + halfLength);
    const under = ([x, y]) => [x, y + thickness];
    return polygon(`${look}-l`, [left, front, under(front), under(left)])
      + polygon(`${look}-r`, [front, right, under(right), under(front)])
      + polygon(look, [back, right, front, left]);
  }

  function drawPlatform({ u, v, columns, rows, team }, chain, selected) {
    const isLit = chain.has(team) && team !== selected;
    const size = { u, v, halfWidth: columns / 2 - 0.02, halfLength: rows / 2 - 0.02, thickness: 7 };
    return `<g class="org-district${isLit ? ' is-chain' : ''}">${box('org-plat', size)}</g>`;
  }

  const drawLink = ({ points }, isLit) => `<polyline class="org-link${isLit ? ' is-chain' : ''}" points="${pointsOf(points)}"/>`;

  // --- a person's building ---
  // managers have a taller one, with their initials on a sign
  function sign(user, [x, y]) {
    return `
      <line class="org-stem" x1="${round(x)}" y1="${round(y)}" x2="${round(x)}" y2="${round(y - 16)}"/>
      <rect class="org-sign" x="${round(x - 15)}" y="${round(y - 38)}" width="30" height="22" rx="4"/>
      <text class="org-sign-text" x="${round(x)}" y="${round(y - 23)}" text-anchor="middle">${esc(initials(displayName(user)))}</text>`;
  }

  function heightOf({ reports, isTop }) {
    if (!reports) {
      return 18;
    }
    return Math.min(70, 30 + reports * 2.2) + (isTop ? 10 : 0);
  }

  function drawBuilding(node, chain, selected) {
    const { user, key, reports } = node;
    const [u, v] = toGround(node.x, node.y);
    const half = reports ? 0.25 : 0.2;
    const height = heightOf(node);
    const back = toScreen(u - half, v - half, height);
    const right = (z) => toScreen(u + half, v - half, z);
    const front = (z) => toScreen(u + half, v + half, z);
    const left = (z) => toScreen(u - half, v + half, z);
    const doorSide = (along, z) => toScreen(u + half * along, v + half, z);

    const looks = [
      'org-node',
      chain.has(key) && 'is-chain',
      key === selected && 'is-selected',
      reports && 'is-manager',
    ].filter(Boolean).join(' ');
    return `
      <g class="${looks}" data-org-node="${esc(key)}" tabindex="0" role="button" aria-label="${esc(displayName(user))}">
        <g class="org-tile">${box('org-slab', { u, v, halfWidth: SLAB, halfLength: SLAB, thickness: 5 })}</g>
        ${polygon('org-left', [left(0), front(0), front(height), left(height)])}
        ${polygon('org-right', [front(0), right(0), right(height), front(height)])}
        ${polygon('org-top', [back, right(height), front(height), left(height)])}
        ${polygon('org-door', [doorSide(-0.2, 0), doorSide(0.25, 0), doorSide(0.25, 9), doorSide(-0.2, 9)])}
        ${reports ? sign(user, toScreen(u, v, height)) : ''}
      </g>`;
  }

  // --- names ---
  function teamButton({ user, key, reports, isOpen, x }, top) {
    const label = isOpen ? 'Hide team' : `+${R.count(reports, 'report')}`;
    return `
      <g class="org-more" data-org-toggle="${esc(key)}" role="button"
        aria-label="${isOpen ? 'Hide' : 'Show'} direct reports of ${esc(displayName(user))}">
        <rect x="${round(x - 34)}" y="${round(top)}" width="68" height="19" rx="9.5"/>
        <text x="${round(x)}" y="${round(top + 13.5)}" text-anchor="middle">${label}</text>
      </g>`;
  }

  function drawName(node, chain, hasTeamButtons) {
    const { user, key, reports, x } = node;
    const top = node.y + SLAB * 2 * DOWN + 5;
    const title = user.title || '';
    const shortTitle = title.length > 32 ? `${title.slice(0, 31)}…` : title;
    return `
      <g class="org-label${chain.has(key) ? ' is-chain' : ''}" data-org-node="${esc(key)}">
        <text class="org-name" x="${round(x)}" y="${round(top + 14)}" text-anchor="middle">${esc(displayName(user))}</text>
        ${title ? `<text class="org-title" x="${round(x)}" y="${round(top + 28)}" text-anchor="middle">${esc(shortTitle)}</text>` : ''}
      </g>
      ${hasTeamButtons && reports ? teamButton(node, top + (title ? 38 : 24)) : ''}`;
  }

  function drawDepartment({ x, labelY, label, people }) {
    const number = `<tspan class="org-dept-n">${people}</tspan>`;
    return `
      <text class="org-dept" x="${round(x)}" y="${round(labelY)}" text-anchor="middle">${esc(label)} ${number}</text>`;
  }

  // everything from the selected person up to the top is lit
  R.orgDraw = (company, scene, { selected, hasTeamButtons }) => {
    const chain = chainOf(company, selected);
    const selectedTeam = scene.nodes.find(({ key }) => key === selected)?.team;
    const isLit = ({ to, team }) => chain.has(to) || Boolean(team && team === selectedTeam);
    const platforms = scene.platforms.toSorted((a, b) => a.u + a.v - (b.u + b.v));
    const nodes = scene.nodes.toSorted((a, b) => a.y - b.y);
    return [
      ...platforms.map((platform) => drawPlatform(platform, chain, selected)),
      ...scene.links.filter((link) => !isLit(link)).map((link) => drawLink(link, false)),
      ...scene.links.filter(isLit).map((link) => drawLink(link, true)),
      ...nodes.map((node) => drawBuilding(node, chain, selected)),
      ...nodes.map((node) => drawName(node, chain, hasTeamButtons)),
      ...scene.platforms.filter(({ label }) => label).map(drawDepartment),
    ].join('');
  };
})();
