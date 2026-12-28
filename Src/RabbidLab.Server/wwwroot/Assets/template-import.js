// Settings, Company templates, Import (TemplateImport.cs): a file another company exported, compared with what is here. #settings/templates/import chooses the file, /import/<id> is the comparison
// and /import/<id>/settings asks for what is different at every company. The page is on the job page's frame (jobs.css); company-templates.js draws the list it is reached from.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, get, send, panel, toast, when, say, section, closeX } = R;

  const KINDS = { job: ['Job', 'history'], flow: ['Workflow', 'org'], script: ['Script', 'code'], app: ['Software package', 'box'], swgroup: ['Software group', 'folder'], setup: ['Setup', 'devices'],
    group: ['Device group', 'devices'], policy: ['Device policy', 'policy'], role: ['Role', 'shield'], alert: ['Alert type', 'bell'] };
  const STATES = { new: ['New', 'new'], diff: ['Different here', 'diff'], same: ['Already here', 'same'], busy: ['Importing', 'same'], done: ['Imported', 'done'], failed: ['Not imported', 'failed'] };
  const RANK = ['failed', 'diff', 'new', 'busy', 'done', 'same'];
  // What a company's directory has to answer, and the hint in the boxes that are typed in.
  const NEEDS_AD = ['newou', 'member', 'leavers', 'archive', 'moveou', 'groups', 'keep', 'people', 'like', 'choices', 'scope'];
  const HOLD = { archive: '\\\\FS01\\Archive$', home: '\\\\FS01\\Home$\\{Logon name}', company: 'Company name', ranges: '10.10.1.0/24, 10.10.2.0/24', share: '\\\\FS01\\Software' };
  const LATER = { image: 'Select it later under Imaging.', alerts: 'Select them later under Alert rules.' };
  const LEADS = { newou: 'Select the OU for new users.', leavers: 'Select the OU for offboarded users.', moveou: 'Select the OU that jobs move users to.', scope: 'Select an OU that the role works in.', choices: 'Select an OU to choose from in the job.' };
  const OFF = 'Jobs and workflows are off until you enable them.';

  const page = $('ti-page');
  let im = null; // the file as the server has it: its rows and questions
  let rank = new Map(); // each row's place, which stays while it is imported
  let picks = new Set();
  let answers = {}; // question: [answers]
  let lists = { places: [], groups: [], users: [] };
  let went = new Set(); // what is being imported: it says Importing from the first moment
  let up = null; // the file being sent: { name, at, xhr }
  let T = null;
  const at = () => R.where();
  const onPage = () => at()[0] === 'settings' && at()[1] === 'templates' && at()[2][0] === 'import' && has('templates.manage');
  const go = (rest = '') => { location.hash = `#settings/templates${rest}`; };
  const url = (rest = '') => `/api/templates/import/${im.id}${rest}`;
  const row = (key) => im?.rows.find((r) => r.key === key);
  const same = (a, b) => (a || '').toLowerCase() === (b || '').toLowerCase();
  const names = (keys) => {
    const xs = keys.map((k) => row(k)?.name).filter(Boolean);
    return xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} and ${xs.at(-1)}`;
  };
  const canPick = (r) => !im.running && ['new', 'diff', 'failed'].includes(r.state);

  // Everything that is imported for what is ticked, with what brings it: null for a tick, or the key that needs it.
  const going = () => {
    const got = new Map();
    const left = [...picks].map((k) => [k, null]);
    while (left.length) {
      const [key, why] = left.shift();
      const r = row(key);
      if (!r || got.has(key)) continue;
      got.set(key, why);
      left.push(...r.needs.filter((n) => row(n) && !row(n).here).map((n) => [n, key]));
    }
    return got;
  };
  const asked = () => {
    const keys = going();
    return im.asks.map((a) => ({ ...a, for: a.for.filter((k) => keys.has(k)), must: a.must.filter((k) => keys.has(k)) })).filter((a) => a.for.length);
  };

  const head = (title, back, buttons) => `<header class="jb-ehead"><div class="jb-etitle">${R.backLink(back, 'data-ti-back')}<h1>${esc(title)}</h1></div>`
    + `<div class="jb-ebtns">${buttons}</div></header><p class="hint problem" id="ti-problem" role="alert" hidden></p>`;
  const problem = (text) => {
    say('ti-problem', text);
    if (text) $('ti-problem')?.scrollIntoView({ block: 'center', behavior: 'smooth' });
  };

  // --- The file ---
  const drawDrop = () => {
    const box = page.querySelector('.ti-drop');
    if (!box) return;
    box.disabled = !!up;
    box.innerHTML = up ? `${svg('upload')}<b>${esc(up.name)}</b><progress max="100" value="${up.at}" aria-label="Upload"></progress><span>${up.at < 100 ? `Uploading, ${up.at}%` : 'Reading the file'}</span>`
      : `${svg('upload')}<b>Choose a file</b><span>or drop it here</span>`;
  };
  const drawChoose = () => {
    page.innerHTML = `${head('Import', 'Company templates', '<button type="button" data-ti-leave>Cancel</button>')}<p class="ti-lead">Choose a file that Company templates exported. You see what is in it before anything is imported.</p>`
      + '<button type="button" class="ti-drop"></button><input type="file" id="ti-file" accept=".rabbidlab" hidden>';
    drawDrop();
  };
  const upload = (file) => new Promise((ok, no) => {
    const x = new XMLHttpRequest();
    up = { name: file.name, at: 0, xhr: x };
    x.open('POST', '/api/templates/import');
    x.setRequestHeader('X-Rabbid-Lab', '1');
    x.setRequestHeader('Content-Type', 'application/octet-stream');
    for (const [k, v] of Object.entries(R.previewHeaders)) x.setRequestHeader(k, v);
    x.upload.onprogress = (e) => {
      if (!e.lengthComputable || !up) return;
      up.at = Math.floor((e.loaded * 100) / e.total);
      drawDrop();
    };
    x.onload = () => {
      let j = {};
      try { j = JSON.parse(x.responseText); } catch { /* not JSON */ }
      if (x.status >= 200 && x.status < 300) ok(j);
      else no(new Error(j.error || `Server returned HTTP ${x.status}.`));
    };
    x.onerror = () => no(new Error('The upload did not reach the server.'));
    x.onabort = () => no(Object.assign(new Error('Cancelled.'), { cancelled: true }));
    x.send(file);
  });
  const take = async (file) => {
    if (!file || up) return;
    problem('');
    try {
      const { id } = await upload(file);
      up = null;
      if (onPage()) go(`/import/${id}`);
    } catch (e) {
      up = null;
      drawDrop();
      if (!e.cancelled && onPage()) problem(e.message);
    }
  };

  // --- The comparison ---
  const says = (r, keys) => (keys.get(r.key) && r.state === 'new' ? `Imported too: ${row(keys.get(r.key)).name} needs it.` : r.what || '');
  let keysNow = new Map();
  const makeGrid = () => R.grid({
    el: () => $('ti-table'), key: 'template-import', sort: { key: 'state', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-ti-tick-all aria-label="Select all"></label>',
      cell: (r) => (canPick(r) ? `<label class="tk"><input type="checkbox" data-ti-tick="${esc(r.key)}" aria-label="Select ${esc(r.name)}"${picks.has(r.key) ? ' checked' : ''}></label>` : '') },
    cols: [
      { key: 'name', label: 'Name', w: 240, fixed: true, get: (r) => r.name, cell: (r) => `<div class="who"><span class="pic">${svg(KINDS[r.kind][1])}</span><b class="ell">${esc(r.name)}</b></div>` },
      { key: 'kind', label: 'Type', w: 130, on: true, get: (r) => KINDS[r.kind][0] },
      { key: 'state', label: 'Status', w: 130, on: true, get: (r) => rank.get(r.key), word: (r) => STATES[r.state][0], cell: (r) => `<span class="ti-st ${STATES[r.state][1]}">${STATES[r.state][0]}</span>` },
      { key: 'what', label: 'What is different', w: 430, on: true, nofilter: true, get: (r) => says(r, keysNow), cell: (r) => `<span class="ell">${esc(says(r, keysNow))}</span>` },
    ],
    row: (r) => ` data-ti-row="${esc(r.key)}" tabindex="0"`, rowClass: (r) => (picks.has(r.key) ? 'picked' : ''),
    empty: () => 'No matching items.', redraw: () => fill(),
  });
  let filter = null;
  const fill = () => {
    if (!im || !$('ti-table')) return;
    keysNow = going();
    filter.draw();
    T.tools($('ti-tools'), $('ti-rows'));
    T.draw(im.rows.filter(filter.test()));
    R.grid.ticks($('ti-table'), 'tiTick', picks);
    T.recount();
    const run = page.querySelector('[data-ti-go]');
    if (!im.running) run.disabled = !picks.size;
    page.querySelector('.jb-ebtns [data-ti-leave]').textContent = im.rows.some((r) => r.state === 'done') && !picks.size ? 'Close' : 'Cancel';
    say('ti-problem', im.running ? '' : im.problems.join(' '));
  };
  const drawCompare = () => {
    page.innerHTML = head(`Import ${im.name}`, 'Company templates', '<button type="button" data-ti-leave>Cancel</button><button type="button" class="primary" data-ti-go>Import selected</button>')
      + `<p class="ti-lead">${im.about ? `${esc(im.about)} ` : ''}Exported ${esc(when(im.made))}. Only what is selected is imported. ${OFF}</p>`
      + '<div id="ti-fbar"></div><div class="gcard ti-card"><div class="gbar"><div id="ti-tools"></div><span id="ti-rows"></span></div><div class="table adt drows" id="ti-table"></div></div>';
    T = makeGrid();
    filter = R.filter.bar({ el: $('ti-fbar'), store: 'rabbidlab.templateimport', key: 'import', grid: () => T, noun: 'items', rows: () => im?.rows || [], redraw: () => fill() });
    fill();
    if (im.running) R.doing(page.querySelector('[data-ti-go]'), 'Importing');
  };
  const settle = () => { rank = new Map(im.rows.map((r) => [r.key, RANK.indexOf(r.state)])); };
  const gone = () => {
    im = null;
    if (panel.is('template-import')) panel.close();
    toast('The file is no longer open.', 'Choose it again to import it.', { tone: 'warn' });
    if (onPage()) go('/import');
  };

  // --- One of them in the side panel ---
  const lines = (its, other, cls) => (its.length ? `<ul class="ti-lines ${cls}">${its.map((x) => `<li${other && !other.includes(x) ? ' class="x"' : ''}>${esc(x)}</li>`).join('')}</ul>` : '<p class="jb-more">Nothing set.</p>');
  const script = (text) => (text ? `<pre class="ti-code">${esc(text)}</pre>` : '');
  const openRow = async (key) => {
    const mine = im;
    let item;
    try { item = await get(url(`/item?key=${encodeURIComponent(key)}`)); } catch (e) { if (e.answer?.closed) gone(); else R.oops(e); return; }
    if (im !== mine || !onPage() || !page.querySelector('#ti-table')) return;
    const r = row(key);
    const two = item.here && r.state !== 'same' && r.state !== 'done';
    const needs = r.needs.map((n) => row(n)?.name).filter(Boolean);
    const pick = canPick(r) ? `<button type="button" class="${picks.has(key) ? '' : 'primary'}" data-ti-use="${esc(key)}">${r.here ? (picks.has(key) ? 'Keep the one here' : 'Use the one in the file') : picks.has(key) ? 'Do not import' : 'Import'}</button>` : '';
    const diffText = two && item.hereText !== item.fileText;
    panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic">${svg(KINDS[r.kind][1])}</span><div class="dw-name"><h2 id="dw-title">${esc(r.name)}</h2><p>${KINDS[r.kind][0]}</p></div>${closeX}</div>`
      + (pick ? `<div class="dw-bar">${pick}</div>` : '')
      + (r.state === 'failed' ? section('Not imported', `<p class="hint problem">${esc(r.what)}</p>`) : r.state === 'done' && r.what ? section('Left to do', `<p class="dw-how">${esc(r.what)}</p>`) : '')
      + (two ? section('Here now', lines(item.here, item.file, 'was') + (diffText ? script(item.hereText) : '')) + section('In the file', lines(item.file, item.here, 'is') + script(item.fileText))
        : section(r.here ? 'Here now' : 'In the file', lines(r.here ? item.here : item.file, null, '') + script(r.here ? item.hereText : item.fileText)))
      + (needs.length ? section('Needs', lines(needs, null, '')) : '');
    panel.open('template-import', key);
  };

  // --- What is different at every company ---
  const placeName = (dn) => lists.places.find((p) => same(p.dn, dn))?.path || dn;
  const nameOf = (v) => lists.groups.find((g) => same(g.dn, v))?.name || (lists.places.some((p) => same(p.dn, v)) ? placeName(v) : null) || lists.users.find((u) => same(u.username, v))?.name || v;
  const chips = (key) => (answers[key] || []).map((v) => `<span class="uchip pj-chip">${esc(nameOf(v))}<button type="button" class="icon" data-ti-off="${esc(key)}" data-v="${esc(v)}" aria-label="Remove ${esc(nameOf(v))}">${svg('x')}</button></span>`).join('');
  const ou = (key, first, now) => `<span class="ou-row"><select id="ti-ou-${key}" data-ti-ou="${key}" data-ou-lead="${esc(LEADS[key])}" aria-label="${esc(im.asks.find((a) => a.key === key).label)}"><option value="">${first}</option>`
    + `${lists.places.map((p) => `<option value="${esc(p.dn)}"${same(p.dn, now) ? ' selected' : ''}>${esc(p.path || p.name)}</option>`).join('')}</select><button type="button" data-browse-ou="ti-ou-${key}">${svg('folder')}Browse…</button></span>`;
  const find = (key, hold) => R.findadd.box(`data-ti-find="${key}"`, hold);
  const control = ({ key }) => {
    const its = answers[key] || [];
    if (NEEDS_AD.includes(key) && !im.ad) return '<p class="jb-more">Active Directory is not connected here.</p>';
    if (['newou', 'leavers', 'moveou'].includes(key)) return ou(key, 'Not set', its[0]);
    if (key === 'scope') return `${its.length ? `<div class="pj-chips">${chips(key)}</div>` : ''}${ou(key, 'Add an OU', '')}`;
    if (key === 'choices') return `${its.length ? `<div class="pj-chips">${chips(key)}</div>` : ''}${ou(key, 'Add an OU', '')}${find(key, 'Add a group by name')}`;
    if (['member', 'groups', 'keep'].includes(key)) return `<div class="pj-chips">${chips(key)}${find(key, 'Add a group by name')}</div>`;
    if (key === 'people') return `<div class="pj-chips">${chips(key)}${find(key, 'Add a user by name')}</div>`;
    if (key === 'like') return `<div class="pj-chips">${its.length ? chips(key) : find(key, 'Find a user by name')}</div>`;
    if (key === 'image') {
      return im.images.length ? `<select data-ti-image aria-label="Windows image to install"><option value="">Not set</option>${im.images.map((i) => `<option value="${esc(i.id)}"${i.id === its[0] ? ' selected' : ''}>${esc(i.name)}</option>`).join('')}</select>`
        : '<p class="jb-more">There are no Windows images here yet.</p>';
    }
    if (key === 'alerts') {
      return im.channels.length ? im.channels.map((c) => `<label class="ti-tick"><input type="checkbox" data-ti-channel="${esc(c.id)}"${its.includes(c.id) ? ' checked' : ''}><span>${esc(c.name)}</span></label>`).join('')
        : '<p class="jb-more">There are no notifications here yet.</p>';
    }
    return `<input data-ti-text="${key}" value="${esc(its.join(', '))}" placeholder="${esc(HOLD[key] || '')}" maxlength="400" autocomplete="off" spellcheck="false" aria-label="${esc(im.asks.find((a) => a.key === key).label)}">`;
  };
  const about = (a) => `Used by ${names(a.for)}.${a.must.length ? ` Without it, ${names(a.must)} ${a.must.length === 1 ? 'is' : 'are'} not imported.` : a.key === 'people' ? ' Where a job takes one person, it is the first.' : LATER[a.key] ? ` ${LATER[a.key]}` : ''}`;
  const drawAnswer = (key) => {
    const slot = page.querySelector(`[data-ti-ask="${key}"]`);
    if (slot) slot.innerHTML = control({ key });
  };
  const drawSettings = () => {
    page.innerHTML = head('Settings for this company', `Import ${im.name}`, '<button type="button" data-ti-back>Back</button><button type="button" class="primary" data-ti-run>Import</button>')
      + '<p class="ti-lead">These are different at every company, so the file does not have them. You can leave one empty and fill it in later, unless something needs it to be imported.</p>'
      + `<section class="jb-part ti-asks">${asked().map((a) => `<div class="ti-ask"><span><b>${esc(a.label)}</b><small>${esc(about(a))}</small></span><div data-ti-ask="${a.key}">${control(a)}</div></div>`).join('')}</section>`;
  };
  const openSettings = async () => {
    if (im.ad && asked().some((a) => NEEDS_AD.includes(a.key))) {
      R.skeleton(page, 'rows', 4);
      const list = (from, its) => R.keep(from, 60000).then(its).catch(() => []);
      const [places, groups, users] = await Promise.all([list('/api/ad/places', (x) => x.filter((p) => !p.fixed)), list('/api/ad/groups', (x) => x), list('/api/ad/users', (x) => x.users.filter((u) => !u.service))]);
      lists = { places, groups, users };
    }
    if (im && onPage() && at()[2][2] === 'settings') drawSettings();
  };

  // --- The import ---
  const run = async (button) => {
    const mine = im;
    problem('');
    R.doing(button, 'Importing');
    const its = Object.fromEntries(asked().map((a) => [a.key, answers[a.key] || []]).filter(([, v]) => v.length));
    try {
      await R.devices.confirmed(() => send(url('/run'), { picks: [...picks], answers: its }));
      if (im !== mine) return;
      went = new Set(going().keys());
      picks = new Set();
      if (panel.is('template-import')) panel.close();
      settle();
      im.running = true;
      wait();
      if (at()[2][2]) go(`/import/${im.id}`);
      else { fill(); follow(); }
    } catch (e) {
      R.doing(button);
      if (e.answer?.closed) gone();
      else if (!e.cancelled && im === mine) problem(e.message);
    }
  };
  const wait = () => { if (im.running) im.rows.filter((r) => went.has(r.key) && ['new', 'diff'].includes(r.state)).forEach((r) => { r.state = 'busy'; }); };
  let following = false;
  // Reads how far it is until it is done, also when another page is open.
  const follow = async () => {
    if (following) return;
    following = true;
    const mine = im;
    let misses = 0;
    while (im === mine || im?.id === mine.id) {
      await new Promise((ok) => { setTimeout(ok, 500); });
      try {
        const got = await get(url());
        misses = 0;
        im = got;
        wait();
      } catch (e) {
        if (e.answer?.closed) { gone(); break; }
        if ((misses += 1) > 20) break;
        continue;
      }
      fill();
      if (!im.running) {
        const button = page.querySelector('[data-ti-go]');
        if (button) { R.doing(button); fill(); }
        const failed = im.rows.filter((r) => r.state === 'failed');
        if (failed.length || im.problems.length) toast(`Not everything in ${im.name} was imported.`, failed.length ? `${failed[0].name}: ${failed[0].what}` : im.problems[0], { tone: 'warn' });
        else toast(`${im.name} was imported.`, `${OFF} What you did not select is as it was.`);
        break;
      }
    }
    following = false;
  };
  const shut = () => {
    if (im && !im.running) send(url('/close')).catch(() => {});
    im = null;
  };

  // --- Clicks ---
  page.addEventListener('click', (e) => {
    const on = (s) => e.target.closest(s);
    if (on('[data-ti-leave]') || (on('[data-ti-back]') && at()[2][2] !== 'settings')) {
      up?.xhr.abort();
      if (panel.is('template-import')) panel.close();
      shut();
      go();
      return;
    }
    if (on('[data-ti-back]')) { go(`/import/${im.id}`); return; }
    if (on('.ti-drop')) { $('ti-file').click(); return; }
    if (on('[data-ti-go]')) { if (asked().length) go(`/import/${im.id}/settings`); else run(on('[data-ti-go]')); return; }
    if (on('[data-ti-run]')) { run(on('[data-ti-run]')); return; }
    const off = on('[data-ti-off]');
    if (off) {
      const key = off.dataset.tiOff;
      answers[key] = answers[key].filter((v) => v !== off.dataset.v);
      drawAnswer(key);
      return;
    }
    if (!$('ti-table')?.contains(e.target)) return;
    const ticked = R.grid.tick(e, $('ti-table'), 'tiTick', picks);
    if (ticked !== null) {
      if (ticked) { fill(); if (panel.is('template-import')) openRow(panel.key); }
      return;
    }
    const key = on('[data-ti-row]')?.dataset.tiRow;
    if (!key) return;
    if (panel.shows('template-import', key)) panel.close(); else openRow(key);
  });
  page.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-ti-row]')) openRow(e.target.dataset.tiRow); });
  panel.el.addEventListener('click', (e) => {
    const b = e.target.closest('[data-ti-use]');
    if (!b || !im || !panel.is('template-import')) return;
    const key = b.dataset.tiUse;
    if (picks.has(key)) picks.delete(key); else picks.add(key);
    fill();
    openRow(key);
  });
  page.addEventListener('input', (e) => {
    const key = e.target.dataset.tiText;
    if (key) answers[key] = (key === 'ranges' ? e.target.value.split(/[,;\s]+/) : [e.target.value]).map((x) => x.trim()).filter(Boolean);
  });
  page.addEventListener('change', (e) => {
    const t = e.target;
    if (t.id === 'ti-file') { const [file] = t.files; t.value = ''; take(file); return; }
    if (t.dataset.tiOu) {
      const key = t.dataset.tiOu;
      if (['scope', 'choices'].includes(key)) {
        if (t.value && !(answers[key] || []).includes(t.value)) answers[key] = [...(answers[key] || []), t.value];
        drawAnswer(key);
      } else answers[key] = t.value ? [t.value] : [];
    } else if (t.matches('[data-ti-image]')) answers.image = t.value ? [t.value] : [];
    else if (t.dataset.tiChannel) answers.alerts = [...page.querySelectorAll('[data-ti-channel]:checked')].map((x) => x.dataset.tiChannel);
  });
  const boxAt = () => document.activeElement?.dataset.tiFind || '';
  R.findadd.on(page, '[data-ti-find]', {
    items: () => {
      const has2 = (v) => (answers[boxAt()] || []).some((x) => same(x, v));
      return ['people', 'like'].includes(boxAt()) ? lists.users.map((u) => ({ id: u.username, icon: 'user', name: u.name || u.username, sub: u.username, also: u.username, off: has2(u.username) ? 'Added' : '' }))
        : lists.groups.map((g) => ({ id: g.dn, icon: 'users', name: g.name, sub: g.description || '', off: has2(g.dn) ? 'Added' : '' }));
    },
    pick: (x) => {
      const key = boxAt();
      answers[key] = [...(answers[key] || []), x.id];
      drawAnswer(key);
      setTimeout(() => page.querySelector(`[data-ti-find="${key}"]`)?.focus());
    },
    none: (q) => (['people', 'like'].includes(boxAt()) ? `No user matches “${q}”.` : `No group matches “${q}”.`),
  });
  page.addEventListener('dragover', (e) => {
    if (!page.querySelector('.ti-drop')) return;
    e.preventDefault();
    page.querySelector('.ti-drop').classList.add('over');
  });
  page.addEventListener('dragleave', (e) => { if (!page.contains(e.relatedTarget)) page.querySelector('.ti-drop')?.classList.remove('over'); });
  page.addEventListener('drop', (e) => {
    const box = page.querySelector('.ti-drop');
    if (!box) return;
    e.preventDefault();
    box.classList.remove('over');
    take(e.dataTransfer.files[0]);
  });

  // --- Which of the three shows ---
  document.addEventListener('rabbidlab:show', async () => {
    if (!onPage()) {
      if (!page.hidden) {
        page.hidden = true;
        page.innerHTML = '';
        if (panel.is('template-import')) panel.close();
        // Once it is imported, the file is not needed any more.
        if (im && !picks.size && im.rows.some((r) => r.state === 'done')) shut();
      }
      return;
    }
    const [, id, what] = at()[2];
    page.hidden = false;
    window.scrollTo(0, 0);
    if (!id) { drawChoose(); return; }
    if (panel.is('template-import')) panel.close();
    if (im?.id !== id) {
      R.skeleton(page, 'rows', 6);
      try { im = await get(`/api/templates/import/${encodeURIComponent(id)}`); } catch (e) { if (e.answer?.closed) gone(); else R.oops(e); return; }
      if (!onPage() || at()[2][1] !== id) return;
      picks = new Set(im.rows.filter((r) => r.state === 'new').map((r) => r.key));
      answers = {};
      settle();
    }
    if (what === 'settings' && !im.running && picks.size && asked().length) { openSettings(); return; }
    if (what) { go(`/import/${id}`); return; }
    drawCompare();
    if (im.running) follow();
  });
  // Something made or changed here meanwhile changes how it compares.
  R.live({ page: () => onPage() && !!im && !im.running && !at()[2][2], every: 20000, read: () => get(url()), now: () => im, areas: () => [$('ti-table')],
    draw: (got) => { im = got; [...picks].filter((k) => !row(k) || !canPick(row(k))).forEach((k) => picks.delete(k)); settle(); fill(); } });
})();
