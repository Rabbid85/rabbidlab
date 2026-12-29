// The dashboards of Overview (Dashboard.cs): the list on the heading, new ones with a name, copying someone else's, and in a preview the role's or the person's. board.js arranges the one shown; home.js puts the two together.
(() => {
  const R = window.RabbidLab;
  const { $, get, send, toast } = R;
  const [which, preview, edit, copy, name, called, open, gone, shelf, save] = ['hm-which', 'hm-preview', 'hm-edit', 'hm-copy', 'hm-name', 'hm-called', 'hm-open', 'hm-delete', 'hm-shelf', 'hm-acts'].map($);
  const URL = '/api/me/dashboard';
  const of = (n) => `${n}'${n.endsWith('s') ? '' : 's'}`;

  // o: { board() (board.js), onPage(), note(text) }
  R.dashboards = (o) => {
    let all = [];
    let at = null; // the one shown: { id, kind: own, role or named, name, edit, open, by, layout }
    let chosen = ''; // picked here, ahead of what the server last said
    let from = null; // where New dashboard started, to go back to
    let last = null;
    let turn = 0; // goes up with every change here, so an older answer is not drawn over it
    const seen = () => R.me()?.preview;
    const title = (d) => (d.kind === 'own' ? (seen() ? `${of(seen().name)} dashboard` : 'Your dashboard') : d.name || 'New dashboard');
    const says = (d) => (d.kind === 'role' ? 'For everyone with this role' : d.kind === 'own' ? (seen() ? 'Only for them' : 'Only for you') : d.edit && !d.open ? (seen() ? 'Only for them' : 'Only for you') : `By ${d.edit && !seen() ? 'you' : d.by}, for everyone`);

    const draw = () => {
      const editing = o.board().on();
      which.firstElementChild.textContent = title(at);
      which.hidden = editing;
      preview.hidden = editing || !(R.me().previews || seen());
      edit.hidden = editing || !at.edit;
      copy.hidden = editing || (at.edit && !seen());
      copy.lastElementChild.textContent = seen() ? 'Copy to your Overview' : 'Make a copy';
    };
    // What the server has. Returns the layout to show; none is the page's own.
    const take = (got) => {
      last = got;
      all = got.boards;
      at = all.find((d) => d.id === (chosen || got.shown)) || all.find((d) => d.id === got.shown) || all[0];
      draw();
      o.note(got.note);
      return at.layout;
    };
    const go = (d) => {
      turn += 1;
      at = d;
      chosen = d.id;
      o.board().show(d.layout);
      draw();
      // A preview leaves the other person on the one they chose.
      if (!seen()) send(`${URL}/shown`, { id: d.id }).catch(() => { /* chosen again next time */ });
    };
    // A new one starts as the one that is shown, and is gone again if it is cancelled.
    const fresh = () => {
      from = at;
      at = { id: 'new', kind: 'named', name: '', edit: true, open: false, layout: at.layout };
      o.board().edit();
    };

    const ready = () => { save.querySelector('[data-bd-save]').disabled = at.kind === 'named' && !called.value.trim(); };
    const editing = (on) => {
      const named = on && at.kind === 'named';
      name.hidden = !named;
      name.parentElement.querySelector('h1').hidden = named;
      gone.hidden = !named || at.id === 'new';
      shelf.querySelector('h2').textContent = at.kind === 'own' && !seen() ? 'Add to your dashboard' : at.id === 'new' ? 'Add to this dashboard' : at.kind === 'role' ? `Add to the ${at.name} dashboard` : `Add to ${title(at)}`;
      if (named) {
        [called.value, open.checked] = [at.name, !!at.open];
        requestAnimationFrame(() => called.focus());
      }
      if (on) ready();
      draw();
    };
    const cancelled = () => { if (at.id === 'new') { at = from; draw(); } };
    const saved = async (lay) => {
      const d = at;
      const had = d.layout;
      const next = d.kind === 'named' ? { id: d.id, name: called.value.trim(), open: open.checked } : {};
      const { id } = await send(URL, { ...lay, ...next });
      turn += 1;
      const first = d.id === 'new';
      Object.assign(d, next, { layout: lay, id: first ? id : d.id });
      if (first) {
        d.by = seen()?.name || R.me().name;
        all.push(d);
        chosen = id;
        if (!seen()) send(`${URL}/shown`, { id }).catch(() => { /* chosen again next time */ });
      }
      if (d.kind === 'named') return toast(`${d.name} was saved.`, d.open ? 'Everyone can use it.' : '');
      if (!seen()) return toast('Dashboard saved.', 'Only yours changed.');
      // Someone else's: put back as it was from the toast.
      const undo = async () => {
        try {
          await send(URL, had || {});
          turn += 1;
          d.layout = had;
          if (at === d && !o.board().on()) o.board().show(had);
        } catch (e) {
          toast('The dashboard was not changed back.', e.message, { tone: 'warn' });
        }
      };
      return toast(`${d.kind === 'role' ? `The ${d.name} dashboard` : title(d)} was saved.`, d.kind === 'role' ? 'People with this role see it, unless they arranged their own.' : '', { action: { label: 'Undo', run: undo } });
    };
    const toMine = async () => {
      R.doing(copy, 'Copying');
      try {
        const had = await send(`${URL}/copy`, o.board().layout());
        toast('Copied to your Overview.', 'It is there when you stop the preview.', { action: { label: 'Undo', run: () => send(`${URL}/copy`, had).catch((e) => toast('Your Overview was not changed back.', e.message, { tone: 'warn' })) } });
      } catch (e) {
        toast('The dashboard was not copied.', e.message, { tone: 'warn' });
      } finally {
        R.doing(copy);
      }
    };

    which.addEventListener('click', () => R.picker.find(which, { key: 'dashboards', what: 'dashboards',
      top: at.kind === 'role' && seen()?.role ? [] : [{ key: '+', add: 'New dashboard…' }],
      items: all.map((d) => ({ key: d.id, name: title(d), sub: says(d), on: d === at })),
      pick: (id) => { if (id === '+') fresh(); else if (id !== at.id) go(all.find((d) => d.id === id)); } }));
    preview.addEventListener('click', () => R.preview.choose(preview));
    copy.addEventListener('click', () => (seen() ? toMine() : fresh()));
    called.addEventListener('input', ready);
    gone.addEventListener('click', () => {
      const d = at;
      R.sure(`Delete ${d.name}?`, d.open ? 'Everyone who uses it goes back to their own dashboard.' : 'You go back to your own dashboard.', 'Delete', async () => {
        try {
          await send(`${URL}/${encodeURIComponent(d.id)}/delete`);
        } catch (e) {
          toast('The dashboard was not deleted.', e.message, { tone: 'warn' });
          return;
        }
        all = all.filter((x) => x !== d);
        o.board().cancel();
        go(all[0]);
        toast(`${d.name} was deleted.`);
      });
    });
    // Changed by someone else, or in another browser, while the page is open.
    R.live({ page: () => o.onPage() && !!at && !o.board().on(), every: 30000, now: () => last,
      read: async () => { const t = turn; const got = await get(URL); return t === turn ? got : last; },
      draw: (got) => { const lay = take(got); if (!o.board().is(lay)) o.board().show(lay); } });
    return { take, editing, cancelled, saved };
  };
})();
