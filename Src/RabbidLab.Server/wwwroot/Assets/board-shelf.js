// the shelf while a dashboard is arranged: every part that isn't on it, and what the one pointed at has now
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;

  // in the order of the sidebar
  const GROUPS = [
    'Overview',
    'Activity',
    'Lab',
    'Devices',
    'Directory',
    'Microsoft cloud',
    'Apps',
    'Alerts',
    'Automation',
    'Help',
    'Settings',
  ];

  // options: element, parts, idsNotShown(), looked(id) when another one is pointed at
  R.boardShelf = ({ element, parts, idsNotShown, looked }) => {
    const search = element.querySelector('input');
    const names = element.querySelector('.bd-cols');
    const details = element.querySelector('.bd-look');
    let pointedAt = '';

    const face = (id) => `${svg(parts[id].icon)}<b>${esc(parts[id].title)}</b>`;

    function detailRow([tone, name, says]) {
      return `<span><b>${esc(name)}</b><em class="${tone || ''}">${esc(says)}</em></span>`;
    }

    function drawDetails() {
      details.hidden = !pointedAt;
      if (!pointedAt) {
        return;
      }

      const [title, about, rows] = details.children;
      const part = parts[pointedAt];
      title.textContent = part.title;
      about.textContent = `${part.about}.`;

      const found = part.peek();
      if (found === undefined || found === null) {
        R.skeleton(rows, 'rows', 3);
        return;
      }
      rows.removeAttribute('aria-busy');
      rows.innerHTML = typeof found === 'string' ? `<p>${esc(found)}</p>` : found.map(detailRow).join('');
    }

    function pointAt(id) {
      pointedAt = id;
      for (const button of names.querySelectorAll('[data-bd-add]')) {
        button.classList.toggle('at', button.dataset.bdAdd === id);
      }
      drawDetails();
      looked(id);
    }

    function matches(id, text) {
      const { title, about, page = '', group } = parts[id];
      return `${title} ${about} ${page} ${group}`.toLowerCase().includes(text);
    }

    function groupBlock(group, ids) {
      const buttons = ids.map((id) => `<button type="button" data-bd-add="${id}">${face(id)}</button>`);
      return `<div><h3>${group}</h3>${buttons.join('')}</div>`;
    }

    function draw() {
      const ids = idsNotShown();
      const found = ids
        .filter((id) => matches(id, search.value.trim().toLowerCase()))
        .sort((a, b) => parts[a].title.localeCompare(parts[b].title));
      const groups = GROUPS
        .map((group) => ({ group, ids: found.filter((id) => parts[id].group === group) }))
        .filter((block) => block.ids.length);

      const nothing = ids.length ? 'No matches.' : 'Everything is on your dashboard.';
      names.innerHTML = groups.map((block) => groupBlock(block.group, block.ids)).join('') || `<p>${nothing}</p>`;
      pointAt(found.includes(pointedAt) ? pointedAt : groups[0]?.ids[0] || '');
    }

    function follow(event) {
      const id = event.target.closest('[data-bd-add]')?.dataset.bdAdd;
      if (id && id !== pointedAt) {
        pointAt(id);
      }
    }

    search.addEventListener('input', draw);
    names.addEventListener('pointerover', follow);
    names.addEventListener('focusin', follow);

    return {
      face,
      draw,
      drawDetails,
      pointedAt: () => pointedAt,
      clearSearch() {
        search.value = '';
      },
    };
  };
})();
