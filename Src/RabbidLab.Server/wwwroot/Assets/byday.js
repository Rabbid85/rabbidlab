// What needs you on Overview, opened from the side: the alerts nobody has acknowledged, the domain checks that failed or the new network devices. The newest first, by day; a click opens one where it is.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, panel, count, closeX, toast, oops } = R;
  let opened = ''; // the line that is open

  const names = (xs) => (xs.length > 4 ? `${xs.slice(0, 3).join(', ')} and ${xs.length - 3} more` : R.listed(xs));
  const clock = (iso) => new Date(iso).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  const dayOf = (iso) => {
    const d = new Date(iso);
    const back = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(iso).setHours(0, 0, 0, 0)) / 86400000);
    return back === 0 ? 'Today' : back === 1 ? 'Yesterday' : d.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });
  };
  const text = (words) => (words ? `<p>${esc(words)}</p>` : '');
  const facts = (list) => `<dl>${list.filter(([, v]) => v).map(([k, v]) => `<div><dt>${k}</dt><dd>${esc(v)}</dd></div>`).join('')}</dl>`;

  // --- The three lists. A line: at (when, if that is known), tone, icon, title, who, body, fix (a button of Overview's) and acts: [label, what it does, whether it stands out] ---
  // The same alert on several computers is one line a day.
  const alertLines = () => {
    const by = new Map();
    for (const f of [...(R.alerts.waiting() || [])].sort((a, b) => new Date(b.at) - new Date(a.at))) {
      const id = `${dayOf(f.at)}|${f.kind.id}`;
      if (!by.has(id)) by.set(id, []);
      by.get(id).push(f);
    }
    return [...by].map(([id, fs]) => {
      const [f] = fs;
      const pcs = [...new Set(fs.map(R.overview.computerOf).filter(Boolean))];
      const one = fs.length === 1;
      const asks = one && f.approval === 'waiting';
      const who = names([...new Set(fs.map((x) => R.overview.computerOf(x)?.computer || x.subjectName || x.subject || x.title))]);
      return { id, at: f.at, tone: fs.some((x) => x.severity === 'critical') ? 'bad' : f.severity === 'warning' ? 'warn' : '', icon: f.kind.icon, title: f.kind.name,
        who, body: one ? text(who === f.title ? '' : f.title) + text(f.text) : `<ul>${fs.map((x) => `<li><button type="button" data-bd-fired="${esc(x.id)}"><time>${clock(x.at)}</time><span><b>${esc(x.title)}</b>${x.text ? `<small>${esc(x.text)}</small>` : ''}</span>${svg('right')}</button></li>`).join('')}</ul>`,
        fix: f.kind.fix ? R.overview.fix(f.kind.fix, pcs) : '',
        acts: [...(f.kind.id === 'net.new' && R.networkNow() ? [['See devices', () => open('network'), true]] : []), ...(asks ? [['Workflow waiting', () => R.alerts.openFired(f.id), true]] : []),
          ['Acknowledge', () => R.alerts.ack(fs.map((x) => x.id))], ...(one && !asks ? [['Details', () => R.alerts.openFired(f.id)]] : [])] };
    });
  };
  const again = async (key) => {
    toast('Running the domain checks again.', '', { stay: true, tone: 'work' });
    try {
      const s = (await R.checkDomain()).find((x) => x.key === key);
      toast(s?.tone === 'bad' ? `${s.name} still fails.` : 'The check passes now.', s?.now || '', s?.tone === 'bad' ? { tone: 'warn' } : {});
    } catch (e) {
      oops(e);
    }
  };
  const LISTS = {
    alerts: { icon: 'bell', title: (n) => count(n, 'alert'), sub: 'Nobody has acknowledged them yet.', page: ['Open Alerts', () => R.alerts.seeFired()], lines: alertLines, n: () => R.alerts.waiting()?.length || 0,
      all: ['Acknowledge all', () => R.alerts.ack(R.alerts.waiting().map((f) => f.id))] },
    domain: { icon: 'shield', title: (n) => `${count(n, 'check')} failed`, sub: 'Settings that leave the domain open to attack.', page: ['Open Domain health', () => { location.hash = '#ad/domain'; }],
      lines: () => (R.failedChecks() || []).map((s) => ({ id: s.key, tone: 'bad', icon: 'shield', title: s.name, who: s.now,
        body: text(s.about) + facts([['Now', s.now], ['Recommended', s.recommended]]) + (s.fix ? `<h4>What to do</h4>${text(s.fix)}` : ''),
        acts: [['Open the check', () => R.adOpen('domain', s.key), true], ['Run the check again', () => again(s.key)]] })) },
    network: { icon: 'radar', title: (n) => count(n, 'new device'), sub: 'On your network for the first time.', page: ['Open Network', () => { location.hash = '#network'; }],
      lines: () => {
        const { name, kind, may, known, open: details } = R.networkParts;
        return (R.networkNow()?.devices || []).filter((d) => d.isNew).sort((a, b) => new Date(b.first) - new Date(a.first)).map((d) => ({ id: d.id, at: d.first, tone: 'warn', icon: kind(d)[1], title: name(d), who: `${kind(d)[0]}, ${d.ip}`,
          body: facts([['Type', kind(d)[0]], ['IP address', d.ip], ['MAC address', d.mac], ['Vendor', d.vendor]]),
          acts: [...(may() ? [['Mark as known', () => known([d]), true]] : []), ['Details', () => details(d)]] }));
      },
      get all() { return R.networkParts.may() ? ['Mark all as known', () => R.networkParts.known(R.networkNow().devices)] : null; } },
  };

  // --- The panel ---
  const lineHtml = (t) => {
    const on = t.id === opened;
    return `<section class="${on ? 'on' : ''}"><button type="button" class="bd-line" data-bd-fold="${esc(t.id)}" aria-expanded="${on}">${t.at ? `<time>${clock(t.at)}</time>` : ''}<i class="${t.tone}">${svg(t.icon)}</i><span><b>${esc(t.title)}</b><small>${esc(t.who)}</small></span>${svg('chevron-down')}</button>`
      + `${on ? `<div class="bd-more">${t.body}<div class="bd-acts">${t.fix || ''}${t.acts.map(([label, , main], i) => `<button type="button" class="small${main && !t.fix ? ' primary' : ''}" data-bd-act="${i}">${label}</button>`).join('')}</div></div>` : ''}</section>`;
  };
  const draw = () => {
    if (!panel.is('byday')) return;
    const l = LISTS[panel.key];
    const lines = l.lines();
    if (!lines.length) { panel.close(); return; }
    const n = l.n?.() ?? lines.length;
    const days = [...new Set(lines.map((t) => (t.at ? dayOf(t.at) : '')))];
    const html = `<div class="bd"><header><i>${svg(l.icon)}</i><div><h2 id="dw-title">${l.title(n)}</h2><p>${l.sub}</p></div>${l.all && n > 1 ? `<button type="button" class="small" data-bd-all>${l.all[0]}</button>` : ''}${closeX}</header>`
      + `<div class="bd-list">${days.map((d) => (d ? `<h3>${d}</h3>` : '') + lines.filter((t) => (t.at ? dayOf(t.at) : '') === d).map(lineHtml).join('')).join('')}</div>`
      + `<footer><button type="button" data-bd-page>${l.page[0]}${svg('right')}</button></footer></div>`;
    if (html === drawn && panel.body.querySelector('.bd')) return;
    drawn = html;
    const top = panel.body.querySelector('.bd-list')?.scrollTop || 0;
    const at = [...panel.body.querySelectorAll('button')].indexOf(document.activeElement);
    panel.body.innerHTML = html;
    panel.body.querySelector('.bd-list').scrollTop = top;
    if (at >= 0) panel.body.querySelectorAll('button')[at]?.focus();
  };
  let drawn = '';
  const open = (id) => {
    opened = '';
    drawn = '';
    panel.body.innerHTML = '';
    panel.open('byday', id);
    draw();
    R.overview.draw();
  };
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('byday')) return;
    const on = (name) => e.target.closest(`[data-bd-${name}]`);
    const l = LISTS[panel.key];
    if (on('fold')) { const id = on('fold').dataset.bdFold; opened = opened === id ? '' : id; draw(); }
    else if (on('act')) l.lines().find((t) => t.id === opened)?.acts[Number(on('act').dataset.bdAct)]?.[1]();
    else if (on('fired')) R.alerts.openFired(on('fired').dataset.bdFired);
    else if (on('all')) l.all[1]();
    else if (on('page')) { panel.close(); l.page[1](); }
  });

  R.byday = { draw, toggle: (id) => { if (panel.shows('byday', id)) panel.close(); else open(id); } };
})();
