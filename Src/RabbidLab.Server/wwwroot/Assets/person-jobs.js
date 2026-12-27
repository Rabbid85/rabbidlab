// Jobs and workflows for people (PersonJobs.cs, PeopleApi.cs): their side panels, and a job's own page at #jobs/person/new and #jobs/person/<id>. They are in the lists of Jobs (jobs.js) and
// Workflows (automation.js) with the ones for computers. Running one, and what it does to someone, is person-run.js. A workflow's own page is workflows.js, for both kinds.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, none, badge, listed, when } = R;
  const may = () => has('ad.workflows');

  // --- Words ---

  const FIELD = { text: 'Text', choice: 'Choice', user: 'User', ou: 'OU', date: 'Date' };
  const ICONS = { create: 'user-plus', enable: 'user-check', disable: 'user-off', password: 'key', expire: 'calendar', delete: 'trash', props: 'edit', manager: 'users', reports: 'users', contact: 'phone',
    hide: 'eye-off', note: 'book', move: 'move', groups: 'users', ungroup: 'user-minus', home: 'folder', archive: 'box', purge: 'trash', signout: 'logout', computers: 'monitor', email: 'mail' };
  // What starts a workflow, who it runs on, and the day its jobs are counted from.
  const START = {
    first: { text: 'A new user starts', on: 'A new user', day: 'On the start date' },
    last: { text: 'A user is offboarded', on: 'A user', day: 'On the last day' },
    hand: { text: 'Someone runs it on a user', on: 'A user', day: 'The day it runs' },
  };
  const DAYS = [0, 1, 7, 14, 30, 60, 90, 180];
  const dayWords = (n, start) => (n ? `${count(n, 'day')} later` : START[start].day);
  const PROPS = [['title', 'Job title'], ['department', 'Department'], ['company', 'Company'], ['office', 'Office']];
  const cn = (dn) => { const m = /^(?:CN|OU|DC)=((?:\\.|[^,\\])+)/i.exec(dn || ''); return m ? m[1].replace(/\\(.)/g, '$1') : dn || ''; };
  const isDn = (text) => /=.*,/.test(text || '');
  const shown = (text) => (isDn(text) ? cn(text) : text);
  const lines = (text) => (text || '').split('\n').map((x) => x.trim()).filter(Boolean);
  const token = (label) => `{${label}}`;
  const fill = (text, given) => (text || '').replace(/\{([^{}]+)\}/g, (all, name) => { const key = Object.keys(given).find((k) => k.toLowerCase() === name.toLowerCase()); return key === undefined ? all : given[key]; }).trim();

  // A step as a sentence, as the server says it (PersonSteps.Sentence): with {Field} left in, or with the values given.
  const sentence = (s, given = null) => {
    const v = (k) => (given ? fill(s.values[k], given) : s.values[k] || '');
    const names = (k) => lines(v(k)).map(shown).join(', ');
    const props = PROPS.filter(([k]) => v(k)).map(([k, label]) => `${label.toLowerCase()} to ${v(k)}`).join(', ');
    switch (s.kind) {
      case 'create': return `Create ${v('name')} (${v('logon')})${v('ou') ? ` in ${shown(v('ou'))}` : ''}${v('template') ? `, copying ${v('template')}` : ''}`;
      case 'groups': return `Add to ${names('groups') || 'groups'}`;
      case 'ungroup': return v('keep') ? `Remove from groups, keeping ${names('keep')}` : 'Remove from every group except the primary group';
      case 'manager': return v('manager') ? `Set the manager to ${shown(v('manager'))}` : 'Clear the manager';
      case 'reports': return v('to') ? `Clear the manager and move direct reports to ${shown(v('to'))}` : 'Clear the manager';
      case 'props': return props ? `Set ${props}` : 'Set properties';
      case 'move': return v('ou') ? `Move to ${shown(v('ou'))}` : 'Move to the OU selected when it runs';
      case 'password': return `Reset the password to a random value${s.values.change === 'no' ? '' : ', changed at next sign-in'}`;
      case 'expire': return `Set the account to expire on ${v('date')}`;
      case 'note': return v('text') ? `Add the note “${v('text')}”` : 'Add the note entered when it runs';
      case 'home': return `Create the home folder ${v('path')}${v('drive') ? ` as ${v('drive')}` : ''}`;
      case 'archive': return `Move the home folder to ${v('to') || 'the share entered when it runs'}`;
      case 'delete': return 'Delete the account. It can be restored from the Recycle Bin.';
      case 'email': return `Email ${shown(v('to')) || 'the manager'} ${s.values.about === 'done' ? 'what was done' : `“${v('subject')}”`}`;
      default: return labelOf(s.kind);
    }
  };
  // {Field} in a sentence, marked so it stands out.
  const marked = (text) => esc(text).replace(/\{([^{}]+)\}/g, '<span class="pj-tok">$1</span>');

  // --- What has been read ---

  let data = null; // /api/people
  let problem = '';
  let runs = { key: '', list: null }; // the newest runs of the one open in the side panel
  const jobOf = (id) => data?.jobs.find((j) => j.id === id);
  const flowOf = (id) => data?.flows.find((w) => w.id === id);
  const labelOf = (kind) => data?.kinds.find((k) => k.key === kind)?.label || kind;
  // The Workflows and Jobs pages and their counts redraw when a list changed, and the open panel with them.
  const changed = () => {
    document.dispatchEvent(new CustomEvent('rabbidlab:devlist', { detail: 'people' }));
    for (const [kind, of, open] of [['pflow', flowOf, openFlow], ['pjob', jobOf, openJob]]) {
      if (!panel.is(kind)) continue;
      if (of(panel.key)) open(of(panel.key), true); else panel.close();
    }
  };
  const load = async () => {
    const was = JSON.stringify(data);
    try {
      data = await get('/api/people');
      problem = '';
    } catch (e) {
      problem = e.message;
      data ||= { canManage: false, jobs: [], flows: [], kinds: [], fieldKinds: [], known: [] };
    }
    if (JSON.stringify(data) !== was) changed();
  };
  // What ran somewhere else, from the Queue or a run window, shows in the lists and the open panel.
  ['rabbidlab:queue', 'rabbidlab:undone'].forEach((name) => document.addEventListener(name, async () => {
    if (!data) return;
    await load();
    if (panel.is('pflow') || panel.is('pjob')) readRuns(panel.is('pflow') ? 'flows' : 'jobs', panel.key);
  }));

  // --- The side panels ---

  const readRuns = async (of, id) => {
    const key = `${of}/${id}`;
    if (runs.key !== key) runs = { key, list: null };
    try {
      const list = await get(`/api/people/${key}/runs`);
      if (runs.key !== key || JSON.stringify(list) === JSON.stringify(runs.list)) return;
      runs.list = list;
    } catch (e) {
      if (runs.key === key && !runs.list) { runs.list = []; oops(e); }
    }
    if (panel.shows('pflow', id)) openFlow(flowOf(id), true);
    if (panel.shows('pjob', id)) openJob(jobOf(id), true);
  };
  const asksFor = (fields) => (fields.length ? `<ul class="does wide">${fields.map((x) => `<li><b>${esc(x.label)}</b><span>${esc(FIELD[x.kind] || x.kind)}${x.required ? ', required' : ''}${x.choices?.length ? `: ${esc(x.choices.join(', '))}` : ''}</span></li>`).join('')}</ul>`
    : none('Nothing but the user.'));
  const fieldsOf = (w) => { const seen = new Map(); w.jobs.forEach((x) => (jobOf(x.id)?.fields || []).forEach((f) => { const k = f.label.toLowerCase(); seen.set(k, { ...f, required: f.required || !!seen.get(k)?.required }); })); return [...seen.values()]; };
  const STATE = { scheduled: ['Scheduled', 'grey'], running: ['Running', 'amber'], done: ['Completed', 'green'], failed: ['Failed', 'red'], cancelled: ['Cancelled', 'grey'] };
  // The newest runs: who it ran on, how it went, each job of it, and Undo.
  const runList = () => {
    if (!runs.list) return '<div data-pj-skel></div>';
    if (!runs.list.length) return none('Not run yet.');
    return `<div class="jb-runs">${runs.list.map((p, i) => {
      const [word, tone] = STATE[p.state] || STATE.done;
      const undo = p.stages.some((s) => s.created) || p.stages.some((s) => s.changes.length);
      return `<details class="jb-run pj-run"${i ? '' : ' open'} data-pj-plan="${esc(p.id)}"><summary><b>${esc(p.name)}</b><small>${esc(when(p.stages.find((s) => s.ran)?.ran || p.day))}</small>${badge(word, tone)}</summary>`
        + `<div>${R.personRun.timeline(p)}<p class="pj-by"><span>${esc(`Started by ${p.by}`)}</span>${undo && p.canChange ? `<button type="button" class="dw-link" data-pj-undo="${esc(p.id)}">${svg('restart')}Undo run</button>` : ''}</p></div></details>`;
    }).join('')}</div>`;
  };
  const modified = (x) => (x.by ? section('Modified', `<ul class="does"><li><b>When</b><span>${esc(when(x.changed))}</span></li><li><b>By</b><span>${esc(x.by)}</span></li></ul>`) : '');
  // Draws a panel, keeping how far it was scrolled and which runs were open when it is drawn again.
  const put = (kind, id, html, again) => {
    const top = panel.body.scrollTop;
    const open = again ? new Map([...panel.body.querySelectorAll('[data-pj-plan]')].map((d) => [d.dataset.pjPlan, d.open])) : new Map();
    panel.body.innerHTML = html;
    panel.body.querySelectorAll('[data-pj-plan]').forEach((d) => { if (open.has(d.dataset.pjPlan)) d.open = open.get(d.dataset.pjPlan); });
    const sk = panel.body.querySelector('[data-pj-skel]');
    if (sk) R.skeleton(sk, 'rows', 2);
    if (again) { panel.body.scrollTop = top; return; }
    panel.open(kind, id);
    readRuns(kind === 'pflow' ? 'flows' : 'jobs', id);
  };
  const RUN = { first: 'New user…', last: 'Offboard…', hand: 'Run…' };
  const openFlow = (w, again = false) => {
    const edit = may() ? R.editButton('data-pj-edit') : '';
    put('pflow', w.id, head('org', w.name, START[w.when].text)
      + `<div class="dw-bar">${edit}${w.on ? qa('data-pj-run', 'play', RUN[w.when]) : ''}${may() ? qa('data-pj-on', 'power', w.on ? 'Disable' : 'Enable') + qa('data-pj-copy', 'copy', 'Copy') + qa('data-pj-del', 'trash', 'Delete') : ''}</div>`
      + (w.about ? `<p class="dw-how">${esc(w.about)}</p>` : '')
      + strip([['Starts when', esc(START[w.when].text)], ['Runs on', START[w.when].on], ['Status', badge(w.on ? 'Enabled' : 'Disabled', w.on ? 'green' : 'grey')]])
      + section(`Jobs <small>${w.jobs.length}</small>`, `<div class="dw-list wf-jobs">${w.jobs.map((x) => `<div class="mrow${x.name ? ' acc-row' : ''}" data-pj-job="${esc(x.id)}"><span class="pic small">${svg('history')}</span>`
        + `<div class="two"><b>${esc(x.name || '(deleted job)')}</b><small>${esc(`${dayWords(x.days, w.when)}: ${x.steps.join(' → ')}`)}</small></div>${x.name ? svg('right', 'acc-go') : ''}</div>`).join('')}</div>`)
      + section('Asks for', asksFor(fieldsOf(w)))
      + section('Recent runs', runList()) + modified(w), again);
  };
  const openJob = (j, again = false) => {
    put('pjob', j.id, head(ICONS[j.steps[0]?.kind] || 'history', j.name, j.makes ? 'Runs on a new user' : 'Runs on a user')
      + `<div class="dw-bar">${may() ? R.editButton('data-pj-edit') : ''}${qa('data-pj-run', 'play', 'Run…')}${may() ? qa('data-pj-copy', 'copy', 'Copy') + qa('data-pj-del', 'trash', 'Delete') : ''}</div>`
      + (j.about ? `<p class="dw-how">${esc(j.about)}</p>` : '')
      + section(`Steps <small>${j.steps.length}</small>`, `<ol class="jb-plist">${j.steps.map((s) => `<li>${svg(ICONS[s.kind] || 'history')}<span>${marked(s.sentence)}</span></li>`).join('')}</ol>`)
      + section('Asks for', asksFor(j.fields))
      + section(`Run by workflows <small>${j.workflows.length || ''}</small>`, j.workflows.length ? `<div class="dw-list">${j.workflows.map((w) => `<div class="mrow acc-row" data-pj-flow="${esc(w.id)}"><span class="pic small">${svg('org')}</span>`
        + `<div class="two"><b>${esc(w.name)}</b><small>${esc(START[w.when].text)}</small></div>${svg('right', 'acc-go')}</div>`).join('')}</div>` : none('None.'))
      + section('Recent runs', runList())
      + section('Settings', `<dl class="jb-dl"><dt>If a step fails</dt><dd>${j.goon ? 'Run the rest' : 'Stop there'}</dd></dl>`) + modified(j), again);
  };

  // --- Doing things to them ---

  const freeName = (name, taken) => { let to = `${name} (copy)`; for (let n = 2; taken.some((x) => x.name.toLowerCase() === to.toLowerCase()); n++) to = `${name} (copy ${n})`; return to.slice(0, 80); };
  const formOf = (j) => ({ id: j.id, name: j.name, about: j.about || '', goon: j.goon, fields: j.fields.map((f) => ({ ...f, choices: [...(f.choices || [])] })), steps: j.steps.map((s) => ({ kind: s.kind, values: { ...s.values } })) });
  const saveFlow = (w) => send('/api/people/flows', w).then(({ id }) => id);
  const turn = async (ids, on) => {
    for (const id of ids) await send(`/api/people/flows/${id}/on`, { on });
    await load();
  };
  const delFlows = async (ids) => {
    for (const id of ids) await send(`/api/people/flows/${id}/delete`);
    await load();
  };
  const copyFlow = async (w) => {
    try {
      const id = await saveFlow({ name: freeName(w.name, data.flows), about: w.about || '', on: false, when: w.when, jobs: w.jobs.map((x) => ({ job: x.id, days: x.days })) });
      await load();
      openFlow(flowOf(id));
      toast(`${w.name} copied.`, 'The copy is disabled until you enable it.');
    } catch (e) {
      oops(e);
    }
  };
  const copyJobs = async (jobs) => {
    try {
      for (const j of jobs) {
        await send('/api/people/jobs', { ...formOf(j), id: null, name: freeName(j.name, data.jobs) });
        await load();
      }
      toast(jobs.length === 1 ? `${jobs[0].name} copied.` : `${count(jobs.length, 'job')} copied.`);
    } catch (e) {
      oops(e);
    }
  };
  // Those that a workflow runs stay: the server says which.
  const delJobs = async (ids) => {
    try {
      for (const id of ids) await send(`/api/people/jobs/${id}/delete`);
    } finally {
      await load();
    }
  };
  const undoRun = (p) => {
    if (!p.stages.some((s) => s.created)) { R.undo(p.stages.flatMap((s) => s.changes).reverse(), { host: panel.body }); return; }
    sure(`Delete ${p.name}?`, 'This run created the account, so undoing it deletes the account. It can be restored from the Recycle Bin if that is turned on.', 'Delete account', async () => {
      try {
        await send(`/api/ad/users/${encodeURIComponent(p.username)}/delete`);
        toast('Run undone.', `${p.name} was deleted.`);
        R.forget();
        document.dispatchEvent(new CustomEvent('rabbidlab:undone'));
      } catch (e) {
        oops(e);
      }
    });
  };
  panel.body.addEventListener('click', async (e) => {
    const isFlow = panel.is('pflow');
    if (!isFlow && !panel.is('pjob')) return;
    const x = isFlow ? flowOf(panel.key) : jobOf(panel.key);
    const on = (what) => e.target.closest(`[data-pj-${what}]`);
    if (!x) return;
    if (on('undo')) undoRun(runs.list.find((p) => p.id === on('undo').dataset.pjUndo));
    else if (on('edit')) location.hash = isFlow ? `#workflows/${x.id}` : `#jobs/person/${x.id}`;
    else if (on('run')) R.personRun.open(isFlow ? { flow: x.id } : { job: x.id });
    else if (on('copy')) { if (isFlow) copyFlow(x); else copyJobs([x]); }
    else if (on('job')?.classList.contains('acc-row')) R.jobs.open(on('job').dataset.pjJob);
    else if (on('flow')) R.flows.show(on('flow').dataset.pjFlow);
    else if (on('on')) turn([x.id], !x.on).then(() => toast(x.on ? 'Workflow disabled.' : 'Workflow enabled.', x.name)).catch(oops);
    else if (on('del') && isFlow) sure(`Delete ${x.name}?`, 'The workflow no longer runs. Its jobs stay in Jobs, and what is already scheduled still runs.', 'Delete', () => delFlows([x.id]).then(() => toast('Workflow deleted.', x.name)).catch(oops));
    else if (on('del')) sure(`Delete ${x.name}?`, 'What is already scheduled still runs.', 'Delete', () => delJobs([x.id]).then(() => toast('Job deleted.', x.name)).catch(oops));
  });

  // --- A job's own page ---

  // The job on the page: { job (as formOf), named (a name was typed), adding (the Add a step list is open), was (its name before), flow (the workflow it was opened from) }
  let ed = null;
  let places = [];
  let groups = [];
  let users = [];
  let wanted = null; // the workflow that asked for the page, until it opens
  const page = $('jb-edit');
  const groupName = (dn) => groups.find((g) => g.dn.toLowerCase() === dn.toLowerCase())?.name || cn(dn);
  const userName = (v) => { const u = users.find((x) => [x.username, x.dn].some((y) => (y || '').toLowerCase() === v.toLowerCase())); return u ? u.name || u.username : shown(v); };
  const options = (list, now) => list.map(([k, label]) => `<option value="${esc(k)}"${k === now ? ' selected' : ''}>${esc(label)}</option>`).join('');
  const select = (attr, list, now, label) => `<select ${attr} aria-label="${esc(label)}">${options(list, now)}</select>`;
  // A list of OUs, with the window that shows them as a tree.
  const ouSelect = (i, list, now, lead) => `<span class="ou-row">${select(`id="pj-ou-${i}" data-ou-lead="${esc(lead)}" data-pj-v="${i}.ou"`, list, now, 'OU')}<button type="button" data-browse-ou="pj-ou-${i}">${svg('folder')}Browse…</button></span>`;
  const placeList = (now, first) => [first, ...ed.job.fields.filter((f) => f.kind === 'ou' && f.label.trim()).map((f) => [token(f.label.trim()), `${f.label.trim()}, asked for`]),
    ...places.map((p) => [p.dn, p.path || p.name]), ...(isDn(now) && !places.some((p) => p.dn === now) ? [[now, cn(now)]] : [])];
  // A user a step works with: their manager, a user the job asks for, one user, or nobody.
  const ONE = '1';
  const asksManager = () => ed.job.fields.some((f) => f.label.trim().toLowerCase() === 'manager');
  const whoList = (nobody) => [...(nobody ? [['', nobody]] : []), ...(asksManager() || makesUser() ? [] : [['{Manager}', 'Their manager']]),
    ...ed.job.fields.filter((f) => f.kind === 'user' && f.label.trim()).map((f) => [token(f.label.trim()), `${f.label.trim()}, asked for`]), [ONE, 'One user…']];
  const makesUser = () => ed.job.steps[0]?.kind === 'create';
  const whoSelect = (i, key, s, nobody, label) => {
    const list = whoList(nobody);
    const v = s.values[key] || '';
    return select(`data-pj-who="${i}.${key}"`, list, s.one || (v && !list.some(([k]) => k === v)) ? ONE : v, label);
  };
  const isOne = (s, key, nobody) => s.one || (!!s.values[key] && !whoList(nobody).some(([k]) => k === s.values[key]));
  const chip = (i, key, value, name) => `<span class="uchip pj-chip">${esc(name)}<button type="button" class="icon" data-pj-off="${esc(`${i}.${key}.${value}`)}" aria-label="Remove ${esc(name)}">${svg('x')}</button></span>`;
  const picker = (i, key, hold) => R.findadd.box(`data-pj-find="${i}.${key}"`, hold);
  const oneUser = (i, key, s, label) => `<div class="so-o wide"><span>${esc(label)}</span><div class="pj-chips">${s.values[key] && !s.values[key].startsWith('{') ? chip(i, key, s.values[key], userName(s.values[key])) : picker(i, key, 'Find a user by name')}</div></div>`;
  const text = (i, key, s, label, hold, more = '') => `<label class="so-o${more}"><span>${esc(label)}</span><input data-pj-v="${i}.${key}" value="${esc(s.values[key] || '')}" placeholder="${esc(hold)}" maxlength="400" autocomplete="off" spellcheck="false"></label>`;
  // The fields a text can have, each put in where the cursor is.
  const inserts = (i) => `<p class="so-o wide pj-ins"><span>Insert a field</span><span>${[...new Set([...ed.job.fields.map((f) => f.label.trim()).filter(Boolean), 'Name', 'Logon name', 'Manager', makesUser() ? 'Start date' : 'Last day', 'Started by'])]
    .map((l) => `<button type="button" class="pj-tok" data-pj-ins="${i}.${esc(l)}">${esc(l)}</button>`).join('')}</span></p>`;
  const groupPick = (i, key, s, label, hold) => `<div class="so-o wide"><span>${esc(label)}</span><div class="pj-chips">${lines(s.values[key]).map((dn) => chip(i, key, dn, groupName(dn))).join('')}${picker(i, key, hold)}</div></div>`;
  const DRIVES = ['', 'H:', 'U:', 'Z:', 'P:'];

  // What a step is set to: a single choice at the right of its name, anything more under it.
  const setOf = (s, i) => {
    const v = s.values;
    const say = (t) => ({ right: `<span class="muted ell">${esc(t)}</span>` });
    switch (s.kind) {
      case 'create': return { right: ouSelect(i, placeList(v.ou, ['', 'Where new users go']), v.ou || '', 'Select the OU for the new user.'),
        under: text(i, 'name', s, 'Name', '{First name} {Last name}') + text(i, 'logon', s, 'Logon name', '{First name}.{Last name}') + inserts(i) + oneUser(i, 'template', s, 'Copy groups, title and department from (optional)') };
      case 'password': return { right: select(`data-pj-v="${i}.change"`, [['', 'Changed at next sign-in'], ['no', 'Not changed at next sign-in']], v.change || '', 'Next sign-in') };
      case 'expire': {
        const days = [...['Last day', 'Start date'].map((l) => [token(l), l === 'Last day' ? 'The last day' : 'The start date']), ...ed.job.fields.filter((f) => f.kind === 'date' && f.label.trim()).map((f) => [token(f.label.trim()), `${f.label.trim()}, asked for`])];
        const set = s.one || (!!v.date && !days.some(([k]) => k === v.date));
        return { right: select(`data-pj-who="${i}.date"`, [...days, [ONE, 'A set date…']], set ? ONE : v.date || '', 'Date'), under: set ? `<label class="so-o"><span>Date</span><input type="date" data-pj-v="${i}.date" value="${esc((v.date || '').startsWith('{') ? '' : v.date || '')}"></label>` : '' };
      }
      case 'props': return { right: '<i></i>', under: PROPS.map(([k, label]) => text(i, k, s, label, 'Not changed')).join('') + inserts(i) };
      case 'manager': return { right: whoSelect(i, 'manager', s, 'Nobody', 'Manager'), under: isOne(s, 'manager', 'Nobody') ? oneUser(i, 'manager', s, 'Manager') : '' };
      case 'reports': return { right: whoSelect(i, 'to', s, 'Nobody', 'Direct reports move to'), under: isOne(s, 'to', 'Nobody') ? oneUser(i, 'to', s, 'Direct reports move to') : '' };
      case 'note': return { right: '<i></i>', under: text(i, 'text', s, 'Note', 'Entered when it runs', ' wide') + inserts(i) };
      case 'move': return { right: ouSelect(i, placeList(v.ou, ['', 'Select when it runs']), v.ou || '', 'Select the OU to move the user to.') };
      case 'groups': return { right: '<i></i>', under: groupPick(i, 'groups', s, 'Groups', 'Find a group by name') };
      case 'ungroup': return { right: `<span class="muted ell">${v.keep ? 'Every group but the ones kept' : 'Every group except the primary group'}</span>`, under: groupPick(i, 'keep', s, 'Groups kept', 'Find a group to keep') };
      case 'home': return { right: '<i></i>', under: `${text(i, 'path', s, 'Folder', '\\\\FS01\\Home$\\{Logon name}')}<label class="so-o"><span>Drive</span>${select(`data-pj-v="${i}.drive"`, DRIVES.map((d) => [d, d || 'None']), v.drive || '', 'Drive')}</label>${inserts(i)}` };
      case 'archive': return { right: `<input data-pj-v="${i}.to" value="${esc(v.to || '')}" placeholder="\\\\FS01\\Archive$" maxlength="200" autocomplete="off" spellcheck="false" aria-label="Archive share">` };
      case 'email': {
        const mail = s.one || /@/.test(v.to || '');
        const one = mail || isOne(s, 'to');
        return { right: select(`data-pj-v="${i}.about"`, [['', 'A message'], ['done', 'What the job did']], v.about || '', 'What to send'),
          under: `<div class="so-o"><span>To</span>${select(`data-pj-who="${i}.to"`, [...whoList().slice(0, -1), [ONE, 'One address…']], one ? ONE : v.to || '', 'To')}</div>`
            + (one ? text(i, 'to', s, 'Email address or logon name', 'it@contoso.com') : '<i></i>')
            + (v.about === 'done' ? '' : `${text(i, 'subject', s, 'Subject', 'Sign-in details for {Name}', ' wide')}<label class="so-o wide"><span>Message</span><textarea data-pj-v="${i}.text" rows="3" maxlength="4000">${esc(v.text || '')}</textarea></label>${inserts(i)}`) };
      }
      case 'delete': return say('It can be restored from the Recycle Bin');
      case 'purge': return say('Only one moved by an earlier job');
      case 'computers': return say('The ones that have them as Managed by');
      case 'hide': return say('Needs Exchange attributes');
      default: return { right: '<i></i>' };
    }
  };
  const stepRow = (s, i, all) => {
    const { right, under = '' } = setOf(s, i);
    const moves = (to) => to >= 0 && to < all.length && s.kind !== 'create' && all[to].kind !== 'create';
    const mv = (by, icon, label) => `<button type="button" data-pj-mv="${i}.${by}" aria-label="${label}" data-tip="${label}"${moves(i + by) ? '' : ' disabled'}>${svg(icon)}</button>`;
    return `<li class="jb-step"><span class="jb-n">${i + 1}</span><span class="jb-sic">${svg(ICONS[s.kind] || 'history')}</span><div class="jb-sb"><b>${esc(labelOf(s.kind))}</b>${right}</div><span class="jb-mv">${mv(-1, 'arrow-up', 'Move up')}${mv(1, 'arrow-down', 'Move down')}</span>`
      + `<button type="button" class="icon" data-pj-x="${i}" aria-label="Remove ${esc(labelOf(s.kind))}" data-tip="Remove">${svg('x')}</button>${under ? `<div class="so-opts">${under}</div>` : ''}</li>`;
  };
  const askRow = (f, i) => `<li class="pj-ask"><input data-pj-label="${i}" value="${esc(f.label)}" maxlength="40" placeholder="Field name" autocomplete="off" spellcheck="false" aria-label="Field name">${select(`data-pj-kind="${i}"`, Object.entries(FIELD), f.kind, 'Type')}`
    + `<label class="pj-req"><input type="checkbox" data-pj-req="${i}"${f.required ? ' checked' : ''}>Required</label><button type="button" class="icon" data-pj-unask="${i}" aria-label="Remove ${esc(f.label || 'the field')}" data-tip="Remove">${svg('x')}</button>`
    + `${f.kind === 'choice' ? `<input class="pj-choices" data-pj-choices="${i}" value="${esc((f.choices || []).join(', '))}" placeholder="Choices, separated by commas" autocomplete="off" aria-label="Choices">` : ''}</li>`;
  const offers = (typed) => {
    const q = typed.trim().toLowerCase();
    const all = data.kinds.filter((k) => `${k.label} ${k.group}`.toLowerCase().includes(q));
    return [...new Set(all.map((k) => k.group))].map((g) => `<p class="jb-cg">${esc(g)}</p>${all.filter((k) => k.group === g).map((k) => {
      const inIt = ed.job.steps.some((s) => s.kind === k.key);
      return `<button type="button" class="jb-ci${inIt ? ' in' : ''}" data-pj-add="${k.key}"${inIt && k.key === 'create' ? ' disabled' : ''}>${svg(ICONS[k.key] || 'history')}<span><b>${esc(k.label)}</b></span>${inIt ? svg('check', 'jb-cck') : '<i></i>'}</button>`;
    }).join('')}`).join('') || `<p class="jb-cnone">No step matches “${esc(typed.trim())}”.</p>`;
  };
  // Named after its steps until a name is typed.
  const named = () => {
    if (ed.named) return;
    const names = ed.job.steps.map((s) => labelOf(s.kind));
    const base = (names.length < 3 ? names.map((n, i) => (i ? n.charAt(0).toLowerCase() + n.slice(1) : n)).join(' and ') : `${names[0]} and ${names.length - 1} more steps`).slice(0, 74);
    const taken = new Set(data.jobs.filter((j) => j.id !== ed.job.id).map((j) => j.name.toLowerCase()));
    ed.job.name = base;
    for (let n = 2; base && taken.has(ed.job.name.toLowerCase()); n++) ed.job.name = `${base} (${n})`;
    page.querySelector('[data-pj-name]').value = ed.job.name;
  };
  // What is still missing before it can be saved, in words.
  const missing = () => {
    const { fields, steps } = ed.job;
    if (fields.some((f) => !f.label.trim())) return 'Name every field.';
    if (new Set(fields.map((f) => f.label.trim().toLowerCase())).size < fields.length) return 'Give each field its own name.';
    const empty = fields.find((f) => f.kind === 'choice' && !(f.choices || []).length);
    if (empty) return `Add choices for ${empty.label.trim()}.`;
    for (const { kind, values: v, one } of steps) {
      const wrong = kind === 'create' && (!v.name || !v.logon) ? 'Create user needs a name and a logon name.' : kind === 'expire' && !v.date ? 'Set the date the account expires.' : kind === 'home' && !v.path ? 'Enter the home folder.'
        : kind === 'groups' && !v.groups ? 'Add groups to the Add to groups step.' : kind === 'email' && !v.to ? 'Select who gets the email.' : kind === 'email' && v.about !== 'done' && !v.subject ? 'Enter the subject of the email.'
          : kind === 'archive' && v.to && !v.to.startsWith('\\\\') ? 'Enter the archive share, such as \\\\FS01\\Archive$.' : one && ['manager', 'reports'].includes(kind) && !v[kind === 'manager' ? 'manager' : 'to'] ? `Select the user for ${labelOf(kind)}.` : '';
      if (wrong) return wrong;
    }
    const known = new Set([...fields.map((f) => f.label.trim()), ...data.known].map((l) => l.toLowerCase()));
    const lost = steps.flatMap((s) => Object.values(s.values)).flatMap((v) => [...(v || '').matchAll(/\{([^{}]{1,64})\}/g)].map((m) => m[1])).find((t) => !known.has(t.toLowerCase()));
    return lost ? `{${lost}} is not a field of this job.` : '';
  };

  const part = (n, title, body, about = '', right = '') => `<section class="jb-part"><div class="jb-ph"><h3><i>${n}</i>${title}</h3>${right}</div>${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const drawPage = () => {
    const { job, flow } = ed;
    page.innerHTML = `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-pj-leave>${svg('back')}${esc(flow ? flow.name : 'Jobs')}</button><h1>${esc(job.id ? `Edit ${ed.was}` : 'New job for a person')}</h1></div>`
      + `<div class="jb-ebtns"><span class="so-need" data-pj-slot="need"></span><button type="button" data-pj-leave>Cancel</button>${flow ? '<button type="button" class="primary" data-pj-save>Save job</button>' : '<button type="button" data-pj-save>Save</button><button type="button" class="primary" data-pj-save="run">Save and run…</button>'}</div></header>`
      + '<div class="jb-epage"><div class="jb-emain">'
      + part(1, 'General', `<div class="jb-name"><input data-pj-name value="${esc(job.name)}" maxlength="80" placeholder="Name (the step names if left empty)" autocomplete="off" spellcheck="false" aria-label="Name"><textarea data-pj-about rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(job.about)}</textarea></div>`)
      + part(2, 'Asks for', '<ol class="pj-asks" data-pj-slot="asks"></ol>', 'Filled in each time the job runs. A step uses a field by its name in braces, such as {Department}.', `<button type="button" class="jb-add" data-pj-ask>${svg('plus')}Add a field</button>`)
      + part(3, 'Steps', '<ol class="jb-steps" data-pj-slot="steps"></ol>', 'Steps run in order.', '<div class="jb-addw" data-pj-slot="add"></div>')
      + part(4, 'Settings', `<div class="jb-wrongs"><div class="jb-wr"><span>If a step fails</span>${select('data-pj-goon', [['stop', 'Stop there'], ['goon', 'Run the rest']], job.goon ? 'goon' : 'stop', 'A step fails')}</div></div>`)
      + `</div><aside class="jb-eside"><div class="jb-card"><p class="jb-ch">Runs on</p><p class="jb-more" data-pj-slot="on"></p></div><div class="jb-card"><p class="jb-ch">Runs as</p><p class="jb-more">The service account, within the roles of whoever runs or schedules it.</p></div></aside></div>`;
    draw();
  };
  const putIn = (name, html) => { page.querySelector(`[data-pj-slot="${name}"]`).innerHTML = html; };
  const drawAdd = () => {
    putIn('add', `<button type="button" class="jb-add" data-pj-adding aria-expanded="${ed.adding}">${svg('plus')}Add a step</button>`
      + (ed.adding ? `<div class="jb-menu"><label class="jb-find">${svg('search')}<input data-pj-q placeholder="Find a step" autocomplete="off" spellcheck="false" aria-label="Find a step"></label><div class="jb-clist" data-pj-slot="offers">${offers('')}</div></div>` : ''));
    page.querySelector('[data-pj-q]')?.focus({ preventScroll: true });
  };
  const drawSteps = () => putIn('steps', ed.job.steps.map(stepRow).join('') || '<li class="jb-none">No steps yet. Add a step, at the top right.</li>');
  const drawAsks = () => putIn('asks', ed.job.fields.map(askRow).join('') || '<li class="jb-none">Nothing but the user.</li>');
  // What follows from the rest: the side, what is missing, and whether it can be saved.
  const drawSide = () => {
    putIn('on', makesUser() ? 'A new user, made by the first step.' : 'A user, selected when it runs.');
    const why = missing();
    putIn('need', esc(why));
    page.querySelectorAll('[data-pj-save]').forEach((b) => { b.disabled = !!why || !ed.job.steps.length || !ed.job.name.trim(); });
  };
  const draw = () => { drawAsks(); drawSteps(); drawAdd(); named(); drawSide(); };
  const leave = () => {
    const back = ed?.flow?.back || '#jobs';
    ed = null;
    location.hash = back;
  };
  const save = async (button) => {
    const { job, flow } = ed;
    const run = button.dataset.pjSave === 'run';
    R.doing(button, 'Saving');
    try {
      const { id } = await send('/api/people/jobs', { ...job, name: job.name.trim(), steps: job.steps.map(({ kind, values }) => ({ kind, values })) });
      await load();
      toast(job.id ? 'Job changed.' : 'Job saved.', job.name.trim());
      if (flow) flow.saved(id);
      leave();
      if (flow) return;
      R.jobs.open(id);
      if (run) R.personRun.open({ job: id });
    } catch (e) {
      oops(e);
      R.doing(button);
    }
  };
  // What a step starts with when it is added.
  const START_VALUES = { create: () => ({ name: '{First name} {Last name}', logon: '{First name}.{Last name}' }), expire: () => ({ date: '{Last day}' }), home: () => ({ path: '' }), reports: () => ({ to: whoList()[0]?.[0] === ONE ? '' : whoList()[0][0] }), email: () => ({ to: whoList()[0][0] === ONE ? '' : whoList()[0][0] }) };
  const add = (kind) => {
    const { job } = ed;
    const step = { kind, values: START_VALUES[kind]?.() || {} };
    // Create user is always the first step, and asks for the name it needs.
    if (kind === 'create') {
      ['Last name', 'First name'].forEach((label) => { if (!job.fields.some((f) => f.label.trim().toLowerCase() === label.toLowerCase())) job.fields.unshift({ label, kind: 'text', required: true, choices: [] }); });
      job.steps.unshift(step);
    } else job.steps.push(step);
    ed.adding = false;
    draw();
    const at = job.steps.indexOf(step);
    R.arrive(page.querySelectorAll('.jb-step')[at]);
  };
  const cut = (text, n = 2) => { const at = text.split('.'); return [...at.slice(0, n - 1), at.slice(n - 1).join('.')]; }; // "3.keep.CN=a.b" in n parts

  page.addEventListener('click', (e) => {
    if (!ed) return;
    const { steps, fields } = ed.job;
    const on = (what) => e.target.closest(`[data-pj-${what}]:not(:disabled)`);
    const say = (what) => on(what).dataset[`pj${what.charAt(0).toUpperCase()}${what.slice(1)}`];
    if (on('leave')) { leave(); return; }
    if (on('save')) { save(on('save')); return; }
    if (on('adding')) { ed.adding = !ed.adding; drawAdd(); return; }
    if (on('add')) { add(say('add')); return; }
    if (ed.adding && !e.target.closest('.jb-addw')) { ed.adding = false; drawAdd(); }
    if (on('ask')) {
      fields.push({ label: '', kind: 'text', required: false, choices: [] });
      drawAsks();
      drawSide();
      page.querySelector(`[data-pj-label="${fields.length - 1}"]`).focus();
    } else if (on('unask')) { fields.splice(Number(say('unask')), 1); draw(); }
    else if (on('x')) { steps.splice(Number(say('x')), 1); draw(); }
    else if (on('mv')) {
      const [i, by] = say('mv').split('.').map(Number);
      [steps[i], steps[i + by]] = [steps[i + by], steps[i]];
      draw();
    } else if (on('off')) {
      const [i, key, value] = cut(say('off'), 3);
      steps[i].values[key] = lines(steps[i].values[key]).filter((x) => x !== value).join('\n');
      if (!['groups', 'keep', 'template'].includes(key)) steps[i].one = true;
      drawSteps();
      drawSide();
    } else if (on('ins')) {
      const [i, label] = cut(say('ins'));
      const box = ed.at?.isConnected && ed.at.dataset.pjV.startsWith(`${i}.`) ? ed.at : on('ins').closest('.jb-step').querySelector('.so-opts :is(input, textarea)[data-pj-v]');
      const at = box.selectionStart ?? box.value.length;
      box.setRangeText(token(label), at, box.selectionEnd ?? at, 'end');
      box.dispatchEvent(new Event('input', { bubbles: true }));
      box.focus();
    }
  });
  page.addEventListener('keydown', (e) => {
    if (!ed) return;
    if (e.key === 'Escape' && ed.adding) { ed.adding = false; drawAdd(); }
    if (e.key === 'Enter' && e.target.matches('[data-pj-q]')) { e.preventDefault(); if (e.target.value.trim()) page.querySelector('[data-pj-add]:not(:disabled)')?.click(); }
  });
  page.addEventListener('focusin', (e) => { if (ed && e.target.matches('input[data-pj-v], textarea[data-pj-v]')) ed.at = e.target; });
  page.addEventListener('input', (e) => {
    if (!ed) return;
    const { job } = ed;
    const t = e.target;
    const d = t.dataset;
    if (t.matches('[data-pj-q]')) { putIn('offers', offers(t.value)); return; }
    if (t.matches('[data-pj-name]')) { job.name = t.value; ed.named = !!t.value.trim(); }
    else if (t.matches('[data-pj-about]')) job.about = t.value;
    else if (d.pjChoices) job.fields[d.pjChoices].choices = t.value.split(',').map((c) => c.trim()).filter(Boolean);
    else if (d.pjLabel) {
      // A renamed field keeps its place in the steps that use it.
      const f = job.fields[d.pjLabel];
      const was = f.label.trim();
      f.label = t.value.replace(/[{}]/g, '');
      if (was && f.label.trim()) job.steps.forEach((s) => Object.keys(s.values).forEach((k) => { s.values[k] = s.values[k].replaceAll(token(was), token(f.label.trim())); }));
    } else if (d.pjV && t.tagName !== 'SELECT') { const [i, key] = cut(d.pjV); job.steps[i].values[key] = t.value; }
    else return;
    drawSide();
  });
  page.addEventListener('change', (e) => {
    if (!ed) return;
    const { job } = ed;
    const t = e.target;
    const d = t.dataset;
    if (t.matches('[data-pj-goon]')) job.goon = t.value === 'goon';
    else if (d.pjLabel) drawSteps(); // the lists of the steps have its new name
    else if (d.pjReq) job.fields[d.pjReq].required = t.checked;
    else if (d.pjKind) { job.fields[d.pjKind].kind = t.value; drawAsks(); drawSteps(); }
    else if (d.pjWho) {
      const [i, key] = cut(d.pjWho);
      const s = job.steps[i];
      s.one = t.value === ONE;
      s.values[key] = s.one ? '' : t.value;
      drawSteps();
      page.querySelector(`[data-pj-find="${i}.${key}"], input[data-pj-v="${i}.${key}"]`)?.focus();
    } else if (d.pjV && t.tagName === 'SELECT') {
      const [i, key] = cut(d.pjV);
      job.steps[i].values[key] = t.value;
      if (key === 'about') drawSteps();
    } else return;
    drawSide();
  });
  // The find boxes: a group is added to the ones there, a user takes the place of the box.
  const boxAt = () => cut(document.activeElement?.dataset.pjFind || '0.');
  R.findadd.on(page, '[data-pj-find]', {
    items: () => {
      const [i, key] = boxAt();
      if (!['groups', 'keep'].includes(key)) return users.map((u) => ({ id: u.username, icon: 'user', name: u.name || u.username, sub: u.username, also: u.username }));
      const has = new Set(lines(ed.job.steps[i].values[key]).map((x) => x.toLowerCase()));
      return groups.map((g) => ({ id: g.dn, icon: 'users', name: g.name, sub: g.description || '', off: has.has(g.dn.toLowerCase()) ? 'Added' : '' }));
    },
    pick: (x) => {
      const [i, key] = boxAt();
      const s = ed.job.steps[i];
      s.values[key] = ['groups', 'keep'].includes(key) ? [...lines(s.values[key]), x.id].join('\n') : x.id;
      drawSteps();
      drawSide();
      setTimeout(() => page.querySelector(`[data-pj-find="${i}.${key}"]`)?.focus());
    },
    none: (q) => (['groups', 'keep'].includes(boxAt()[1]) ? `No group matches “${q}”.` : `No user matches “${q}”.`),
  });

  // Opens the page in Jobs (jobs.js): a new job, or one from the list. A page being filled in stays as it is when it is shown again.
  const openPage = async (id) => {
    if (ed && !wanted && (ed.job.id || 'new') === id) return;
    const flow = wanted;
    wanted = ed = null;
    page.innerHTML = '<div class="jb-eskel"></div>';
    if (panel.is('pjob')) panel.close();
    if (!may()) { leave(); return; }
    const list = (url, take) => R.keep(url, 60000).then(take).catch(() => []); // without a list, its find box finds nothing
    [places, groups, users] = await Promise.all([list('/api/ad/places', (x) => x.filter((p) => !p.fixed)), list('/api/ad/groups', (x) => x), list('/api/ad/users', (x) => x.users.filter((u) => !u.service)), load()]);
    if (page.hidden || R.where()[2]?.[1] !== id) return; // left while it read
    const was = id === 'new' ? null : jobOf(id);
    if (!was && (id !== 'new' || problem)) {
      toast(problem ? 'The job could not be opened.' : 'That job no longer exists.', problem, { tone: 'warn' });
      leave();
      return;
    }
    ed = { job: was ? formOf(was) : { id: null, name: '', about: '', goon: false, fields: [], steps: [] }, named: !!was, adding: false, was: was?.name || '', flow };
    drawPage();
    window.scrollTo(0, 0);
  };

  R.personJobs = {
    listed: () => data?.jobs, canManage: may, load, shows: (id) => panel.shows('pjob', id), open: (id) => openJob(jobOf(id)), has: (id) => !!jobOf(id), icon: (kind) => ICONS[kind],
    copy: copyJobs, del: delJobs, openPage, editing: () => !!ed, closePage: () => { ed = null; },
    forWorkflow: (id, flow) => { wanted = flow; location.hash = `#jobs/person/${id || 'new'}`; }, // from a workflow's page: { name, back, saved(id) }
    START, DAYS, dayWords, FIELD, sentence, fill, cn, lines, isDn,
  };
  R.flows = {
    listed: () => data && data.flows.map((w) => ({ id: w.id, name: w.name, trigger: START[w.when].text, where: START[w.when].on, runs: w.jobs.map((x) => x.name || '(deleted job)'), on: w.on, last: w.last?.at })),
    problem: () => problem, load, all: () => data?.flows || [], get: flowOf, save: saveFlow,
    shows: (id) => panel.shows('pflow', id), open: (id) => openFlow(flowOf(id)), edit: (id) => { location.hash = `#workflows/${id}`; }, run: (id) => R.personRun.open({ flow: id }), turn, del: delFlows,
    // From the Queue, and from a job's side panel: the workflow in the list, open in the panel.
    show: async (id) => {
      location.hash = '#workflows';
      await load();
      if (flowOf(id)) openFlow(flowOf(id));
      else toast('That workflow no longer exists.', '', { tone: 'warn' });
    },
  };
})();
