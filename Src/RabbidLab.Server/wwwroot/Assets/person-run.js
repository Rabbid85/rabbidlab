// Running a job or a workflow on people (PeopleApi.cs): one window for Offboard, New user and Run, now or on a day, with a tick for each step. It also draws what a run did, day by day:
// in the Offboarding tab of a user's side panel, and in the panels of jobs and workflows (person-jobs.js). The Users list's Offboarding column is here too.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, count, listed, badge, panel, toast, send, get } = R;
  const lower = (u) => String(u || '').toLowerCase();

  // --- A run, day by day ---

  const STATE = { scheduled: ['Scheduled', 'grey'], running: ['Running', 'amber'], done: ['Completed', 'green'], failed: ['Failed', 'red'], cancelled: ['Cancelled', 'grey'] };
  const MARK = { done: 'check', skipped: 'dots', failed: 'alert' };
  const nextOf = (p) => p.stages.find((s) => ['scheduled', 'running'].includes(s.state) || (s.state === 'failed' && !s.resolved));
  // acts: what can be done with the next job, for the Offboarding tab.
  const timeline = (p, acts = () => '') => {
    const next = nextOf(p);
    return `<ol class="prun-tl">${p.stages.map((s) => {
      const [word, tone] = s.state === 'failed' && s.resolved ? ['Resolved', 'grey'] : STATE[s.state];
      const time = s.ranShown ? `${s.ranShown}${s.ranBy ? `, by ${s.ranBy}` : ''}` : s.shown;
      const steps = s.steps.filter((x) => !x.off).map((x) => `<li class="${x.state}">${MARK[x.state] ? svg(MARK[x.state]) : '<i></i>'}<span><b>${esc(x.line)}</b>${x.detail ? `<small>${esc(x.detail)}</small>` : ''}</span></li>`).join('');
      return `<li class="${s.state}${s === next ? ' next' : ''}"><p><b>${esc(s.name)}</b>${badge(word, tone)}</p><small>${esc(time)}</small>${s.problem ? `<small class="bad">${esc(s.problem)}</small>` : ''}<ul>${steps}</ul>${s === next ? acts(s) : ''}</li>`;
    }).join('')}</ol>`;
  };

  // --- The Users list: where each person's offboarding is ---

  const briefs = new Map(); // username → { status, state, next }
  const views = new Map(); // username → { plan, at }, for the tab
  let redraw = () => {};
  const load = async () => {
    try {
      const next = new Map((await get('/api/people/leaving')).map((b) => [lower(b.username), b]));
      if (JSON.stringify([...next]) === JSON.stringify([...briefs])) return;
      briefs.clear();
      next.forEach((b, k) => briefs.set(k, b));
      views.forEach((v) => { v.at = 0; }); // the open tab reads its own again
      redraw();
    } catch {
      // The column keeps what it showed.
    }
  };
  const brief = (u) => briefs.get(lower(u));
  const active = (u) => ['scheduled', 'running', 'failed'].includes(brief(u)?.state);
  const cell = (u) => {
    const b = brief(u);
    return b ? `<span class="prun-due ${b.state}">${svg(b.state === 'failed' ? 'alert' : b.state === 'done' ? 'check' : 'clock')}<span class="ell">${esc(b.status)}</span></span>` : '<span class="muted">-</span>';
  };
  const sortOf = (u) => { const b = brief(u); return b?.next ? new Date(b.next).getTime() : b ? Number.MAX_SAFE_INTEGER - 1 : Number.MAX_SAFE_INTEGER; };

  // --- The Offboarding tab ---

  const readView = async (u) => {
    const v = views.get(lower(u)) || { plan: undefined, at: 0 };
    views.set(lower(u), v);
    v.at = Date.now();
    try {
      const { plan } = await get(`/api/people/leaving/${encodeURIComponent(u)}`);
      if (JSON.stringify(plan) === JSON.stringify(v.plan)) return;
      v.plan = plan;
    } catch (err) {
      if (v.plan !== undefined) return; // what was read stays
      v.plan = { error: err.message };
    }
    redraw();
  };
  const planOf = (u) => views.get(lower(u))?.plan;
  const pane = (x) => {
    const u = x.username;
    const v = views.get(lower(u));
    if (!v || Date.now() - v.at > 30000) readView(u);
    const draw = (body, links = '') => `<section class="dw-sec" data-prun-user="${esc(u)}"><div class="dw-sec-head"><h3>Offboarding</h3><div class="dw-links">${links}</div></div>${body}</section>`;
    const p = v?.plan;
    if (p === undefined) return draw('<div data-skel="timeline:3"></div>');
    if (!p) return draw(`<p class="muted dw-empty">${esc(x.name || u)} has no offboarding.</p>`);
    if (p.error) return draw(`<p class="hint problem">${esc(p.error)}</p>`);
    const may = p.canChange && nextOf(p);
    const acts = (s) => (!may || s.state === 'running' ? '' : `<p class="prun-acts"><button type="button" class="small" data-prun-do="run">${svg(s.state === 'failed' ? 'restart' : 'play')}${s.state === 'failed' ? 'Retry' : 'Run now'}</button>`
      + `${s.state === 'failed' ? `<button type="button" class="small" data-prun-do="resolve">${svg('check')}Mark as resolved</button>` : ''}</p>`);
    return draw(`${timeline(p, acts)}<p class="hint">${esc(`Scheduled by ${p.by}. It runs with their permissions at that time.`)}</p>`,
      may ? `<button type="button" class="dw-link" data-prun-do="edit">${svg('edit')}Edit</button><button type="button" class="dw-link" data-prun-do="cancel">${svg('x')}Cancel the rest</button>` : '');
  };
  // Something ran, was scheduled or changed for these people: the lists, the Queue and the open panels read again.
  const told = (names, ran) => {
    names.forEach((u) => views.delete(lower(u)));
    load();
    if (ran) {
      R.forget();
      document.dispatchEvent(new CustomEvent('rabbidlab:undone')); // the Users list reads again
    }
    document.dispatchEvent(new CustomEvent('rabbidlab:offboarded', { detail: { users: names } }));
    document.dispatchEvent(new CustomEvent('rabbidlab:queue'));
  };
  // How a job went, as a toast: the step that failed and why, or that it is done, with Undo.
  const sayRan = (p, s) => {
    const bad = s.steps.find((x) => x.state === 'failed');
    if (s.state === 'failed') toast(`${s.name} failed for ${p.name}.`, bad ? `${bad.label}: ${bad.detail}` : s.problem || '', { tone: 'warn', action: { label: 'Queue', run: () => R.queue.open(`person:${p.id}~${s.n}`) } });
    else toast(`${s.name} completed.`, `For ${p.name}.${nextOf(p) ? ` Next: ${p.status}.` : ''}`, { action: s.changes.length && !s.created ? { label: 'Undo', run: () => R.undo([...s.changes].reverse()), changes: s.changes } : null });
  };
  panel.el.addEventListener('click', async (e) => {
    const b = e.target.closest('[data-prun-do]');
    const p = b && planOf(b.closest('[data-prun-user]')?.dataset.prunUser);
    if (!p?.id) return;
    const act = b.dataset.prunDo;
    const s = nextOf(p);
    if (act === 'edit') { open({ plan: p.id }); return; }
    const go = async () => {
      if (act === 'run') R.busy($('dw-body'), `Running ${s.name}`, p.name);
      try {
        const { plan } = await send(`/api/people/plans/${p.id}/${act}`);
        if (act === 'run') sayRan(plan, plan.stages.find((x) => x.n === s.n));
        else toast(act === 'cancel' ? 'The rest was cancelled.' : `${s.name} was marked as resolved.`, act === 'cancel' ? `No more jobs run for ${p.name}.` : nextOf(plan) ? `Next: ${plan.status}.` : '');
        told([p.username], act === 'run');
      } catch (err) {
        R.oops(err);
      } finally {
        if (act === 'run') R.busy($('dw-body'), '');
      }
    };
    if (act === 'cancel') R.sure('Cancel the rest of the offboarding?', `${listed(p.stages.filter((x) => x === s || x.state === 'scheduled').map((x) => x.name))} will not run for ${p.name}. What has already been done stays as it is.`, 'Cancel the rest', go);
    else go();
  });

  // --- The window ---

  const WEEKDAY = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
  const MONTH = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
  // Times are the server's, by its own clock and time zone: a Date here only carries the numbers.
  const parse = (s) => { const [d, t] = s.split('T'); const [y, m, dd] = d.split('-').map(Number); const [h, mi] = t.split(':').map(Number); return new Date(y, m - 1, dd, h, mi); };
  const two = (n) => String(n).padStart(2, '0');
  const fmt = (d) => `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())}T${two(d.getHours())}:${two(d.getMinutes())}`;
  const clock = (d) => `${d.getHours() % 12 || 12}:${two(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
  const plusDays = (d, n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n, d.getHours(), d.getMinutes());
  const longDay = (d) => `${MONTH[d.getMonth()]} ${d.getDate()}, ${d.getFullYear()}`;
  const dayAt = (d) => `${WEEKDAY[d.getDay()]}, ${MONTH[d.getMonth()].slice(0, 3)} ${d.getDate()} at ${clock(d)}`;

  // The window: { of ({flow}, {job} or {plan}), kind (first, last or hand), pick (which workflow is a choice), users (logon names), given (they came with it), look, stages, edit (the plan being changed),
  //   values (what is asked for), quick, at, off and set (by "job.step") }
  let W = null;
  let all = { users: [], places: [] };
  const dialog = $('prun-dialog');
  const body = $('prun-body');
  const J = () => R.personJobs;
  const many = () => W.users.length > 1;
  const person = () => (W.look?.people.length === 1 ? W.look.people[0] : null);
  const base = () => (W.quick !== 'now' ? W.at : W.look.now ? parse(W.look.now) : null);
  const locked = (s) => !!W.edit && !['scheduled', 'failed'].includes(s.state);
  const started = () => !!W.edit && W.edit.stages[0].state !== 'scheduled';
  const userOf = (v) => all.users.find((u) => [u.username, u.dn].some((x) => lower(x) === lower(v)));
  const nameOf = (v) => { const u = v && userOf(v); return u ? u.name || u.username : J().isDn(v) ? J().cn(v) : v; };
  const DAY_WORD = { first: 'Start date', last: 'Last day', hand: 'Run on' };

  // The days offered beside the date: now, the usual ones for a start or a last day, or any other.
  const quicks = () => {
    const now = parse(W.look.now);
    const at = (d, h) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), h, 0);
    const day = (weekday, h) => { const d = at(plusDays(now, (weekday - now.getDay() + 7) % 7), h); return d > now ? d : plusDays(d, 7); };
    if (W.kind === 'first') return [['now', 'Now', null], ['a', 'Tomorrow at 7:00 AM', at(plusDays(now, 1), 7)], ['b', 'Monday at 7:00 AM', day(1, 7)], ['pick', 'Another date and time', null]];
    const last = (y, m) => { const d = new Date(y, m + 1, 0, 17, 0); while (d.getDay() % 6 === 0) d.setDate(d.getDate() - 1); return d; };
    const month = last(now.getFullYear(), now.getMonth()) > now ? last(now.getFullYear(), now.getMonth()) : last(now.getFullYear(), now.getMonth() + 1);
    return [['now', 'Now', null], ...(at(now, 17) > now ? [['a', 'Today at 5:00 PM', at(now, 17)]] : []), ...(now.getDay() === 5 && at(now, 17) > now ? [] : [['b', 'Friday at 5:00 PM', day(5, 17)]]),
      ['c', 'Last working day of the month', month], ['pick', 'Another date and time', null]];
  };
  // What {Field} stands for here. With several people, what differs between them stays in words.
  const given = () => {
    const u = person();
    const day = base() ? longDay(base()) : '';
    const asked = Object.fromEntries((W.look.fields || []).map((f) => [f.label, f.kind === 'user' ? nameOf(W.values[f.label]) || '' : f.kind === 'ou' ? J().cn(W.values[f.label]) : W.values[f.label] || '']));
    const makes = W.stages[0]?.steps[0]?.kind === 'create';
    return { Name: u?.name || (many() ? 'their name' : makes ? 'the new user' : ''), 'Logon name': u?.username || (many() ? 'their logon name' : ''), Manager: u ? u.manager || '' : many() ? 'their manager' : '', 'Start date': day, 'Last day': day,
      'Started by': W.look.startedBy, ...(W.edit ? Object.fromEntries(Object.entries(W.edit.values).map(([k, v]) => [k, nameOf(v)])) : {}), ...asked };
  };

  // What a step finds for these people, and whether there is anything for it to do.
  const about = (s, words) => {
    const { people } = W.look;
    const empty = (keys) => keys.every((k) => !s.values[k] || !J().fill(s.values[k], words));
    if (s.kind === 'props' && empty(['title', 'department', 'company', 'office'])) return ['Nothing is filled in.', false];
    if (s.kind === 'manager' && s.values.manager && empty(['manager'])) return ['Nobody is selected.', false];
    if (s.kind === 'email' && !W.look.mail) return ['No email notification is set up in Settings.', false];
    if (s.kind === 'create' && W.look.joins?.length) return [`Also added to ${listed(W.look.joins)}, as set in Settings.`, true];
    if (!people.length) return ['', true];
    const u = person();
    const flat = (k) => people.flatMap((x) => x[k] || []);
    const homes = people.map((x) => x.home).filter(Boolean);
    switch (s.kind) {
      case 'signout': return [flat('signedIn').length ? `Signed in now to ${listed([...new Set(flat('signedIn'))])}.` : '', true];
      case 'hide': return W.look.exchange ? ['', true] : ['This domain has no Exchange attributes.', false];
      case 'reports': return flat('reports').length ? [`${listed(flat('reports').map((r) => r.name))} ${flat('reports').length === 1 ? 'reports' : 'report'} to ${u ? u.name : 'them'}.`, true] : people.some((x) => x.manager) ? ['', true] : [u ? `${u.name} has no manager and no direct reports.` : 'None of them has a manager or direct reports.', false];
      case 'ungroup': return flat('groups').length ? ['', true] : [u ? `${u.name} is only in the primary group.` : 'They are only in the primary group.', false];
      case 'computers': return flat('computers').length ? [`${listed(flat('computers').map((c) => c.name))}.`, true] : ['No computer has them as Managed by.', false];
      case 'archive': return homes.length ? [`${listed(homes)}.`, true] : [u ? `${u.name} has no home folder.` : 'None of them has a home folder.', false];
      case 'purge': return homes.length || W.edit ? ['', true] : [u ? `${u.name} has no home folder.` : 'None of them has a home folder.', false];
      case 'email': return J().fill(s.values.to, words) ? ['', true] : [u ? `${u.name} has no manager.` : 'There is nobody to email.', false];
      default: return ['', true];
    }
  };
  // What is set on a step for these people: typed or picked here, or as the job has it, with the OU and share used last when it leaves them open.
  const KEY = { reports: 'to', note: 'text', move: 'ou', ungroup: 'keep', archive: 'to' };
  const setOn = (s, at) => {
    if (W.set.has(at)) return W.set.get(at);
    const v = s.values[KEY[s.kind]] || '';
    if (s.kind === 'move' && !v) return W.look.moveTo || all.places.find((p) => /disabled|former|leaver/i.test(p.name))?.dn || '';
    if (s.kind === 'archive' && !v) return W.look.archiveTo || '';
    return v;
  };
  const groupsOf = () => { const seen = new Map(); W.look.people.forEach((u) => (u.groups || []).forEach((g) => seen.set(lower(g.dn), g))); return [...seen.values()].sort((a, b) => a.name.localeCompare(b.name)); };
  const ticked = (s, at, words) => (s.kind === 'create' ? true : W.off.has(at) ? !W.off.get(at) : W.edit ? !s.off : about(s, words)[1]);
  const opt = (v, label, now) => `<option value="${esc(v)}"${lower(v) === lower(now) ? ' selected' : ''}>${esc(label)}</option>`;
  // A list of OUs, with the window that shows them as a tree.
  const browse = (id, lead, attr, options, off = false) => `<span class="ou-row"><select id="${id}" data-ou-lead="${esc(lead)}" ${attr}>${options}</select><button type="button" data-browse-ou="${id}"${off ? ' disabled' : ''}>${svg('folder')}Browse…</button></span>`;
  const userOptions = (now) => all.users.filter((u) => u.enabled && !W.users.some((x) => lower(x) === lower(u.username))).map((u) => opt(u.dn, u.name || u.username, now)).join('');

  const stepRow = (s, si, i, words) => {
    const at = `${si}.${i}`;
    const on = ticked(s, at, words);
    const [note] = about(s, words);
    const v = setOn(s, at);
    const ran = ['done', 'skipped'].includes(s.state); // when its job failed at a later step
    const attr = `data-prun-set="${at}"${on && !ran ? '' : ' disabled'}`;
    let name = J().sentence(s, words);
    let right = '';
    let under = '';
    if (s.kind === 'create' && !J().fill(s.values.name, words).trim()) name = 'Create the user';
    if (s.kind === 'manager' && !on && s.values.manager) name = 'Set the manager';
    if (s.kind === 'reports' && (!W.look.people.length || W.look.people.some((x) => x.reports.length))) {
      name = 'Clear the manager and move direct reports to';
      // The job's own answer, such as {Manager}, is the first in the list when there is one for them.
      const own = s.values.to?.startsWith('{') && J().fill(s.values.to, words);
      right = `<select ${attr} aria-label="Direct reports move to">${own ? opt(s.values.to, own.charAt(0).toUpperCase() + own.slice(1), v) : ''}${opt('', 'Nobody', v)}${userOptions(userOf(v)?.dn || v)}</select>`;
    } else if (s.kind === 'reports') name = 'Clear the manager';
    if (s.kind === 'note') { name = 'Add a note'; right = `<input ${attr} value="${esc(W.set.has(at) ? v : J().fill(v, words))}" maxlength="512" placeholder="Note" autocomplete="off" aria-label="Note">`; }
    if (s.kind === 'move') {
      name = 'Move to';
      right = browse(`prun-ou-${si}-${i}`, 'Select the OU to move the user to.', `${attr} aria-label="Move to"`, `${opt('', 'Select an OU', v)}${v.startsWith('{') ? opt(v, J().fill(v, words), v) : ''}${all.places.map((p) => opt(p.dn, p.path || p.name, v)).join('')}`, !on || ran);
    }
    if (s.kind === 'archive') { name = 'Move the home folder to'; right = `<input ${attr} value="${esc(v)}" maxlength="200" placeholder="\\\\FS01\\Archive$" autocomplete="off" spellcheck="false" aria-label="Archive share">`; }
    if (s.kind === 'ungroup' && groupsOf().length) {
      const keep = new Set(J().lines(v).map(lower));
      name = 'Remove from groups';
      under = `<div class="prun-groups">${groupsOf().map((g) => `<label><input type="checkbox" data-prun-keep="${at}" value="${esc(g.dn)}"${keep.has(lower(g.dn)) ? '' : ' checked'}${on ? '' : ' disabled'}><span>${esc(g.name)}</span></label>`).join('')}</div>`;
    }
    return `<li class="prun-step${on ? '' : ' off'}"><label><input type="checkbox" data-prun-on="${at}"${on ? ' checked' : ''}${s.kind === 'create' || ran ? ' disabled' : ''}><span><b>${esc(name)}</b>${note ? `<small>${esc(note)}</small>` : ''}</span></label>${right}${under}</li>`;
  };
  const stageBlock = (s, si, words) => {
    const from = base();
    const date = from ? plusDays(from, s.days) : null;
    const time = locked(s) ? STATE[s.state][0] : !s.days && W.quick === 'now' && !started() ? 'Now' : date ? dayAt(date) : '';
    const least = si ? W.stages[si - 1].days : 0;
    const days = [...new Set([...J().DAYS, s.days])].filter((n) => n >= least).sort((a, b) => a - b);
    const pick = si && !locked(s) ? `<select data-prun-days="${si}" aria-label="Day">${days.map((n) => opt(String(n), J().dayWords(n, W.kind), String(s.days))).join('')}</select>` : '';
    return `<section class="prun-stage"><header><span><b>${esc(s.name)}</b><small>${esc(time)}</small></span>${pick}</header>${locked(s) ? '' : `<ul>${s.steps.map((x, i) => stepRow(x, si, i, words)).join('')}</ul>`}</section>`;
  };

  const row = (label, control, extra = '') => `<div class="prun-row${extra}"><span>${esc(label)}</span>${control}</div>`;
  const askedRow = (f) => {
    const v = W.values[f.label] || '';
    const attr = `data-prun-ask="${esc(f.label)}" aria-label="${esc(f.label)}"`;
    const control = f.kind === 'choice' ? `<select ${attr}><option value=""></option>${f.choices.map((c) => opt(c, c, v)).join('')}</select>`
      : f.kind === 'ou' ? browse(`prun-ask-${W.look.fields.indexOf(f)}`, `${f.label}.`, attr, `<option value=""></option>${all.places.map((p) => opt(p.dn, p.path || p.name, v)).join('')}`)
        : f.kind === 'user' ? (v ? `<span class="prun-chips">${chip(v, nameOf(v), `data-prun-unask="${esc(f.label)}"`)}</span>` : R.findadd.box(`data-prun-user-of="${esc(f.label)}"`, 'Find a user by name'))
          : `<input ${attr} type="${f.kind === 'date' ? 'date' : 'text'}" value="${esc(v)}" maxlength="400" autocomplete="off">`;
    return row(f.required ? f.label : `${f.label} (optional)`, control);
  };
  const chip = (id, name, attr) => `<span class="uchip pj-chip">${esc(name)}<button type="button" class="icon" ${attr} aria-label="Remove ${esc(name)}">${svg('x')}</button></span>`;
  const makes = () => (W.stages[0]?.steps[0]?.kind || '') === 'create';
  const whatRow = () => {
    if (!W.pick) return '';
    const flows = R.flows.all().filter((w) => w.on && w.when === W.kind);
    const jobs = W.kind === 'hand' ? (J().listed() || []).filter((j) => !j.makes) : [];
    if (W.kind !== 'hand' && flows.length < 2) return '';
    const now = W.of.flow ? `flow:${W.of.flow}` : W.of.job ? `job:${W.of.job}` : '';
    const list = (kind, xs) => xs.map((x) => opt(`${kind}:${x.id}`, x.name, now)).join('');
    return row(W.kind === 'hand' ? 'Run' : 'Workflow', `<select data-prun-what aria-label="What to run">${now ? '' : '<option value="">Select a job or workflow</option>'}${jobs.length ? `${flows.length ? `<optgroup label="Workflows">${list('flow', flows)}</optgroup>` : ''}<optgroup label="Jobs">${list('job', jobs)}</optgroup>` : list('flow', flows)}</select>`);
  };
  const whoRow = () => {
    if (makes() || (W.given && !many())) return '';
    if (W.given) return row('Users', `<span class="prun-names">${esc(listed(W.look.people.map((u) => u.name)))}</span>`);
    return row(many() ? 'Users' : 'User', `<span class="prun-chips">${W.users.map((u) => chip(u, nameOf(u), `data-prun-unuser="${esc(u)}"`)).join('')}${R.findadd.box('data-prun-user', W.users.length ? 'Add another user' : 'Find a user by name')}</span>`);
  };
  const whenRow = () => row(DAY_WORD[W.kind], `<span class="prun-when"><select data-prun-quick aria-label="${DAY_WORD[W.kind]}"${started() ? ' disabled' : ''}>${quicks().map(([k, label]) => opt(k, label, W.quick)).join('')}</select>`
    + `<input type="datetime-local" data-prun-at aria-label="Date and time" value="${fmt(base() || parse(W.look.now))}" min="${W.look.now}"${W.quick === 'now' || started() ? ' disabled' : ''}></span>`) + `<p class="prun-zone">${esc(`Server time, ${W.look.zone}`)}</p>`;

  // Why it cannot run yet, or ''. What is only missing because nothing was filled in yet is left to the greyed-out button.
  const why = () => {
    if (!W.stages.length) return ' ';
    if (!makes() && !W.users.length) return ' ';
    if (W.quick !== 'now' && !started() && !(W.at > parse(W.look.now)) && !(W.edit && fmt(W.at) === W.edit.dayLocal)) return 'Pick a time later than now.';
    if ((W.look.fields || []).some((f) => f.required && !(W.values[f.label] || '').trim())) return ' ';
    const words = given();
    const on = W.stages.flatMap((s, si) => (locked(s) ? [] : s.steps.map((x, i) => [x, `${si}.${i}`]).filter(([x, at]) => ticked(x, at, words))));
    if (!on.length) return 'Select at least one step.';
    if (on.some(([x, at]) => x.kind === 'move' && !setOn(x, at))) return 'Select the OU to move to.';
    if (on.some(([x, at]) => x.kind === 'archive' && !setOn(x, at).startsWith('\\\\'))) return 'Enter the archive share, such as \\\\FS01\\Archive$.';
    return '';
  };
  const drawFoot = () => {
    const wrong = why();
    const go = $('prun-go');
    const now = W.quick === 'now' && !started();
    R.say('prun-problem', wrong.trim());
    go.disabled = !!wrong;
    go.className = W.kind === 'last' && now && !W.edit ? 'danger solid' : 'primary';
    go.textContent = W.edit ? 'Save changes' : !now ? 'Schedule' : { first: 'Create user', last: 'Offboard now', hand: 'Run' }[W.kind];
  };
  const title = () => {
    const u = W.given && person();
    const what = W.of.flow ? R.flows.get(W.of.flow)?.name : (J().listed() || []).find((j) => j.id === W.of.job)?.name;
    if (W.edit) return W.kind === 'last' ? `Edit the offboarding of ${W.edit.name}` : `Edit ${W.edit.flowName || W.edit.stages[0].name} for ${W.edit.name}`;
    if (W.kind === 'first') return 'New user';
    if (W.kind === 'last') return u ? `Offboard ${u.name}` : W.given ? `Offboard ${count(W.users.length, 'user')}` : 'Offboard a user';
    return u ? `Run a job or workflow on ${u.name}` : `Run ${what || 'a job or workflow'}`;
  };
  const drawSteps = () => { const words = given(); body.querySelector('[data-prun="steps"]').innerHTML = W.stages.map((s, si) => stageBlock(s, si, words)).join(''); drawFoot(); };
  const draw = () => {
    const top = body.scrollTop;
    const { prunUser, prunAsk } = document.activeElement?.dataset || {}; // the box someone is typing in keeps the focus
    $('prun-title').textContent = title();
    body.innerHTML = `${whatRow()}${whoRow()}${W.stages.length ? whenRow() : ''}${(W.look.fields || []).map(askedRow).join('')}<div data-prun="steps"></div>`;
    drawSteps();
    body.scrollTop = top;
    if (prunUser !== undefined) body.querySelector('[data-prun-user]')?.focus();
    else if (prunAsk) body.querySelector(`[data-prun-ask="${CSS.escape(prunAsk)}"]`)?.focus();
  };

  // Reads what is run, and about the people it runs on. What was set by hand for the ones before stays when the same thing runs.
  const look = async (fresh = false) => {
    const mine = W;
    const n = (W.reading = (W.reading || 0) + 1);
    $('prun-go').disabled = true;
    if (!W.of.flow && !W.of.job && !W.of.plan) {
      W.look = { people: W.users.map((u) => ({ username: u, name: nameOf(u) })), fields: [] }; // nothing is picked to run yet
      draw();
      return;
    }
    const got = await send('/api/people/look', { flow: W.of.flow, job: W.of.job, plan: W.of.plan, users: W.users });
    if (W !== mine || W.reading !== n) return;
    W.look = got;
    if (got.plan) {
      Object.assign(W, { edit: got.plan, kind: got.plan.when, stages: got.plan.stages.map((s) => ({ ...s })), users: got.plan.username ? [got.plan.username] : [] });
      if (fresh) Object.assign(W, { quick: 'pick', at: parse(got.plan.dayLocal) });
    } else if (fresh) { W.stages = got.stages.map((s) => ({ ...s })); W.off.clear(); W.set.clear(); }
    draw();
  };
  const problem = (e) => { R.skeleton(body, ''); body.innerHTML = `<p class="hint problem">${esc(e.message)}</p>`; $('prun-go').disabled = true; };

  // of: { flow }, { job } or { plan }. users: logon names, when they came from the page.
  const open = async ({ users = [], kind = '', pick = false, ...of }) => {
    W = { of, users, given: users.length > 0 || !!of.plan, pick, kind, look: null, edit: null, stages: [], values: {}, quick: 'now', at: null, off: new Map(), set: new Map() };
    const mine = W;
    $('prun-title').textContent = 'Run';
    R.say('prun-problem', '');
    $('prun-go').disabled = true;
    R.skeleton(body, 'form', 5);
    if (!dialog.open) dialog.showModal();
    try {
      const [places, list] = await Promise.all([R.keep('/api/ad/places', 60000).catch(() => []), R.keep('/api/ad/users', 60000).then((x) => x.users).catch(() => []), R.flows.listed() ? null : R.flows.load()]);
      if (W !== mine) return;
      all = { places: places.filter((p) => !p.fixed), users: list.filter((u) => !u.service).sort((a, b) => (a.name || a.username).localeCompare(b.name || b.username)) };
      W.kind ||= of.flow ? R.flows.get(of.flow)?.when : (J().listed() || []).find((j) => j.id === of.job)?.makes ? 'first' : 'hand';
      $('prun-title').textContent = of.plan ? 'Edit' : title();
      await look(true);
    } catch (e) {
      if (W === mine) problem(e);
    }
  };
  // Offboard: the enabled workflow that starts when a user is offboarded. Someone already being offboarded opens what is left of theirs.
  const offboard = async (users) => {
    if (users.length === 1 && active(users[0])) {
      const plan = planOf(users[0]) || (await get(`/api/people/leaving/${encodeURIComponent(users[0])}`).catch(() => ({}))).plan;
      if (plan?.canChange && nextOf(plan)) { open({ plan: plan.id }); return; }
    }
    byKind('last', users);
  };
  const byKind = async (kind, users = []) => {
    if (!R.flows.listed()) await R.flows.load();
    const flow = R.flows.all().find((w) => w.on && w.when === kind);
    if (!flow && kind !== 'hand') { toast(kind === 'last' ? 'No offboarding workflow is enabled.' : 'No workflow for new users is enabled.', 'Enable one on the Workflows page, or make one.', { tone: 'warn', action: { label: 'Workflows', run: () => { location.hash = '#workflows'; } } }); return; }
    open({ flow: kind === 'hand' ? '' : flow.id, kind, users, pick: true });
  };

  const submit = async () => {
    const words = given();
    const changes = W.stages.flatMap((s, si) => (locked(s) ? [] : s.steps.map((x, i) => {
      const at = `${si}.${i}`;
      const v = KEY[x.kind] ? setOn(x, at) : null;
      return { stage: si, step: i, off: !ticked(x, at, words), value: v !== null && v !== (x.values[KEY[x.kind]] || '') ? v : null };
    })));
    const now = W.quick === 'now' && !started();
    const form = { ...(W.edit ? {} : { flow: W.of.flow, job: W.of.job, users: W.users, values: W.values }), when: now ? 'now' : fmt(W.at), days: W.stages.map((s) => s.days), changes };
    const { edit, kind } = W;
    const who = person()?.name || (many() ? count(W.users.length, 'user') : '');
    R.busy(dialog, edit ? 'Saving' : now ? { first: 'Creating the user', last: 'Offboarding', hand: 'Running' }[kind] : 'Scheduling', who);
    try {
      const { plans } = await send(edit ? `/api/people/plans/${edit.id}` : '/api/people/run', form);
      dialog.close();
      const [p] = plans;
      const ran = plans.filter((x) => x.stages[0].ran);
      const bad = ran.find((x) => x.stages[0].state === 'failed');
      if (edit) toast('Changes saved.', `${p.name}: ${p.status}.`);
      else if (bad) sayRan(bad, bad.stages[0]);
      else if (ran.length === 1) sayRan(p, p.stages[0]);
      else if (ran.length) toast(`${p.stages[0].name} completed.`, `For ${count(ran.length, 'user')}.`);
      else toast(`${p.flowName || p.stages[0].name} scheduled.`, `For ${plans.length > 1 ? count(plans.length, 'user') : p.name}, ${p.stages[0].shown}.`, { action: { label: 'Queue', run: () => R.queue.open(`person:${p.id}~${p.stages[0].n}`) } });
      told(plans.map((x) => x.username).filter(Boolean), !edit && ran.length > 0);
    } catch (e) {
      if (!e.cancelled) R.say('prun-problem', e.message);
    } finally {
      R.busy(dialog, '');
    }
  };

  dialog.addEventListener('click', (e) => {
    if (e.target.closest('#prun-cancel')) { dialog.close(); return; }
    if (!W?.look) return;
    const un = e.target.closest('[data-prun-unuser]');
    const unask = e.target.closest('[data-prun-unask]');
    if (e.target.closest('#prun-go')) submit();
    else if (un) { W.users = W.users.filter((u) => u !== un.dataset.prunUnuser); look().catch(problem); }
    else if (unask) { W.values[unask.dataset.prunUnask] = ''; draw(); }
  });
  dialog.addEventListener('close', () => { W = null; });
  dialog.addEventListener('change', (e) => {
    if (!W?.look) return;
    const t = e.target;
    const d = t.dataset;
    if (d.prunOn) { W.off.set(d.prunOn, !t.checked); drawSteps(); body.querySelector(`[data-prun-on="${d.prunOn}"]`)?.focus(); }
    else if (d.prunKeep) { W.set.set(d.prunKeep, [...body.querySelectorAll(`[data-prun-keep="${d.prunKeep}"]:not(:checked)`)].map((x) => x.value).join('\n')); drawFoot(); }
    else if (d.prunSet) { W.set.set(d.prunSet, t.value.trim()); drawFoot(); }
    else if (d.prunAsk) { W.values[d.prunAsk] = t.value; drawSteps(); }
    else if (d.prunDays) {
      const si = Number(d.prunDays);
      W.stages[si].days = Number(t.value);
      for (let i = si + 1; i < W.stages.length; i++) W.stages[i].days = Math.max(W.stages[i].days, W.stages[i - 1].days); // the ones after it are never before it
      drawSteps();
    } else if (d.prunQuick !== undefined) {
      W.quick = t.value;
      W.at = quicks().find(([k]) => k === t.value)[2] || W.at || plusDays(parse(W.look.now), 1);
      const box = body.querySelector('[data-prun-at]');
      box.disabled = t.value === 'now';
      box.value = fmt(base());
      drawSteps();
    } else if (d.prunAt !== undefined && t.value) {
      W.at = parse(t.value);
      W.quick = quicks().find(([, , at]) => at && fmt(at) === t.value)?.[0] || 'pick';
      body.querySelector('[data-prun-quick]').value = W.quick;
      drawSteps();
    } else if (d.prunWhat !== undefined) {
      const [k, id] = t.value.split(':');
      W.of = { [k]: id };
      look(true).catch(problem);
    }
  });
  dialog.addEventListener('input', (e) => {
    const { prunAsk, prunSet } = e.target.dataset;
    if (!W?.look || e.target.tagName !== 'INPUT') return;
    if (prunAsk) { W.values[prunAsk] = e.target.value; drawSteps(); }
    if (prunSet) { W.set.set(prunSet, e.target.value); drawFoot(); }
  });
  const found = (off) => all.users.map((u) => ({ id: u.username, icon: 'user', name: u.name || u.username, sub: u.username, also: u.username, off: off(u) }));
  R.findadd.on(body, '[data-prun-user]', { items: () => found((u) => (W.users.includes(u.username) ? 'Added' : '')), none: (q) => `No user matches “${q}”.`,
    pick: (x) => {
      if (W.users.length >= 50) { toast('Select up to 50 users.', '', { tone: 'warn' }); return; }
      W.users = [...W.users, x.id];
      look().catch(problem);
    } });
  R.findadd.on(body, '[data-prun-user-of]', { items: () => found(() => ''), none: (q) => `No user matches “${q}”.`, pick: (x) => { W.values[document.activeElement.dataset.prunUserOf] = x.id; draw(); } });

  R.personRun = { open, timeline, newUser: () => byKind('first'), runFor: (user) => byKind('hand', [user.username]) };
  R.offboard = { open: offboard, load, cell, sortOf, status: (u) => brief(u)?.status || '', has: (u) => !!brief(u), active, pane, onChange: (f) => { redraw = f; } };
})();
