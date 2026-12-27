// Workflows for computers (Workflows.cs): what starts one, on which computers, and the jobs it runs there. They are in the list on the Workflows page (automation.js), with a side panel.
// #workflows/new and #workflows/<id> are a workflow's own page, for computers and for people (person-jobs.js), laid out as a job's is (jobs.js). Its jobs decide which it is for, and the steps are in
// the jobs. For computers, changes are a draft until they are published.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, none, badge, listed, when, BRAKE } = R;

  const WHEN = [['approved', 'A new computer is approved'], ['online', 'A computer comes online'], ['updates', 'A computer is missing Windows updates'], ['restart', 'A computer has a restart pending'],
    ['disk', 'Low free space on C:']];
  const whenText = (w) => (w.when === 'disk' ? `Free space on C: below ${w.below}%` : WHEN.find(([k]) => k === w.when)?.[1] || w.when);
  const jobName = (j) => j.name || '(deleted job)';
  const changes = (n) => count(n, 'change');

  let flows = null; // /api/devices/workflows
  let problem = '';
  const flowOf = (id) => (flows || []).find((w) => w.id === id);
  const load = async () => {
    try {
      flows = await get('/api/devices/workflows');
      problem = '';
    } catch (e) {
      problem = e.message;
      flows ||= [];
      throw e;
    }
  };
  // Reads them again, and has the list drawn and the open one's panel with it.
  const again = async () => {
    await load();
    document.dispatchEvent(new CustomEvent('rabbidlab:devlist', { detail: 'flows' }));
    if (panel.is('workflow')) {
      if (flowOf(panel.key)) openFlow(flowOf(panel.key));
      else panel.close();
    }
  };

  // --- The side panel ---
  const openFlow = (w) => {
    const seesJobs = has('jobs.view') || has('jobs.manage');
    const row = (label, words, icon) => `<div class="mrow"><span class="pic small">${svg(icon)}</span><div class="two"><small>${esc(label)}</small><b>${esc(words)}</b></div></div>`;
    const job = (j) => `<div class="mrow${seesJobs && j.name ? ' acc-row' : ''}" data-wp-job="${esc(j.id)}"><span class="pic small">${svg('history')}</span><div class="two"><b>${esc(jobName(j))}</b><small>${esc(j.steps.join(' → '))}</small></div>${seesJobs && j.name ? svg('right', 'acc-go') : ''}</div>`;
    const starts = (x) => `<div class="dw-list fl-view">${row('Starts when', whenText(x), 'clock')}${row('Computers', x.where, 'devices')}</div>`;
    const jobs = (x) => `<div class="dw-list wf-jobs">${x.jobs.map(job).join('')}</div>`;
    const publish = `<button type="button" class="small primary" data-wp-publish>${svg('upload')}Publish</button>`;
    panel.body.innerHTML = head('org', w.draft?.name || w.name, whenText(w))
      + `<div class="dw-bar">${R.editButton('data-wp-edit')}${qa('data-wp-toggle', 'power', w.on ? 'Disable' : 'Enable')}${w.unpublished ? '' : qa('data-wp-run', 'play', 'Run now')}${qa('data-wp-del', 'trash', 'Delete')}</div>`
      + (w.about ? `<p class="dw-how">${esc(w.about)}</p>` : '')
      + strip([['Starts when', esc(whenText(w))], ['Computers', esc(w.where)], ['Status', w.unpublished ? badge('Not published', 'grey') : badge(w.on ? 'Enabled' : 'Disabled', w.on ? 'green' : 'grey')]])
      + (w.unpublished ? section('Not published', `<p class="dw-how">It does not run until you publish it.</p><div class="seat-acts">${publish}</div>`)
        : w.draft ? section(`Draft: ${changes(w.draft.changes)}`, `<p class="dw-how">Saved ${esc(when(w.draft.changed))}${w.draft.by ? ` by ${esc(w.draft.by)}` : ''}. Computers run what is published until the draft is published.</p>`
          + `${starts(w.draft)}${jobs(w.draft)}<div class="seat-acts">${publish}<button type="button" class="small" data-wp-discard>${svg('x')}Discard the draft</button></div>`) : '')
      + section(`${w.draft ? 'Published jobs' : 'Jobs'} <small>${w.jobs.length}</small>`, jobs(w))
      + section('Last run', w.lastRun ? `<ul class="does"><li><b>When</b><span>${esc(when(w.lastRun))}</span></li></ul>${w.lastJobRun ? `<div class="seat-acts"><button type="button" class="small" data-wp-last>${svg('list')}Open in Queue</button></div>` : ''}` : none('Not run yet.'))
      + section('Modified', `<ul class="does"><li><b>When</b><span>${esc(when(w.changed))}</span></li>${w.by ? `<li><b>By</b><span>${esc(w.by)}</span></li>` : ''}</ul>`);
    panel.open('workflow', w.id);
  };
  // From the Queue, and from a job's side panel: the workflow on its own page, open in the panel.
  const show = async (id) => {
    location.hash = '#workflows';
    try {
      await again();
      if (flowOf(id)) openFlow(flowOf(id));
    } catch (e) {
      oops(e);
    }
  };

  // --- Doing things to them ---
  // Publishing or enabling one that reimages says so first: from then on it erases by itself.
  const askErase = (title, erases, button, go) => (erases ? sure(title, 'It reimages the computers it runs on. Their disks are erased each time it starts.', button, go) : go());
  const turn = async (ids, on) => {
    for (const id of ids) await send(`/api/devices/workflows/${id}/on`, { on });
    await again();
  };
  const del = async (ids) => {
    for (const id of ids) await send(`/api/devices/workflows/${id}/delete`);
    await again();
  };
  // A workflow or its draft, as the server takes it.
  const formOf = (w, x = w) => ({ id: w.id, name: x.name, about: x.about || '', on: w.on, when: x.when, below: x.below, jobs: x.jobs.map((j) => j.id), all: x.all, groups: [...x.groups], clients: [...x.clients], if: x.if, ifText: x.ifText || '' });
  const publishFlow = (w) => {
    const d = w.draft || w;
    askErase(`Publish ${d.name}?`, d.reimages && w.on, 'Publish', async () => {
      try {
        await send('/api/devices/workflows', { ...formOf(w, d), publish: true });
        await again();
        toast('Workflow published.', w.on ? 'Computers run it from its next trigger.' : 'It is disabled and does not run until it is enabled.');
      } catch (e) {
        oops(e);
      }
    });
  };
  // One that reimages more than a few computers comes back with how many, to be typed.
  const runFlow = (w, erased = 0) => sure(`Run ${w.name} now?`, `It runs ${listed(w.jobs.map(jobName))} on every computer that can start it: ${w.where}. ${w.reimages ? `${erased ? count(erased, 'computer is', 'computers are') : 'They are'} reimaged, and their disks erased. ` : ''}`
    + 'Computers that are off run it when they are back online, within a day.', 'Run now', async () => {
    try {
      const made = await send(`/api/devices/workflows/${w.id}/run`, { count: erased || null });
      toast('Workflow started.', `On ${count(made.computers, 'computer')}.`, { action: { label: 'Queue', run: () => R.queue.open(`run:${made.id}`) } });
      await again();
    } catch (e) {
      if (e.answer?.count) runFlow(w, e.answer.count);
      else oops(e);
    }
  }, { type: erased > BRAKE ? String(erased) : '' });

  panel.body.addEventListener('click', async (e) => {
    if (!panel.is('workflow')) return;
    const w = flowOf(panel.key);
    const on = (what) => e.target.closest(`[data-wp-${what}]`);
    if (!w) return;
    try {
      if (on('edit')) edit(w.id);
      else if (on('publish')) publishFlow(w);
      else if (on('run')) runFlow(w);
      else if (on('last')) R.queue.open(`run:${w.lastJobRun}`);
      else if (on('job')?.classList.contains('acc-row')) R.jobs.open(on('job').dataset.wpJob);
      else if (on('toggle')) {
        askErase(`Enable ${w.name}?`, !w.on && w.reimages, 'Enable', () => turn([w.id], !w.on).then(() => toast(w.on ? 'Workflow disabled.' : 'Workflow enabled.', w.name)).catch(oops));
      } else if (on('discard')) {
        sure(`Discard the draft of ${w.name}?`, `Its ${changes(w.draft.changes)} ${w.draft.changes === 1 ? 'is' : 'are'} lost. Computers keep running what is published.`, 'Discard',
          () => send(`/api/devices/workflows/${w.id}/discard`).then(again).then(() => toast('Draft discarded.', w.name)).catch(oops));
      } else if (on('del')) {
        sure(`Delete ${w.name}?`, 'The workflow no longer runs. Its jobs stay in Jobs, and what it ran stays in the Queue.', 'Delete', () => del([w.id]).then(() => toast('Workflow deleted.', w.name)).catch(oops));
      }
    } catch (err) {
      oops(err);
    }
  });

  // --- A workflow's own page, for computers and for people ---
  let catalog = null; // /api/devices/workflows/catalog
  // The workflow on the page: { flow (as formOf, with its jobs as { id, days }), was (its name before), named (a name was typed), adding and picking (the open Add list) }
  let ed = null;
  let kept = null; // the page as it was left, while one of its jobs is open on the job's page
  const page = $('wf-edit');
  const places = R.places(() => catalog);
  const P = () => R.personJobs;
  const PEOPLE = ['last', 'first', 'hand']; // what starts one for people
  const forPeople = (when) => PEOPLE.includes(when);
  const people = () => forPeople(ed.flow.when);
  // The jobs that can be added, of both kinds in one shape.
  const pcJobs = () => (catalog?.jobs || []).map((j) => ({ ...j, person: false }));
  const personJobs = () => (has('ad.workflows') && P().listed() || []).map((j) => ({ ...j, person: true, steps: j.steps.map((s) => ({ kind: s.kind, title: s.label })) }));
  const jobOf = (id) => pcJobs().find((j) => j.id === id) || personJobs().find((j) => j.id === id);
  const jobsOf = (f) => f.jobs.map((x) => jobOf(x.id)).filter(Boolean);
  // What it can be for: what its jobs work on, once it has one. Before that, whatever the person may make.
  const kinds = () => (ed.flow.id || ed.flow.jobs.length ? [people()] : [has('seats.workflows') ? false : null, has('ad.workflows') ? true : null].filter((x) => x !== null));
  const erasing = () => jobsOf(ed.flow).filter((j) => j.reimages);
  const edit = (id) => { location.hash = `#workflows/${id}`; };

  // Named after its jobs until a name is typed. A number goes after it when another workflow has the name.
  const named = () => {
    if (ed.named) return;
    const base = listed(jobsOf(ed.flow).map((j) => j.name)).slice(0, 74);
    const taken = new Set([...(flows || []), ...R.flows.all()].filter((w) => w.id !== ed.flow.id).map((w) => w.name.toLowerCase()));
    ed.flow.name = base;
    for (let n = 2; base && taken.has(ed.flow.name.toLowerCase()); n++) ed.flow.name = `${base} (${n})`;
    page.querySelector('[data-wp-f="name"]').value = ed.flow.name;
  };
  // What is still missing before it can be saved, in words. A list with nothing in it yet says so itself.
  const missing = () => {
    const f = ed.flow;
    if (!f.jobs.length) return '';
    if (f.jobs.some((x) => !jobOf(x.id))) return 'Remove the deleted job.';
    if (people()) {
      const making = jobsOf(f).filter((j) => j.makes);
      if (making.length > 1) return 'Only one of its jobs can create the user.';
      if (making.length && !jobOf(f.jobs[0].id).makes) return `${making[0].name} creates the user, so it has to be the first job.`;
      return !making.length && f.when === 'first' ? 'Its first job has to create the user.' : '';
    }
    const erases = erasing();
    if (erases.length > 1) return 'Only one of its jobs can reimage computers.';
    if (erases.length && f.when !== 'approved') return `${erases[0].name} can only start when a computer is approved.`;
    return places.unmet(f) || (places.of(f).length ? '' : 'Add computers or groups.');
  };

  // A job's row. For people it also has its day, and it moves only among the jobs of that day.
  const jobRow = (x, i, all) => {
    const j = jobOf(x.id);
    const name = j?.name || 'This job was deleted, or your roles cannot run it';
    const day = !people() ? '' : `<select data-wp-day="${i}" aria-label="Day">${[...new Set([...P().DAYS, x.days])].sort((a, b) => a - b).map((n) => `<option value="${n}"${n === x.days ? ' selected' : ''}>${esc(P().dayWords(n, ed.flow.when))}</option>`).join('')}</select>`;
    const moves = (to) => !!all[to] && (!people() || all[to].days === x.days);
    return `<li class="jb-step wp-job${day ? ' wp-day' : ''}"><span class="jb-n">${i + 1}</span><span class="jb-sic">${svg('history')}</span><div class="wp-jb"><b>${esc(name)}</b><small>${esc((j?.steps || []).map((s) => s.title).join(' → '))}</small></div>${day}`
      + (j && has(j.person ? 'ad.workflows' : 'jobs.manage') ? `<button type="button" class="small" data-wp-open="${esc(x.id)}">Open job</button>` : '<i></i>')
      + `<span class="jb-mv"><button type="button" data-wp-mv="${i}.-1" aria-label="Move up" data-tip="Move up"${moves(i - 1) ? '' : ' disabled'}>${svg('arrow-up')}</button>`
      + `<button type="button" data-wp-mv="${i}.1" aria-label="Move down" data-tip="Move down"${moves(i + 1) ? '' : ' disabled'}>${svg('arrow-down')}</button></span>`
      + `<button type="button" class="icon" data-wp-x="${i}" aria-label="Remove ${esc(name)}" data-tip="Remove">${svg('x')}</button></li>`;
  };
  // Add a job: the jobs of the kind it is for, or of both kinds while it has none.
  const jobOffers = (text) => {
    const q = text.trim().toLowerCase();
    const both = kinds().length > 1;
    const groups = kinds().map((person) => ({ person, jobs: (person ? personJobs() : pcJobs()).filter((j) => `${j.name} ${j.about || ''} ${j.steps.map((s) => s.title).join(' ')}`.toLowerCase().includes(q)).sort((a, b) => a.name.localeCompare(b.name)) }));
    const own = q ? '' : kinds().filter((person) => has(person ? 'ad.workflows' : 'jobs.manage')).map((person) => `<button type="button" class="jb-ci" data-wp-new="${person ? 'person' : ''}">${svg('plus')}<span><b>${both ? `New job for ${person ? 'a person' : 'computers'}…` : 'New job…'}</b>`
      + '<small>Make one now, then come back here.</small></span><i></i></button>').join('');
    const line = (j) => {
      const inIt = ed.flow.jobs.some((x) => x.id === j.id);
      return `<button type="button" class="jb-ci${inIt ? ' in' : ''}" data-wp-add="${esc(j.id)}">${svg(j.person ? 'user' : 'monitor')}<span><b>${esc(j.name)}</b><small>${esc(j.steps.map((s) => s.title).join(' → '))}</small></span>${inIt ? svg('check', 'jb-cck') : '<i></i>'}</button>`;
    };
    const found = groups.filter((g) => g.jobs.length);
    return own + found.map((g) => (both ? `<p class="jb-cg">${g.person ? 'For a person' : 'For computers'}</p>` : '') + g.jobs.map(line).join('')).join('')
      + (found.length ? '' : `<p class="jb-cnone">${q ? `No jobs match “${esc(text.trim())}”.` : 'There are no jobs your roles can run yet.'}</p>`);
  };
  const startPart = (f) => {
    const making = jobsOf(f).some((j) => j.makes);
    const list = (person) => (person ? PEOPLE.map((k) => [k, P().START[k].text]) : WHEN).map(([k, label]) => `<option value="${k}"${k === f.when ? ' selected' : ''}${person && f.jobs.length && making !== (k === 'first') ? ' disabled' : ''}>${esc(label)}</option>`).join('');
    return `<div class="jb-sentence"><select data-wp-f="when" aria-label="Starts when">${kinds().length > 1 ? kinds().map((person) => `<optgroup label="${person ? 'People' : 'Computers'}">${list(person)}</optgroup>`).join('') : list(people())}</select>`
      + `${f.when === 'disk' ? `<span>below</span><input type="number" data-wp-f="below" class="jb-times" value="${esc(f.below)}" min="1" max="90" aria-label="Percent free"><span>% free</span>` : ''}</div>`;
  };
  // What its jobs ask for, once each.
  const asksPart = (f) => {
    const fields = new Map(jobsOf(f).flatMap((j) => j.fields).map((x) => [x.label.toLowerCase(), x]));
    return fields.size ? `<div class="jb-next wp-asks">${[...fields.values()].map((x) => `<b>${esc(x.label)}</b>`).join('')}</div>` : `<p class="jb-none">${f.jobs.length ? 'Nothing but the user.' : 'Add a job to see what it asks for.'}</p>`;
  };
  // At the side: the computers that can start it, and a run job by job.
  const whoCard = (f) => {
    if (people()) return `<p class="jb-more">${f.when === 'first' ? 'A new user, made by its first job.' : 'A user, selected when it starts.'}</p>`;
    const all = places.on(f);
    const erases = erasing().length > 0;
    const list = erases ? all.filter((c) => !c.never) : all;
    const left = all.length - list.length;
    return places.card(list) + (list.length ? '' : `<p class="jb-more">${places.of(f).length ? 'No computer matches yet.' : 'Add computers to see them here.'}</p>`)
      + (f.when === 'approved' ? `<p class="jb-note">${svg('info')}<span>Computers approved from now on start it. The ones listed only run it with Run now.</span></p>` : '')
      + (left ? `<p class="jb-note">${svg('info')}<span>${esc(count(left, 'server is', 'servers are'))} not reimaged.</span></p>` : '')
      + (erases ? `<p class="jb-note warn">${svg('alert')}<span>Their disks are erased each time it starts.</span></p>` : '');
  };
  const timeline = (f) => {
    if (!jobsOf(f).length) return '<p class="jb-more">Add a job to see a run.</p>';
    // For people, the days as they would fall if it started today.
    const day = (n) => new Date(Date.now() + n * 86400000).toLocaleDateString([], { month: 'short', day: 'numeric' });
    if (people()) return `<ol class="jb-tl">${f.jobs.map((x) => `<li><span class="jb-tt">${x.days ? esc(day(x.days)) : 'Today'}</span><b>${esc(jobOf(x.id)?.name || '(deleted job)')}</b><small>${esc(P().dayWords(x.days, f.when))}</small></li>`).join('')}</ol>`;
    const steps = jobsOf(f).flatMap((j) => j.steps);
    return `<ol class="jb-tl"><li><span class="jb-tt">Start</span><b>${esc(whenText(f))}</b></li>${steps.map((s) => `<li><span class="jb-tt">then</span><b>${esc(s.title)}</b><small>${esc(R.jobs.howLong(s.minutes))}</small>${svg(R.jobs.icon(s.kind) || 'history')}</li>`).join('')}`
      + '<li class="end"><span class="jb-tt"></span><b>Done</b></li></ol>';
  };

  const part = (n, title, body, about = '', right = '') => `<section class="jb-part"><div class="jb-ph"><h3><i>${n}</i>${title}</h3>${right}</div>${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const drawPage = () => {
    const f = ed.flow;
    ed.drawn = people();
    page.innerHTML = `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-wp-leave>${svg('back')}Workflows</button><h1>${esc(f.id ? `Edit ${ed.was}` : 'New workflow')}</h1></div>`
      + `<div class="jb-ebtns"><span class="so-need" data-wp-slot="need"></span><label class="jb-on"><input type="checkbox" data-wp-f="on"${f.on ? ' checked' : ''}>Enabled</label><button type="button" data-wp-leave>Cancel</button>`
      + `${people() ? '<button type="button" class="primary" data-wp-save="publish">Save</button>' : '<button type="button" data-wp-save="draft">Save draft</button><button type="button" class="primary" data-wp-save="publish">Publish</button>'}</div></header>`
      + '<div class="jb-epage"><div class="jb-emain">'
      + part(1, 'General', `<div class="jb-name"><input data-wp-f="name" value="${esc(f.name)}" maxlength="80" placeholder="Name (the job names if left empty)" autocomplete="off" spellcheck="false" aria-label="Name">`
        + `<textarea data-wp-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(f.about)}</textarea></div>`)
      + part(2, 'Starts when', '<div data-wp-slot="when"></div>')
      + (people() ? part(3, 'Asks for', '<div data-wp-slot="asks"></div>', 'Filled in when it starts. Each field is set in its job.')
        : part(3, 'Computers', '<ol class="jb-steps" data-wp-slot="pcs"></ol><div data-wp-slot="if"></div>', 'Only these computers can start it. It runs on the computer that started it, not on the others.', '<div class="jb-addw" data-wp-slot="addpc"></div>'))
      + part(4, 'Jobs', '<ol class="jb-steps" data-wp-slot="jobs"></ol>', people() ? 'Each job runs on its day, at the same time. If one fails, the ones after it wait until you retry it or mark it as resolved.'
        : 'Jobs run in order on that computer. If one fails, the ones after it do not run. The computers and schedule set in a job are not used here.', '<div class="jb-addw" data-wp-slot="add"></div>')
      + `</div><aside class="jb-eside"><div class="jb-card"><p class="jb-ch">${people() ? 'Runs on' : 'Can start it'}</p><div class="wp-who" data-wp-slot="who"></div></div>`
      + `<div class="jb-card"><p class="jb-ch">${people() ? 'If it starts today' : 'Timeline'}</p><div data-wp-slot="timeline"></div></div></aside></div>`;
    fill();
  };
  // Draws the parts that follow from what is picked: all of them, only the Add lists ('add'), or only the side and the buttons ('side').
  // An open Add list stays as it is while something in it is added.
  const fill = (only = '') => {
    if (ed.drawn !== people()) { drawPage(); return; } // the first job, or what starts it, decided the other kind
    const f = ed.flow;
    const put = (slot, html) => { page.querySelector(`[data-wp-slot="${slot}"]`).innerHTML = html; };
    if (only === 'add') {
      if (!people()) put('addpc', places.button(f, ed.picking));
      put('add', `<button type="button" class="jb-add" data-wp-adding aria-expanded="${ed.adding}">${svg('plus')}Add a job</button>`
        + (ed.adding ? `<div class="jb-menu"><label class="jb-find">${svg('search')}<input data-wp-find placeholder="Find a job" autocomplete="off" spellcheck="false" aria-label="Find a job"></label><div class="jb-clist" data-wp-slot="offers">${jobOffers('')}</div></div>` : ''));
      page.querySelector('[data-pl-find], [data-wp-find]')?.focus({ preventScroll: true });
      return;
    }
    if (!only) {
      put('when', startPart(f));
      if (people()) put('asks', asksPart(f));
      else {
        put('pcs', places.lines(f));
        put('if', places.condition(f));
      }
      put('jobs', f.jobs.map(jobRow).join('') || '<li class="jb-none">No jobs yet. Add a job, at the top right.</li>');
      if (!page.querySelector('[data-wp-adding]')) fill('add');
      if (ed.picking) page.querySelector('[data-pl-list]').innerHTML = places.offers(f, page.querySelector('[data-pl-find]').value);
    }
    put('who', whoCard(f));
    put('timeline', timeline(f));
    const unset = missing();
    put('need', esc(unset));
    page.querySelectorAll('[data-wp-save]').forEach((b) => { b.disabled = !!unset || !f.jobs.length || !f.name.trim(); });
  };
  const closeLists = () => {
    ed.adding = ed.picking = false;
    fill('add');
  };
  const leave = () => {
    ed = null;
    location.hash = '#workflows';
  };
  // Adds a job at the end of its day. The first one decides what the workflow is for, and one that creates the user goes first and starts it with a new user.
  const addJob = (id, f = ed.flow) => {
    const j = jobOf(id);
    if (!j || f.jobs.some((x) => x.id === id)) return;
    if (!f.jobs.length && j.person !== forPeople(f.when)) f.when = j.person ? 'hand' : 'approved';
    if (j.makes) {
      f.when = 'first';
      f.jobs.unshift({ id, days: 0 });
    } else {
      if (j.person && f.when === 'first' && !f.jobs.length) f.when = 'hand';
      f.jobs.push({ id, days: f.jobs.at(-1)?.days || 0 });
    }
  };
  // To a job's page and back, with what was filled in kept. A job made there is added.
  const toJob = (id, person) => {
    kept = ed;
    closeLists();
    (person ? P() : R.jobs).forWorkflow(id, { name: ed.flow.name.trim() || 'New workflow', back: `#workflows/${ed.flow.id || 'new'}`, saved: (made) => { if (!kept.flow.jobs.some((x) => x.id === made)) kept.made = made; } });
  };
  const save = async (button, publish) => {
    const { flow } = ed;
    const live = flowOf(flow.id) && !flowOf(flow.id).unpublished;
    R.doing(button, publish && !people() ? 'Publishing' : 'Saving');
    try {
      if (people()) {
        const id = await R.flows.save({ id: flow.id, name: flow.name.trim(), about: flow.about, on: flow.on, when: flow.when, jobs: flow.jobs.map((x) => ({ job: x.id, days: x.days })) });
        toast('Workflow saved.', flow.on ? (flow.id ? 'What is already scheduled keeps the steps it was scheduled with.' : '') : 'It is disabled and does not run until it is enabled.');
        ed = null;
        await R.flows.show(id);
        return;
      }
      const made = await send('/api/devices/workflows', { ...flow, name: flow.name.trim(), jobs: flow.jobs.map((x) => x.id), publish });
      if (publish) toast('Workflow published.', flow.on ? 'Computers run it from its next trigger.' : 'It is disabled and does not run until it is enabled.');
      else toast('Draft saved.', live ? 'Computers keep running what is published until you publish it.' : 'It does not run until you publish it.');
      ed = null;
      await show(made.id);
    } catch (e) {
      oops(e);
      R.doing(button);
    }
  };

  page.addEventListener('click', (e) => {
    if (!ed) return;
    const f = ed.flow;
    const t = e.target;
    const on = (what) => t.closest(`[data-wp-${what}]:not(:disabled)`);
    if (on('leave')) { leave(); return; }
    const saves = on('save');
    if (saves) {
      const publish = saves.dataset.wpSave === 'publish';
      askErase(`Publish ${f.name.trim()}?`, publish && f.on && erasing().length > 0, 'Publish', () => save(saves, publish));
      return;
    }
    if (on('adding') || t.closest('[data-pl-open]')) {
      const [adding, picking] = [!!on('adding') && !ed.adding, !on('adding') && !ed.picking];
      Object.assign(ed, { adding, picking });
      fill('add');
      return;
    }
    const place = t.closest('[data-pl-add], [data-pl-x]');
    if (place) {
      const key = place.dataset.plAdd ?? place.dataset.plX;
      if (!places.toggle(f, key)) return;
      fill();
      if (places.has(f, key)) R.arrive(page.querySelector(`[data-pl-x="${CSS.escape(key)}"]`)?.closest('li'));
      return;
    }
    if (on('new')) { toJob(null, on('new').dataset.wpNew === 'person'); return; }
    if (on('open')) { toJob(on('open').dataset.wpOpen, people()); return; }
    if (on('add')) {
      const id = on('add').dataset.wpAdd;
      if (f.jobs.some((x) => x.id === id)) f.jobs = f.jobs.filter((x) => x.id !== id); else addJob(id);
      ed.adding = false;
      fill();
      fill('add');
      named();
      fill('side');
      const at = f.jobs.findIndex((x) => x.id === id);
      if (at >= 0) R.arrive(page.querySelectorAll('.wp-job')[at]);
      return;
    }
    if ((ed.adding || ed.picking) && !t.closest('.jb-addw')) closeLists();
    if (on('mv')) {
      const [i, by] = on('mv').dataset.wpMv.split('.').map(Number);
      [f.jobs[i], f.jobs[i + by]] = [f.jobs[i + by], f.jobs[i]];
      named();
      fill();
    } else if (on('x')) {
      f.jobs.splice(Number(on('x').dataset.wpX), 1);
      named();
      fill();
    }
  });
  page.addEventListener('keydown', (e) => {
    if (!ed) return;
    if (e.key === 'Escape' && (ed.adding || ed.picking)) closeLists();
    // Enter in a find box adds the first match that is not there yet, and empties the box for the next.
    if (e.key === 'Enter' && e.target.matches('[data-pl-find], [data-wp-find]')) {
      e.preventDefault();
      const hit = e.target.value.trim() && page.querySelector('[data-pl-add]:not(.in), [data-wp-add]:not(.in)');
      if (hit) { e.target.value = ''; hit.click(); }
    }
  });
  page.addEventListener('input', (e) => {
    if (!ed) return;
    const f = ed.flow;
    const t = e.target;
    const field = t.dataset.wpF;
    if (t.matches('[data-wp-find]')) page.querySelector('[data-wp-slot="offers"]').innerHTML = jobOffers(t.value);
    else if (t.matches('[data-pl-find]')) page.querySelector('[data-pl-list]').innerHTML = places.offers(f, t.value);
    else if (t.matches('[data-pl-text]')) { f.ifText = t.value; fill('side'); }
    else if (field === 'name') { f.name = t.value; ed.named = !!t.value.trim(); fill('side'); }
    else if (field === 'about') f.about = t.value;
    else if (field === 'below') { f.below = Math.min(90, Math.max(1, Number(t.value) || 10)); fill('side'); }
  });
  page.addEventListener('change', (e) => {
    if (!ed) return;
    const f = ed.flow;
    const t = e.target;
    if (t.dataset.wpF === 'on') f.on = t.checked;
    else if (t.dataset.wpF === 'when') { f.when = t.value; fill(); }
    else if (t.dataset.wpDay) {
      f.jobs[t.dataset.wpDay].days = Number(t.value);
      f.jobs.sort((a, b) => a.days - b.days);
      named();
      fill();
    } else if (t.matches('[data-pl-if]')) {
      f.if = t.value;
      fill();
      page.querySelector('[data-pl-text]')?.focus();
    }
  });

  // One for people, as the page has it: what one for computers has besides stays at what it starts with.
  const blank = () => ({ id: null, name: '', about: '', on: true, when: has('seats.workflows') ? 'approved' : 'hand', below: 10, jobs: [], all: true, groups: [], clients: [], if: 'always', ifText: '' });
  const personForm = (w) => ({ ...blank(), id: w.id, name: w.name, about: w.about || '', on: w.on, when: w.when, jobs: w.jobs.map((x) => ({ id: x.id, days: x.days })) });
  // Opens the page: a new workflow, or one from the list, as its draft left it. The console says the page is shown again when roles are read again: a page being filled in stays as it is.
  const openPage = async (id) => {
    $('wf-list-view').hidden = true;
    page.hidden = false;
    const back = kept && (kept.flow.id || 'new') === id ? kept : null;
    kept = null;
    if (ed && !back && (ed.flow.id || 'new') === id) return;
    ed = null;
    page.innerHTML = '<div class="jb-eskel"></div>';
    if (panel.is('workflow') || panel.is('pflow')) panel.close();
    const [pcs, folk] = [has('seats.workflows'), has('ad.workflows')];
    if (!pcs && !folk) { leave(); return; }
    try {
      [catalog] = await Promise.all([pcs ? get('/api/devices/workflows/catalog') : null, pcs && !(flows && id === 'new') ? load() : null, folk ? R.flows.load() : null]);
    } catch (e) {
      page.innerHTML = `<p class="hint problem">${esc(e.message)}</p>`;
      return;
    }
    if (page.hidden || R.where()[2]?.[0] !== id) return; // left while it read
    const w = flowOf(id);
    const p = !w && folk && R.flows.get(id);
    if (id !== 'new' && !w && !p) {
      toast('That workflow no longer exists.', '', { tone: 'warn' });
      leave();
      return;
    }
    ed = back || { named: !!(w || p), adding: false, picking: false, was: (w || p)?.name || '', flow: w ? formOf(w, w.draft || w) : p ? personForm(p) : blank() };
    if (w && !back) ed.flow.jobs = ed.flow.jobs.map((x) => ({ id: x, days: 0 }));
    // A job made for it that only scans the network has no computers to run on.
    const { made } = ed;
    if (made && !jobOf(made)) toast('The job was not added.', 'It only scans the network from this server, so a workflow for computers cannot run it.', { tone: 'warn' });
    else if (made) addJob(made);
    delete ed.made;
    drawPage();
    if (back) {
      named();
      fill();
      page.querySelector('[data-wp-slot="jobs"]').scrollIntoView({ block: 'nearest' });
    } else window.scrollTo(0, 0);
  };
  const closePage = () => {
    ed = null;
    page.hidden = true;
    page.innerHTML = '';
    $('wf-list-view').hidden = false;
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const [at, , rest] = e.detail;
    if (at === 'workflows' && rest?.[0]) openPage(rest[0]);
    else {
      if (at !== 'jobs' || !rest?.[0]) kept = null;
      if (!page.hidden) closePage();
    }
  });

  R.workflows = {
    // What the list of workflows shows and asks of the ones for computers (automation.js).
    listed: () => flows && flows.map((w) => ({ id: w.id, name: w.name, trigger: whenText(w), where: w.where, runs: w.jobs.map(jobName), on: w.on, unpublished: w.unpublished,
      draft: w.draft && !w.unpublished ? `Draft: ${changes(w.draft.changes)}` : '', reimages: w.reimages, last: w.lastRun })),
    problem: () => problem, load, turn, del, edit,
    shows: (id) => panel.shows('workflow', id), open: (id) => openFlow(flowOf(id)), run: (id) => runFlow(flowOf(id)),
    whenText, show,
  };
})();
