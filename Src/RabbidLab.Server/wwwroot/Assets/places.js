// The computers a job (jobs.js) or a workflow for computers (workflows.js) is for: the Add computers or groups list, a line for each one added, the Run on condition, and the card at the side with the
// computers that come out of it. cat() gives the groups and computers (JobsApi.GroupRows, ComputerRows). A job or workflow here has all, groups, clients, if and ifText.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, toast } = R;

  // The conditions, as RunsOn.cs keeps them. Three of them take a text.
  const IF = [['always', 'Every one of them'], ['name', 'Computers named'], ['windows', 'OS name contains'], ['notwindows', 'OS name does not contain'], ['nobody', 'Computers with no user signed in']];
  const narrows = (j) => ['name', 'windows', 'notwindows'].includes(j.if);
  const matcher = (j) => {
    const text = (j.ifText || '').trim().toLowerCase();
    if (j.if === 'name') {
      const like = new RegExp(`^${text.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*').replace(/\?/g, '.')}$`, 'i');
      return (c) => like.test(c.computer);
    }
    if (j.if === 'windows') return (c) => (c.os || '').toLowerCase().includes(text);
    if (j.if === 'notwindows') return (c) => !(c.os || '').toLowerCase().includes(text);
    return j.if === 'nobody' ? (c) => !c.user : () => true;
  };

  // How well a name answers what is typed: 0 when it starts with it, 9 when it does not have it.
  const rank = (q, t) => { const x = String(t || '').toLowerCase(); return x.startsWith(q) ? 0 : x.split(/[\s.+-]+/).some((w) => w.startsWith(q)) ? 1 : x.includes(q) ? 2 : 9; };

  const SHOW = 100; // computers the list holds before "more"
  const MOST = 500; // computers added one by one

  R.places = (cat) => {
    const aboutPc = (c) => [c.os || 'Windows', !c.online ? 'Off' : c.user ? `${c.user} is signed in` : 'Nobody signed in'].join(' · ');
    const aboutPcs = (list) => { const off = list.filter((c) => !c.online).length; return `${count(list.length, 'computer')}${off ? ` · ${off} off` : ''}`; };
    // What can be added, each with a key: every computer ('all'), a group and the groups inside it ('g:' and its id), or one computer ('p:' and its id).
    const everyPc = () => ({ key: 'all', icon: 'devices', name: 'All computers', about: aboutPcs(cat().computers), up: [] });
    const groupPlace = (g) => ({ key: `g:${g.id}`, icon: 'folder', name: g.name, about: aboutPcs(cat().computers.filter((c) => c.chain.includes(g.id))), up: g.parent ? [g.parent] : [] });
    const pcPlace = (c) => ({ key: `p:${c.id}`, icon: /server/i.test(c.os || '') ? 'server' : 'monitor', name: c.computer, about: aboutPc(c), up: c.chain, pc: c });
    const nameOfGroup = (id) => cat().groups.find((g) => g.id === id)?.name;
    const has = (job, key) => (key === 'all' ? job.all : (key[0] === 'g' ? job.groups : job.clients).includes(key.slice(2)));
    // What already brings one along: All computers, or a group of the job that it is in.
    const broughtBy = (job, place) => (place.key === 'all' ? '' : job.all ? 'All computers' : nameOfGroup(place.up.find((g) => job.groups.includes(g))) || '');
    const of = (job) => [...(job.all ? [everyPc()] : []), ...job.groups.map((id) => cat().groups.find((g) => g.id === id)).filter(Boolean).map(groupPlace),
      ...job.clients.map((id) => cat().computers.find((c) => c.id === id)).filter(Boolean).map(pcPlace)];
    // The groups, then the computers, found by name, by who is signed in or by group. Names that start with what is typed come first.
    // One that reimages is not offered every computer or a server (erases), and Reimage computers takes no groups (only).
    const offers = (job, text, { only = false, erases = false } = {}) => {
      const q = text.trim().toLowerCase();
      const found = (list, also = () => 9) => list.map((p) => ({ p, at: Math.min(rank(q, p.name), also(p)) })).filter((x) => x.at < 9).sort((a, b) => a.at - b.at).map((x) => x.p);
      const groups = only ? [] : found([...(erases ? [] : [everyPc()]), ...cat().groups.map(groupPlace)]);
      const pcs = found(cat().computers.filter((c) => !(erases && c.never)).map(pcPlace).sort((a, b) => a.name.localeCompare(b.name)),
        (p) => (`${p.pc.user || ''} ${p.up.map(nameOfGroup).join(' ')}`.toLowerCase().includes(q) ? 3 : 9));
      if (q && !groups.length && !pcs.length) return `<p class="jb-cnone">Nothing matches “${esc(text.trim())}”.</p>`;
      const offer = (p) => {
        const added = has(job, p.key);
        const by = added ? '' : broughtBy(job, p);
        return `<button type="button" class="jb-ci${added || by ? ' in' : ''}${!q && !p.pc && p.up.length ? ' jb-deep' : ''}" data-pl-add="${esc(p.key)}"${by ? ' disabled' : ''}>${svg(p.icon)}<span><b>${esc(p.name)}</b><small>${esc(by ? `In ${by}` : p.about)}</small></span>`
          + `${added || by ? svg('check', 'jb-cck') : '<i></i>'}</button>`;
      };
      const heading = (name, list) => (only || !list.length ? '' : `<p class="jb-cg">${name}<small>${list.length}</small></p>`);
      return heading('Groups', groups) + groups.map(offer).join('') + heading('Computers', pcs) + pcs.slice(0, SHOW).map(offer).join('')
        + (pcs.length > SHOW ? `<p class="jb-cnone">${pcs.length - SHOW} more. Keep typing to narrow the list.</p>` : cat().computers.length ? '' : '<p class="jb-cnone">No approved computers yet.</p>');
    };
    return {
      of, has, offers,
      // The computers it comes down to, each once.
      on: (job) => cat().computers.filter((c) => job.all || job.clients.includes(c.id) || c.chain.some((g) => job.groups.includes(g))).filter(matcher(job)),

      // A line for each one added, groups first. erases: it reimages, so a server says that it is left alone.
      lines: (job, { erases = false, empty = '' } = {}) => of(job).map((p) => {
        const by = broughtBy(job, p);
        return `<li class="jb-step jb-pcl"><span class="jb-sic">${svg(p.icon)}</span><div class="jb-sb"><b>${esc(p.name)}</b>`
          + `<span class="muted ell">${esc(erases && p.pc?.never ? `${p.pc.never}, so it is not reimaged` : by ? `Already in ${by}` : p.about)}</span></div>`
          + `<button type="button" class="icon" data-pl-x="${esc(p.key)}" aria-label="Remove ${esc(p.name)}" data-tip="Remove">${svg('x')}</button></li>`;
      }).join('') || `<li class="jb-none">No computers yet. ${empty || 'Select Add computers or groups.'}</li>`,

      // Add computers or groups, and its list when it is open.
      button: (job, open, how = {}) => {
        const [name, find] = how.only ? ['Add computers', 'Find a computer or a person'] : ['Add computers or groups', 'Find a computer, a group or a person'];
        return `<button type="button" class="jb-add" data-pl-open aria-expanded="${open}">${svg('plus')}${name}</button>`
          + (open ? `<div class="jb-menu"><label class="jb-find">${svg('search')}<input data-pl-find placeholder="${find}" autocomplete="off" spellcheck="false" aria-label="${find}"></label><div class="jb-clist" data-pl-list>${offers(job, '', how)}</div></div>` : '');
      },
      // Adds one, or takes it out when it is there. False when no more can be added.
      toggle: (job, key) => {
        if (key === 'all') { job.all = !job.all; return true; }
        const list = key[0] === 'g' ? job.groups : job.clients;
        const at = list.indexOf(key.slice(2));
        if (at >= 0) list.splice(at, 1);
        else if (list.length < MOST) list.push(key.slice(2));
        else { toast(`You can add up to ${MOST} computers one by one.`, 'Add a group for more.', { tone: 'warn' }); return false; }
        return true;
      },

      // Which of them: [Computers named] [SHOP-*].
      condition: (job) => `<div class="jb-sentence jb-cond"><span>Run on</span><select data-pl-if aria-label="Which of them">${IF.map(([k, label]) => `<option value="${k}"${k === job.if ? ' selected' : ''}>${label}</option>`).join('')}</select>`
        + `${narrows(job) ? `<input data-pl-text value="${esc(job.ifText || '')}" maxlength="100" placeholder="${job.if === 'name' ? 'SHOP-*' : 'Server'}" autocomplete="off" spellcheck="false" aria-label="${job.if === 'name' ? 'Name, where * is a wildcard' : 'Text'}">` : ''}</div>`,
      // What the condition still needs, in words.
      unmet: (job) => (!narrows(job) || (job.ifText || '').trim() ? '' : job.if === 'name' ? 'Enter a computer name, for example SHOP-*.' : 'Enter the text to look for in the OS name.'),

      // The card at the side: how many, and the first of them with who is signed in.
      card: (list) => {
        const off = list.filter((c) => !c.online).length;
        return `<p class="jb-wsum"><b>${esc(count(list.length, 'computer'))}</b><span>${list.length - off} online · ${off} off</span></p>`
          + (list.length ? `<div class="jb-pcs">${list.slice(0, 7).map((c) => `<div class="jb-pc"><i class="${c.online ? 'on' : 'off'}"></i><b class="ell">${esc(c.computer)}</b>`
            + `<span class="ell">${esc(!c.online ? 'Off' : c.user ? `${c.user} is signed in` : 'Online')}</span></div>`).join('')}</div>` : '')
          + (list.length > 7 ? `<p class="jb-more">and ${list.length - 7} more</p>` : '');
      },
    };
  };
  R.places.rank = rank;
})();
