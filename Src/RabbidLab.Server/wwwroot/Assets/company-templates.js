// Settings, Company templates (CompanyTemplates.cs): one for each kind of company, with the jobs, scripts, software and the rest it gets. The list, a template's side panel, its own page
// (#settings/templates/new, /<id>) and its export page (/<id>/export), both on the job page's frame (jobs.css).
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, get, send, panel, toast, sure, when, say, section, qa, closeX } = R;

  const EXT = '.rabbidlab';
  // Each kind of thing: one, many and its icon, in the order they are listed.
  const KINDS = { job: ['Job', 'Jobs', 'history'], flow: ['Workflow', 'Workflows', 'org'], script: ['Script', 'Scripts', 'code'], app: ['Software package', 'Software packages', 'box'], swgroup: ['Software group', 'Software groups', 'folder'],
    setup: ['Setup', 'Setups', 'devices'], group: ['Device group', 'Device groups', 'devices'], policy: ['Device policy', 'Device policies', 'policy'], role: ['Role', 'Roles', 'shield'], alert: ['Alert type', 'Alert types', 'bell'] };
  const ORDER = Object.keys(KINDS);

  let data = null; // /api/templates
  let ed = null; // the template being made or changed: { id, was, name, about, picks (Set), find }
  let out = null; // the template being exported: { t, file, installers, list, problem }
  const picked = new Set();
  const at = () => R.where();
  const onPage = () => at()[0] === 'settings' && at()[1] === 'templates' && has('templates.manage');
  const path = (id, rest = '') => `/api/templates/${encodeURIComponent(id)}${rest}`;
  const find = (id) => data?.templates.find((t) => t.id === id);
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);
  const size = (n) => (n >= 1073741824 ? `${(n / 1073741824).toFixed(1)} GB` : `${Math.max(1, Math.round(n / 1048576))} MB`);
  const go = (rest = '') => { location.hash = `#settings/templates${rest}`; };

  // --- What a set of picks takes with it (TemplateFiles.With) ---
  const by = () => new Map(data.things.map((t) => [t.key, t]));
  const withAll = (picks) => {
    const all = by();
    const got = new Set();
    const left = [...picks];
    while (left.length) {
      const t = all.get(left.pop());
      if (t && !got.has(t.key)) { got.add(t.key); left.push(...t.uses); }
    }
    return got;
  };
  const asksOf = (keys) => data.asks.filter((a) => data.things.some((t) => keys.has(t.key) && t.asks.includes(a.key)));
  const listOf = (items) => `<ul class="ct-ul">${items.map((x) => `<li>${esc(x)}</li>`).join('')}</ul>`;
  const askList = (keys) => { const a = asksOf(keys); return a.length ? listOf(a.map((x) => x.label)) : '<p class="jb-more">Nothing.</p>'; };
  const never = '<p class="jb-more">Passwords, users, computers and your domain.</p>';
  const asTyped = '<p class="jb-more">Scripts, messages and command lines are saved exactly as they were typed. Check them for names and passwords.</p>';

  // --- The list ---
  const box = (attr, id, name, on) => `<label class="tk"><input type="checkbox" ${attr}="${esc(id)}" aria-label="Select ${esc(name)}"${on ? ' checked' : ''}></label>`;
  const all = (attr) => `<label class="tk"><input type="checkbox" ${attr} aria-label="Select all"></label>`;
  const who = (icon, name) => `<div class="who"><span class="pic">${svg(icon)}</span><b class="ell">${esc(name)}</b></div>`;
  const G = R.grid({
    el: $('ct-table'), key: 'company-templates', sort: { key: 'name', dir: 1 },
    lead: { w: 18, head: all('data-ct-tick-all'), cell: (t) => box('data-ct-tick', t.id, t.name, picked.has(t.id)) },
    cols: [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (t) => t.name, cell: (t) => who('save', t.name) },
      { key: 'about', label: 'Description', w: 380, on: true, nofilter: true, get: (t) => t.about || '', cell: (t) => `<span class="ell">${esc(t.about || '')}</span>` },
      { key: 'changed', label: 'Changed', w: 150, on: true, nofilter: true, get: (t) => ms(t.changed), text: (t) => t.changed, cell: (t) => `<span class="muted">${esc(when(t.changed))}</span>` },
      { key: 'by', label: 'By', w: 130, on: true, get: (t) => t.by || '' },
    ],
    row: (t) => ` data-ct-row="${esc(t.id)}" tabindex="0"`, rowClass: (t) => (picked.has(t.id) ? 'picked' : ''),
    empty: () => (data?.templates.length ? 'No matching templates.' : 'No templates yet. Select New template to make one.'), loading: () => !data, redraw: () => drawList(),
  });
  const filter = R.filter.bar({ el: $('ct-fbar'), store: 'rabbidlab.templates', key: 'templates', grid: () => G, noun: 'templates', rows: () => data?.templates || [], redraw: () => drawList() });
  const drawTicks = () => {
    const act = $('ct-act');
    R.grid.ticks($('ct-table'), 'ctTick', picked);
    act.disabled = !picked.size;
    act.dataset.tip = picked.size ? '' : 'Select templates first';
    act.querySelector('.cnt').hidden = !picked.size;
    act.querySelector('.cnt').textContent = picked.size;
    G.recount();
  };
  const drawList = () => {
    if (!data || ed || out) return;
    [...picked].filter((id) => !find(id)).forEach((id) => picked.delete(id));
    filter.draw();
    G.tools($('ct-tools'), $('ct-rows'));
    G.draw(data.templates.filter(filter.test()));
    drawTicks();
  };
  const load = async () => {
    data = await get('/api/templates');
    $('ct-import').hidden = !data.canImport;
    say('ct-problem', '');
  };

  // --- A template in the side panel ---
  const openOne = (t) => {
    const keys = withAll(t.picks);
    panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic">${svg('save')}</span><div class="dw-name"><h2 id="dw-title">${esc(t.name)}</h2><p>Company template</p></div>${closeX}</div>`
      + `<div class="dw-bar">${R.editButton('data-ct-do="edit"')}${qa('data-ct-do="export"', 'download', 'Export')}${qa('data-ct-do="copy"', 'copy', 'Duplicate')}${qa('data-ct-do="delete"', 'trash', 'Delete')}</div>`
      + (t.about ? section('Description', `<p class="dw-how">${esc(t.about)}</p>`) : '')
      + ORDER.map((k) => [k, data.things.filter((x) => x.kind === k && keys.has(x.key)).map((x) => x.name)]).filter(([, xs]) => xs.length).map(([k, xs]) => section(KINDS[k][1], listOf(xs))).join('')
      + section('Filled in at each company', askList(keys))
      + section('Changed', `<ul class="does"><li><b>When</b><span>${esc(when(t.changed))}</span></li>${t.by ? `<li><b>By</b><span>${esc(t.by)}</span></li>` : ''}</ul>`);
    panel.open('templates', t.id);
  };
  const shut = () => { if (panel.is('templates')) panel.close(); };
  const copy = async (list) => {
    try {
      let made = null;
      for (const t of list) made = await send(path(t.id, '/copy'));
      picked.clear();
      await load();
      drawList();
      if (list.length === 1) openOne(find(made.id));
      toast(list.length === 1 ? `${list[0].name} was duplicated.` : `${list.length} templates were duplicated.`);
    } catch (e) { toast('Could not duplicate the template.', e.message, { tone: 'warn' }); }
  };
  const remove = (list) => sure(list.length === 1 ? `Delete ${list[0].name}?` : `Delete ${list.length} templates?`,
    `${list.length === 1 ? 'The template is' : 'The templates are'} deleted. The jobs, scripts and software in ${list.length === 1 ? 'it' : 'them'} stay here, and so do the files you exported.`, 'Delete', async () => {
      try {
        for (const t of list) await send(path(t.id, '/delete'));
        toast(list.length === 1 ? `${list[0].name} was deleted.` : `${list.length} templates were deleted.`);
      } catch (e) { toast('Could not delete the template.', e.message, { tone: 'warn' }); }
      picked.clear();
      shut();
      await load().catch(() => {});
      drawList();
    });
  const does = (act, list) => {
    if (!list.length) return;
    if (act === 'edit') go(`/${encodeURIComponent(list[0].id)}`);
    else if (act === 'export') go(`/${encodeURIComponent(list[0].id)}/export`);
    else if (act === 'copy') copy(list);
    else if (act === 'delete') remove(list);
    else if (act === 'clear') { picked.clear(); drawTicks(); }
  };
  $('ct-new').addEventListener('click', () => go('/new'));
  $('ct-import').addEventListener('click', () => go('/import'));
  $('ct-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('ct-table'), 'ctTick', picked);
    if (ticked !== null) { if (ticked) drawTicks(); return; }
    const t = find(e.target.closest('[data-ct-row]')?.dataset.ctRow);
    if (!t) return;
    if (panel.shows('templates', t.id)) panel.close(); else openOne(t);
  });
  $('ct-table').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-ct-row]')) openOne(find(e.target.dataset.ctRow)); });
  $('ct-act').addEventListener('click', () => {
    const one = picked.size === 1;
    R.actions.open($('ct-act'), {
      items: [{ act: 'edit', label: 'Edit', disabled: !one }, { act: 'export', label: 'Export', disabled: !one }, { act: 'copy', label: 'Duplicate' }, { act: 'clear', label: 'Clear selection' }, '-',
        { act: 'delete', label: 'Delete…', hint: String(picked.size), danger: true }],
      note: one ? '' : 'Edit or export one template at a time.',
      pick: (act) => does(act, data.templates.filter((t) => picked.has(t.id))),
    });
  });
  panel.el.addEventListener('click', (e) => {
    const b = e.target.closest('[data-ct-do]');
    const t = b && panel.is('templates') && find(panel.key);
    if (t) does(b.dataset.ctDo, [t]);
  });

  // --- New template and Edit ---
  const page = $('ct-edit');
  const head = (title, attr, label, off = false) => `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-ct-leave>${svg('back')}Company templates</button><h1>${esc(title)}</h1></div>`
    + `<div class="jb-ebtns"><button type="button" data-ct-leave>Cancel</button><button type="button" class="primary" ${attr}${off ? ' disabled' : ''}>${label}</button></div></header><p class="hint problem" id="ct-e-problem" role="alert" hidden></p>`;
  const part = (n, title, body, about = '') => `<section class="jb-part"><div class="jb-ph"><h3><i>${n}</i>${title}</h3></div>${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const card = (title, body, id = '') => `<div class="jb-card"><p class="jb-ch">${title}</p><div${id ? ` id="${id}"` : ''}>${body}</div></div>`;
  const problem = (text) => {
    say('ct-e-problem', text);
    if (text) $('ct-e-problem').scrollIntoView({ block: 'center', behavior: 'smooth' });
  };
  // Why something that is not ticked goes along: what is ticked, or goes along itself, and uses it.
  const inFile = (t, keys) => (ed.picks.has(t.key) ? 'Yes' : keys.has(t.key) ? `Yes, for ${data.things.find((x) => keys.has(x.key) && x.uses.includes(t.key))?.name}` : 'No');
  let keysNow = new Set();
  let T = null; // the grid of the page that is open: made with its table
  const makeGrid = () => R.grid({
    el: () => $('ct-things'), key: 'template-things', sort: { key: 'name', dir: 1 }, group: { on: true, keys: ['kind'] },
    lead: { w: 18, head: all('data-ctp-tick-all'), cell: (t) => box('data-ctp-tick', t.key, t.name, ed.picks.has(t.key)) },
    cols: [
      { key: 'name', label: 'Name', w: 270, fixed: true, get: (t) => t.name, cell: (t) => who(KINDS[t.kind][2], t.name) },
      { key: 'kind', label: 'Type', w: 140, get: (t) => KINDS[t.kind][0], group: { rank: (t) => ORDER.indexOf(t.kind), head: (xs) => `<span class="ell">${KINDS[xs[0].kind][1]}</span>` } },
      { key: 'in', label: 'In the file', w: 250, on: true, get: (t) => inFile(t, keysNow), cell: (t) => { const s = inFile(t, keysNow); return `<span class="ell${s === 'No' ? ' muted' : ''}">${esc(s)}</span>`; } },
      { key: 'does', label: 'Contents', w: 320, nofilter: true, get: (t) => t.lines.join(', '), cell: (t) => `<span class="ell muted">${esc(t.lines.join(', '))}</span>` },
      { key: 'changed', label: 'Changed', w: 150, nofilter: true, get: (t) => ms(t.changed), cell: (t) => `<span class="muted">${esc(when(t.changed))}</span>` },
    ],
    row: (t) => ` data-ct-thing="${esc(t.key)}"`, rowClass: (t) => (ed.picks.has(t.key) ? 'picked' : ''),
    empty: () => (ed?.find ? `Nothing matches "${ed.find}".` : 'Nothing to put in a template yet. Make a job, a script or a software package first.'), redraw: () => fill(),
  });
  // The list and the side again, for what is ticked now.
  const fill = () => {
    if (!ed || !$('ct-things')) return;
    keysNow = withAll(ed.picks);
    const q = ed.find.toLowerCase();
    T.tools($('ct-ptools'));
    T.draw(data.things.filter((t) => !q || `${t.name} ${KINDS[t.kind].join(' ')} ${t.lines.join(' ')}`.toLowerCase().includes(q)));
    R.grid.ticks($('ct-things'), 'ctpTick', ed.picks);
    $('ct-asks').innerHTML = askList(keysNow);
    page.querySelector('[data-ct-save]').disabled = !ed.picks.size;
  };
  const drawEdit = () => {
    page.innerHTML = head(ed.was ? `Edit ${ed.was}` : 'New template', 'data-ct-save', 'Save')
      + `<div class="jb-epage"><div class="jb-emain">${part(1, 'General', `<div class="jb-name"><input data-ct-f="name" value="${esc(ed.name)}" maxlength="80" placeholder="Name" autocomplete="off" spellcheck="false" aria-label="Name">`
        + `<textarea data-ct-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(ed.about)}</textarea></div>`)}`
      + part(2, 'What goes in', `<div class="gcard ct-card"><div class="gbar"><div id="ct-ptools"></div><span class="grow"></span><label class="jb-find">${svg('search')}<input type="search" data-ct-find placeholder="Search" aria-label="Search" autocomplete="off" spellcheck="false"></label></div>`
        + '<div class="table adt drows" id="ct-things"></div></div>', 'What something needs goes along with it, so a job never arrives without its script.')
      + `</div><aside class="jb-eside">${card('Filled in at each company', '', 'ct-asks')}${card('Never in the file', never)}${card('Saved as typed', asTyped)}</aside></div>`;
    T = makeGrid();
    fill();
  };
  const save = async (button) => {
    problem('');
    R.doing(button, 'Saving');
    try {
      await send('/api/templates', { id: ed.id, name: ed.name.trim(), about: ed.about.trim(), picks: [...ed.picks] });
      const name = ed.name.trim();
      await load();
      go();
      showList();
      toast(`${name} was saved.`);
    } catch (e) {
      R.doing(button);
      problem(e.message);
    }
  };

  // --- Export ---
  const include = () => out.installers && out.list?.length;
  const bad = () => (include() ? out.list.filter((a) => a.problem) : []);
  const drawInstallers = () => {
    const slot = $('ct-inst');
    if (!slot) return;
    const waiting = !out.list && !out.problem;
    if (waiting) R.skeleton(slot, 'rows', 2);
    else slot.innerHTML = out.problem ? `<p class="hint problem">${esc(out.problem)}</p><div>${`<button type="button" class="small" data-ct-again>${svg('refresh')}Check again</button>`}</div>`
      : !out.list.length ? '<p class="jb-more">None of the packages in this template has an installer on a share.</p>'
        : `<label class="ct-with"><input type="checkbox" data-ct-with${out.installers ? ' checked' : ''}><span>Include the installers${out.list.some((a) => a.problem) ? '' : ` (${size(out.list.reduce((n, a) => n + a.size, 0))})`}</span></label>`
          + `<div class="ct-apps${out.installers ? '' : ' off'}">${out.list.map((a) => `<div><span class="pic small">${svg('box')}</span><b>${esc(a.name)}</b><span class="${a.problem ? 'bad' : 'muted'}">${esc(a.problem || size(a.size))}</span></div>`).join('')}</div>`
          + (bad().length ? `<p class="hint">Fix ${bad().length === 1 ? 'this package' : 'these packages'}, or clear Include the installers.</p><div><button type="button" class="small" data-ct-again>${svg('refresh')}Check again</button></div>`
            : out.installers ? '' : '<p class="hint">The packages go in the file without their installers. Copy those to the next company yourself.</p>');
    page.querySelector('[data-ct-export]').disabled = waiting || !!bad().length || (!!out.problem && out.installers);
  };
  const look = async () => {
    const mine = out;
    Object.assign(mine, { list: null, problem: '' });
    drawInstallers();
    try { mine.list = await get(path(mine.t.id, '/installers')); } catch (e) { mine.problem = e.message; }
    if (out === mine) drawInstallers();
  };
  const drawExport = () => {
    const keys = withAll(out.t.picks);
    const apps = data.things.some((t) => t.kind === 'app' && keys.has(t.key));
    page.innerHTML = head(`Export ${out.t.name}`, 'data-ct-export', 'Export', apps)
      + `<div class="jb-epage"><div class="jb-emain">${part(1, 'File name', `<div class="ct-file"><input data-ct-name value="${esc(out.file)}" maxlength="80" aria-label="File name" autocomplete="off" spellcheck="false"><span>${EXT}</span></div>`)}`
      + (apps ? part(2, 'Installers', '<div class="ct-inst" id="ct-inst"></div>', 'The files your software packages install from.') : '')
      + `</div><aside class="jb-eside">${card('Filled in at each company', askList(keys))}${card('Never in the file', never)}${card('Saved as typed', asTyped)}</aside></div>`;
    if (apps) look(); else out.list = [];
  };
  const download = async (button) => {
    const mine = out;
    problem('');
    R.doing(button, 'Exporting');
    try {
      const got = await R.devices.confirmed(() => send(path(mine.t.id, '/export'), { file: mine.file, installers: mine.installers }));
      const a = document.createElement('a');
      a.href = got.link;
      a.download = '';
      a.click();
      R.doing(button);
      go();
      toast(`${got.file} is downloading.`);
    } catch (e) {
      R.doing(button);
      if (!e.cancelled && out === mine) problem(e.message);
    }
  };

  page.addEventListener('input', (e) => {
    if (e.target.dataset.ctF && ed) ed[e.target.dataset.ctF] = e.target.value;
    else if (e.target.matches('[data-ct-find]') && ed) { ed.find = e.target.value.trim(); fill(); }
    else if (e.target.matches('[data-ct-name]') && out) out.file = e.target.value;
  });
  page.addEventListener('change', (e) => { if (e.target.matches('[data-ct-with]') && out) { out.installers = e.target.checked; drawInstallers(); } });
  page.addEventListener('click', (e) => {
    const on = (s) => e.target.closest(s);
    if (on('[data-ct-leave]')) { go(); return; }
    if (on('[data-ct-save]')) { save(on('[data-ct-save]')); return; }
    if (on('[data-ct-export]')) { download(on('[data-ct-export]')); return; }
    if (on('[data-ct-again]')) { look(); return; }
    if (!ed || !$('ct-things')?.contains(e.target)) return;
    const ticked = R.grid.tick(e, $('ct-things'), 'ctpTick', ed.picks);
    if (ticked) { fill(); return; }
    const row = ticked === null && !on('button') && on('[data-ct-thing]');
    if (!row) return;
    const key = row.dataset.ctThing;
    if (ed.picks.has(key)) ed.picks.delete(key); else ed.picks.add(key);
    fill();
  });

  // --- Which of the three shows ---
  const showList = () => {
    ed = out = null;
    page.hidden = true;
    page.innerHTML = '';
    $('ct-list').hidden = false;
    drawList();
  };
  document.addEventListener('rabbidlab:show', async () => {
    if (!onPage()) {
      if (ed || out) showList();
      shut();
      return;
    }
    const [id, what] = at()[2];
    if (id === 'import') { // template-import.js
      ed = out = null;
      page.hidden = true;
      page.innerHTML = '';
      $('ct-list').hidden = true;
      shut();
      return;
    }
    if (!id) showList();
    else {
      shut();
      $('ct-list').hidden = true;
      page.hidden = false;
      R.skeleton(page, 'rows', 6);
    }
    try {
      await load();
    } catch (e) {
      if (id) R.oops(e); else say('ct-problem', e.message);
      return;
    }
    if (!onPage() || at()[2][0] !== id) return;
    if (!id) { drawList(); return; }
    const t = id === 'new' ? null : find(decodeURIComponent(id));
    if (!t && id !== 'new') {
      toast('That template no longer exists.', '', { tone: 'warn' });
      go();
      return;
    }
    if (t && what === 'export') {
      [ed, out] = [null, { t, file: t.name, installers: true, list: null, problem: '' }];
      drawExport();
    } else {
      [out, ed] = [null, { id: t?.id || null, was: t?.name || '', name: t?.name || '', about: t?.about || '', picks: new Set(t ? t.picks : data.things.map((x) => x.key)), find: '' }];
      drawEdit();
      if (!t) page.querySelector('[data-ct-f="name"]').focus({ preventScroll: true });
    }
    window.scrollTo(0, 0);
  });
  R.live({ page: () => onPage() && !out && at()[2][0] !== 'import', every: 15000, read: () => get('/api/templates'), now: () => data, areas: () => [ed ? $('ct-things') : $('ct-table')],
    draw: (got) => { data = got; if (ed) fill(); else { drawList(); const t = panel.is('templates') && find(panel.key); if (t) openOne(t); } } });
})();
