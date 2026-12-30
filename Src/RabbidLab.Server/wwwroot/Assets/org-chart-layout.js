// where everybody stands on the org chart. It's drawn at an angle: u and v are the ground, x and y the screen
(() => {
  const R = window.RabbidLab;
  const { keyOf } = R.orgPeople;

  const TILE = 84;
  const ACROSS = TILE * Math.cos(Math.PI / 6);
  const DOWN = TILE * 0.5;
  const SLAB = 0.42; // half of what one person stands on, in tiles

  const PERSON_WIDTH = 170;
  const LEVEL = 250; // from a manager down to their people
  const BEND = 112; // where the line to them turns
  const GAP = 36;
  const TOP_GAP = 90;
  const TEAM_TOP = 40; // a platform starts this much above its level

  const toScreen = (u, v, height = 0) => [(u - v) * ACROSS, (u + v) * DOWN - height];

  function toGround(x, y) {
    const across = x / ACROSS;
    const down = y / DOWN;
    return [(across + down) / 2, (down - across) / 2];
  }

  // --- a team on its platform ---
  function platformFor(people, widest) {
    const columns = Math.min(widest, Math.ceil(Math.sqrt(people)));
    const rows = Math.ceil(people / columns);
    return { columns, rows, width: (columns + rows) * ACROSS, height: (columns + rows) * DOWN };
  }

  // x and y are the middle. The back row gets the first ones
  function putTeam({ columns, rows }, team, x, y) {
    const [u, v] = toGround(x, y);
    const nodes = team.map((user, index) => {
      const [nodeX, nodeY] = toScreen(u - (columns - 1) / 2 + (index % columns), v - (rows - 1) / 2 + Math.floor(index / columns));
      return { user, key: keyOf(user.dn), reports: 0, x: nodeX, y: nodeY };
    });
    return { platform: { u, v, columns, rows }, nodes };
  }

  // --- reporting lines: blocks side by side under their manager ---
  const emptyScene = () => ({ nodes: [], links: [], platforms: [] });

  function addMoved(scene, block, right, down) {
    const [u, v] = toGround(right, down);
    scene.nodes.push(...block.nodes.map((node) => ({ ...node, x: node.x + right, y: node.y + down })));
    scene.links.push(...block.links.map((link) => ({ ...link, points: link.points.map(([x, y]) => [x + right, y + down]) })));
    scene.platforms.push(...block.platforms.map((platform) => ({ ...platform, u: platform.u + u, v: platform.v + v })));
  }

  // the people nobody reports to, together
  function teamBlock(team, managerKey) {
    const size = platformFor(team.length, 6);
    const width = Math.max(PERSON_WIDTH, size.width + 70);
    const { platform, nodes } = putTeam(size, team, width / 2, size.height / 2 - TEAM_TOP);
    return {
      width,
      entry: { x: width / 2, y: -TEAM_TOP, team: managerKey },
      nodes: nodes.map((node) => ({ ...node, team: managerKey })),
      links: [],
      platforms: [{ ...platform, team: managerKey }],
    };
  }

  function placeLines(company, open) {
    const hasTeam = (user) => company.reports.has(keyOf(user.dn));

    function personBlock(user, above) {
      const key = keyOf(user.dn);
      // somebody already above themselves, that's where a loop stops
      const reports = above.includes(key) ? [] : company.reports.get(key) || [];
      const isOpen = reports.length > 0 && open.has(key);
      const alone = reports.filter((report) => !hasTeam(report));
      const blocks = !isOpen ? [] : [
        ...(alone.length ? [teamBlock(alone, key)] : []),
        ...reports.filter(hasTeam).map((report) => personBlock(report, [...above, key])),
      ];

      const blocksWidth = blocks.reduce((sum, block) => sum + block.width + GAP, -GAP);
      const width = Math.max(PERSON_WIDTH, blocksWidth);
      const x = width / 2;
      const node = { user, key, reports: reports.length, isOpen, isTop: !above.length, x, y: 0 };
      const all = { ...emptyScene(), nodes: [node], width, entry: { x, y: -SLAB * 2 * DOWN, to: key } };

      const lines = [];
      let left = (width - blocksWidth) / 2;
      for (const block of blocks) {
        const { entry } = block;
        const entryX = left + entry.x;
        addMoved(all, block, left, LEVEL);
        lines.push({ to: entry.to, team: entry.team, points: [[x, 0], [x, BEND], [entryX, BEND], [entryX, LEVEL + entry.y]] });
        left += block.width + GAP;
      }
      all.links.push(...lines);
      return all;
    }

    const scene = emptyScene();
    let left = 0;
    for (const top of company.tops) {
      const block = personBlock(top, []);
      addMoved(scene, block, left, 0);
      left += block.width + TOP_GAP;
    }
    return scene;
  }

  // --- by department: a platform each, the biggest first, in rows ---
  function placeDepartments(company) {
    const departments = Map.groupBy(company.users, (user) => (user.department || '').trim() || 'No department');
    const sorted = [...departments].sort(([nameA, a], [nameB, b]) => b.length - a.length || nameA.localeCompare(nameB));
    const widest = Math.max(1400, Math.sqrt(company.users.length) * 330);

    const scene = emptyScene();
    let left = 0;
    let top = 0;
    let rowHeight = 0;
    for (const [label, people] of sorted) {
      const size = platformFor(people.length, 8);
      const width = Math.max(220, size.width + 60);
      if (left > 0 && left + width > widest) {
        left = 0;
        top += rowHeight + 60;
        rowHeight = 0;
      }

      const x = left + width / 2;
      const { platform, nodes } = putTeam(size, people.sort(company.order), x, top + 90 + size.height / 2);
      scene.platforms.push({ ...platform, label, people: people.length, x, labelY: top + 90 + size.height + 64 });
      scene.nodes.push(...nodes.map((node) => ({ ...node, reports: (company.reports.get(node.key) || []).length })));
      rowHeight = Math.max(rowHeight, size.height + 160);
      left += width + 40;
    }
    return scene;
  }

  // how much room it all takes
  function boundsOf(scene) {
    const corners = scene.nodes.flatMap(({ x, y }) => [[x - 90, y - 120], [x + 90, y + 100]]);
    for (const { u, v, columns, rows, labelY } of scene.platforms) {
      for (const [side, end] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) {
        const [x, y] = toScreen(u + (side * columns) / 2, v + (end * rows) / 2);
        corners.push([x, y + 10]);
        if (labelY) {
          corners.push([x, labelY + 10]);
        }
      }
    }

    const start = [Infinity, Infinity];
    const end = [-Infinity, -Infinity];
    for (const corner of corners) {
      for (const axis of [0, 1]) {
        start[axis] = Math.min(start[axis], corner[axis] - 30);
        end[axis] = Math.max(end[axis], corner[axis] + 30);
      }
    }
    return { x: start[0], y: start[1], width: end[0] - start[0], height: end[1] - start[1] };
  }

  R.orgLayout = { DOWN, SLAB, toScreen, toGround, placeLines, placeDepartments, boundsOf };
})();
