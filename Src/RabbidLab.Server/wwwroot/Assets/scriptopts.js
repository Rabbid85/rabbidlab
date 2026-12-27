// What a script asks for when it is run (ScriptOptions.cs): a list of services, one of a few, any of a few, a number or a text. Drawn and kept here for every place that runs a script:
// the job page (jobs.js), Run script and workflows (devices.js) and Imaging's setups (imaging.js). A step's values are { option: [values] }, as the server keeps them.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, send } = R;
  const SHOWN = 'services.shown'; // the services' display names, beside their names
  const lower = (s) => s.charAt(0).toLowerCase() + s.slice(1);

  // The values a script starts with. A step saved before the script had options has none: it gets what the script did then.
  const start = (script, saved) => {
    if (!script?.options?.length) return null;
    return Object.fromEntries([...script.options.map((o) => [o.key, [...(saved === undefined ? o.value : saved?.[o.key] ?? (saved ? o.value : o.before))]]), ...(saved?.[SHOWN] ? [[SHOWN, [...saved[SHOWN]]]] : [])]);
  };

  // What the script does with these values, as ScriptOptions.Title says it.
  const title = (script, set) => {
    if (!script?.says || !set) return script?.name || '';
    let words = script.says;
    for (const o of script.options) {
      if (!words.includes(`{${o.key}}`)) continue;
      const values = ((o.kind === 'services' && set[SHOWN]) || set[o.key] || []).map((v) => String(v).trim()).filter(Boolean);
      if (!values.length) return script.name;
      words = words.replace(`{${o.key}}`, () => (values.length > 2 ? `${values[0]} and ${values.length - 1} more services` : values.join(' and ')));
    }
    return words;
  };

  // What is still to be filled in, or nothing.
  const missing = (script, set) => {
    for (const o of script?.options || []) {
      const values = set?.[o.key] || [];
      const value = String(values[0] ?? '').trim();
      if (o.kind === 'services' && !values.length) return 'Select at least one service.';
      if (o.kind === 'ticks' && !values.length) return `Select at least one under ${o.label}.`;
      if (o.kind === 'text' && !value) return `Enter the ${lower(o.label)}.`;
      if (o.kind === 'text' && o.pattern && !new RegExp(o.pattern).test(value)) return `The ${lower(o.label)} is not valid.${o.hint ? ` Example: ${o.hint}` : ''}`;
      if (o.kind === 'number' && !(/^\d+$/.test(value) && Number(value) >= o.least && Number(value) <= o.most)) return `Enter a number from ${o.least} to ${o.most} under ${o.label}.`;
    }
    return '';
  };

  // How long it may run, in minutes: some choices take longer.
  const minutes = (script, set) => {
    const o = script?.options?.find((x) => x.minutes.length);
    return (o && o.minutes[o.choices.indexOf(set?.[o.key]?.[0])]) || script?.minutes || null;
  };
  const asks = (script) => (script?.options || []).map((o) => o.label).join(', ');

  // --- The services on the computers a script is for, asked of them now (ServicesApi.cs) and kept for a minute ---
  const KEEP = 60000;
  const read = new Map(); // the computers, as text -> { at, data, problem }
  const shownNow = new Set(); // the option lists on screen, told when services arrive
  const load = (where) => {
    const key = JSON.stringify(where);
    const had = read.get(key);
    if (had && (!had.at || Date.now() - had.at < KEEP)) return had;
    const now = { at: 0, data: had?.data || null, problem: '' };
    read.set(key, now);
    send('/api/devices/services', where).then((d) => { now.data = d; }).catch((e) => { now.problem = e.message; }).finally(() => {
      now.at = Date.now();
      shownNow.forEach((redraw) => redraw());
    });
    return now;
  };

  const finds = new WeakMap(); // a step's values -> { q: what is typed in Find a service, first: what was selected when the list was drawn }
  const findOf = (set) => { if (!finds.has(set)) finds.set(set, { q: '', first: [...(set.services || [])] }); return finds.get(set); };
  const state = (s) => {
    if (!s.on) return ['', ''];
    if (s.on === 1) return [`${s.stopped ? 'Stopped' : 'Running'} on ${s.computer}`, s.down];
    if (!s.stopped) return [`Running on all ${s.on}`, false];
    return [s.stopped === 1 ? `Stopped on ${s.computer}` : `Stopped on ${s.stopped} of ${s.on}`, s.down];
  };
  const service = (key, s, on, note) => {
    const [words, down] = note ? [note, false] : state(s);
    return `<label class="so-sv"><input type="checkbox" data-so-sv="${esc(key)}" value="${esc(s.name)}" data-shown="${esc(s.display)}"${on ? ' checked' : ''}><b>${esc(s.display)}</b><span class="so-sn">${esc(s.name)}</span>`
      + `<span class="so-run${down ? ' bad' : ''}">${esc(words)}</span></label>`;
  };
  const serviceRows = (key, set, where) => {
    const got = load(where);
    const { q, first } = findOf(set);
    if (!got.data) return got.at ? `<p class="so-none">${esc(got.problem || 'Could not read the services.')}</p>` : `<div class="so-none" aria-label="Reading the services">${R.skeleton.html('rows', 3)}</div>`;
    const t = q.trim().toLowerCase();
    const all = got.data.services;
    const has = (name) => all.some((s) => s.name.toLowerCase() === name.toLowerCase());
    const fits = (s) => `${s.display} ${s.name}`.toLowerCase().includes(t);
    // Selected ones these computers do not have stay in the list, so they can be cleared.
    const gone = (set.services || []).map((name, i) => ({ name, display: set[SHOWN]?.[i] || name })).filter((s) => !has(s.name) && fits(s));
    const rows = all.filter(fits).sort((a, b) => first.includes(b.name) - first.includes(a.name));
    const typed = t && !has(q.trim()) && !gone.some((s) => s.name.toLowerCase() === t) && !/[\\/*?]/.test(q)
      ? service(key, { name: q.trim(), display: q.trim() }, false, 'Use this service name') : '';
    return gone.map((s) => service(key, s, true, got.data.heard ? 'Not on these computers' : '')).join('') + rows.map((s) => service(key, s, set.services.includes(s.name))).join('') + typed;
  };
  // Which computers the list is from, when it is not all of them.
  const heardFrom = (where) => {
    const d = read.get(JSON.stringify(where))?.data;
    if (!d || d.heard >= d.of) return '';
    if (!d.heard) return 'None of these computers could be asked, so these are services Windows usually has. Type a name to use another one.';
    return `${count(d.of - d.heard, 'computer')} could not be asked, so services only found there are missing. Type a name to use one.`;
  };

  // The options of one root (a page or a window). of(key) gives { script, set } of the step with that key, where() the computers it is for, changed(key) says a value changed.
  const on = (root, { of, where, changed }) => {
    const option = (key, set, o) => {
      const at = `data-so="${esc(key)}" data-opt="${esc(o.key)}" aria-label="${esc(o.label)}"`;
      const value = set[o.key]?.[0] ?? '';
      if (o.kind === 'services') {
        return `<div class="so-o wide"><span>${esc(o.label)}</span><div class="so-svcs"><label class="so-find">${svg('search')}<input data-so-find="${esc(key)}" value="${esc(findOf(set).q)}" placeholder="Find a service" autocomplete="off" spellcheck="false" aria-label="Find a service"></label>`
          + `<div class="so-list" data-so-list="${esc(key)}">${serviceRows(key, set, where())}</div></div><p class="so-note" data-so-note${heardFrom(where()) ? '' : ' hidden'}>${esc(heardFrom(where()))}</p></div>`;
      }
      if (o.kind === 'ticks') {
        return `<div class="so-o wide"><span>${esc(o.label)}</span><div class="so-ticks">${o.choices.map((c) => `<label class="so-tick"><input type="checkbox" data-so-tick="${esc(key)}" data-opt="${esc(o.key)}" value="${esc(c)}"${set[o.key].includes(c) ? ' checked' : ''}>${esc(c)}</label>`).join('')}</div></div>`;
      }
      const control = o.kind === 'pick' ? `<select ${at}>${o.choices.map((c) => `<option${c === value ? ' selected' : ''}>${esc(c)}</option>`).join('')}</select>`
        : o.kind === 'number' ? `<span class="so-num"><input type="number" ${at} min="${o.least}" max="${o.most}" value="${esc(value)}">${esc(o.unit || '')}</span>`
          : `<input ${at} value="${esc(value)}" maxlength="200" placeholder="${esc(o.hint || '')}" autocomplete="off" spellcheck="false">`;
      return `<div class="so-o"><span>${esc(o.label)}</span>${control}</div>`;
    };
    const html = (key) => {
      const { script, set } = of(key) || {};
      return script?.options?.length && set ? `<div class="so-opts">${script.options.map((o) => option(key, set, o)).join('')}</div>` : '';
    };
    // Draws each services list again where it is, scrolled as it was.
    const lists = () => root.querySelectorAll('[data-so-list]').forEach((el) => {
      const step = of(el.dataset.soList);
      if (!step?.set) return;
      const top = el.scrollTop;
      const focused = el.contains(document.activeElement) ? document.activeElement.value : null;
      el.innerHTML = serviceRows(el.dataset.soList, step.set, where());
      el.scrollTop = top;
      if (focused !== null) [...el.querySelectorAll('input')].find((x) => x.value === focused)?.focus({ preventScroll: true });
      const note = el.closest('.so-o').querySelector('[data-so-note]');
      note.textContent = heardFrom(where());
      note.hidden = !note.textContent;
    });
    shownNow.add(lists);
    root.addEventListener('change', (e) => {
      const t = e.target;
      const key = t.dataset?.soSv ?? t.dataset?.soTick ?? t.dataset?.so;
      const step = key === undefined ? null : of(key);
      if (!step) return;
      const { script, set } = step;
      if (t.dataset.soSv !== undefined) {
        const names = set.services;
        const shown = set[SHOWN]?.length === names.length ? set[SHOWN] : [...names];
        const i = names.indexOf(t.value);
        if (t.checked && i < 0) { names.push(t.value); shown.push(t.dataset.shown); }
        if (!t.checked && i >= 0) { names.splice(i, 1); shown.splice(i, 1); }
        set[SHOWN] = shown;
      } else if (t.dataset.soTick !== undefined) {
        const o = script.options.find((x) => x.key === t.dataset.opt);
        set[o.key] = o.choices.filter((c) => (c === t.value ? t.checked : set[o.key].includes(c)));
      } else {
        set[t.dataset.opt] = [t.value.trim()];
      }
      changed(key);
    });
    root.addEventListener('input', (e) => {
      const t = e.target;
      if (t.dataset?.soFind !== undefined) {
        const step = of(t.dataset.soFind);
        findOf(step.set).q = t.value;
        t.closest('.so-svcs').querySelector('[data-so-list]').innerHTML = serviceRows(t.dataset.soFind, step.set, where());
      } else if (t.dataset?.so !== undefined && t.tagName === 'INPUT') {
        const step = of(t.dataset.so);
        if (!step) return;
        step.set[t.dataset.opt] = [t.value.trim()];
        changed(t.dataset.so);
      }
    });
    // Draws with every services list left where it was scrolled.
    const keep = (draw) => {
      const tops = [...root.querySelectorAll('[data-so-list]')].map((el) => [el.dataset.soList, el.scrollTop]);
      draw();
      tops.forEach(([key, top]) => { const el = root.querySelector(`[data-so-list="${CSS.escape(key)}"]`); if (el) el.scrollTop = top; });
    };
    return { html, keep, again: lists };
  };

  R.scriptOpts = { start, title, missing, minutes, asks, on };
})();
