// What needs you (index.html #needs): a flask by your name that fills as things wait on you, and their list. Only what your roles let you act on counts. It reads what the page already has (computers, alert banners, the update) and asks only for the locked-out names.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, send, get, toast, sure, listed } = R;
  if (!$('needs')) return;

  const MOST = 3; // how many names a line says. With more it has no button: the line opens the page where each is seen first.
  let locks = []; // locked-out names, for someone who may unlock them
  let lines = [];
  let bubbled = -1; // the count the flask last bubbled for

  const some = (names) => `${names.length <= MOST ? listed(names) : `${names.slice(0, MOST).join(', ')} and ${names.length - MOST} more`}.`;
  const words = (n) => (n === 1 ? '1 thing needs you' : `${n} things need you`);
  // The liquid's shape inside the flask, with its surface at y.
  const liquid = (y) => { const dx = (y - 9.2) * 0.587; return `M${(10 - dx).toFixed(2)} ${y}H${(14 + dx).toFixed(2)}L19.4 18.4A1.7 1.7 0 0 1 17.9 21H6.1A1.7 1.7 0 0 1 4.6 18.4Z`; };

  const readLocks = async () => {
    if (!has('access.unlock')) return;
    try {
      locks = (await get('/api/settings/signin/locks')).locked || [];
    } catch {
      locks = []; // not said here: Settings, Sign-in says why
    }
    look();
  };

  // --- What each line does ---
  const approve = async (pcs) => {
    for (const c of pcs) await send(`/api/clients/${encodeURIComponent(c.id)}/approve`, {});
    toast(pcs.length === 1 ? `${pcs[0].computer} approved.` : `${pcs.length} computers approved.`, pcs.length === 1 ? 'It is in Devices now.' : some(pcs.map((c) => c.computer)));
    R.devices.reload();
  };
  const unlock = (l) => sure(`Unlock ${l.name}?`, `${l.name} can sign in again immediately. The failed attempt count is reset.`, 'Unlock', async () => {
    try {
      await send('/api/settings/signin/locks/unlock', { key: l.key });
      toast('Account unlocked.', l.name);
    } catch (err) {
      toast('Could not unlock the account.', err.message, { tone: 'warn' });
    }
    readLocks();
  }, { type: 'UNLOCK', safe: true });

  // --- The lines, from what the page knows now ---
  const look = () => {
    const out = [];
    const pcs = has('seats.approve') ? R.devices.computers().filter((c) => !c.approved) : [];
    if (pcs.length) {
      out.push({ icon: 'monitor', tone: 'amber', text: pcs.length === 1 ? '1 computer is waiting for approval' : `${pcs.length} computers are waiting for approval`, sub: some(pcs.map((c) => c.computer)),
        fix: pcs.length <= MOST ? 'Approve' : '', doing: 'Approving', run: () => approve(pcs), go: '#seats' });
    }
    const alarms = has('alerts.banner') ? R.alarms?.now() || [] : [];
    if (alarms.length) {
      out.push({ icon: 'alert', tone: 'red', text: alarms.length === 1 ? '1 alert is not acknowledged' : `${alarms.length} alerts are not acknowledged`,
        sub: alarms.length === 1 ? alarms[0].title : `${alarms[0].title}, and ${alarms.length - 1} more.`, fix: alarms.length === 1 ? 'Acknowledge' : 'Acknowledge all', doing: 'Acknowledging',
        run: () => R.alarms.ack(alarms.length === 1 ? alarms[0].id : ''), go: '#alerts' });
    }
    const ready = R.updateReady();
    if (ready) {
      out.push({ icon: 'updates', tone: 'accent', text: `${R.app()} ${ready} is ready to install`, sub: `The installation takes about a minute, and ${R.app()} is unavailable during it.`,
        fix: 'Install', doing: 'Installing', run: () => R.installUpdate(), go: '#settings/updates' });
    }
    if (locks.length) {
      out.push({ icon: 'lock', tone: 'amber', text: locks.length === 1 ? '1 account is locked out' : `${locks.length} accounts are locked out`,
        sub: locks.length === 1 ? `${locks[0].name}, after ${locks[0].wrong} failed attempts.` : some(locks.map((l) => l.name)), fix: locks.length === 1 ? 'Unlock' : '', run: () => unlock(locks[0]), go: '#settings/signin' });
    }
    lines = out;
    draw();
  };

  const role = () => { const roles = R.me()?.roles || []; return (roles.find((r) => r.id !== 'user') || roles[0])?.name || ''; };
  const list = () => {
    $('needs-menu').innerHTML = `<div class="needs-sec"><p class="needs-h">${esc(`As ${role()}${lines.length ? `, ${words(lines.length)}` : ''}`)}</p>`
      + (lines.length ? lines.map((t, i) => `<div class="needs-row" data-needs-go="${i}" tabindex="0"><span class="pic small needs-${t.tone}">${svg(t.icon)}</span><span class="needs-two"><b>${esc(t.text)}</b><small>${esc(t.sub)}</small></span>`
        + `${t.fix ? `<button type="button" class="small" data-needs-fix="${i}">${esc(t.fix)}</button>` : ''}</div>`).join('')
        : `<p class="needs-none">${svg('check')}Nothing needs you.</p>`) + '</div>';
  };
  const draw = () => {
    const n = lines.length;
    const flask = $('needs-flask');
    const y = [0, 17, 14.5, 12][Math.min(n, 3)];
    $('needs').hidden = !R.me();
    flask.classList.toggle('on', n > 0);
    flask.dataset.tip = n ? words(n) : 'Nothing needs you';
    $('needs-n').textContent = n || '';
    $('needs-liquid').setAttribute('d', n ? liquid(y) : '');
    flask.querySelectorAll('.needs-bub').forEach((b, i) => b.setAttribute('cy', String(y + 2 + i)));
    // It bubbles for a few seconds when more is waiting than before, and while pointed at: nothing moves for good.
    if (n > Math.max(bubbled, 0)) {
      flask.classList.remove('fresh');
      void flask.offsetWidth;
      flask.classList.add('fresh');
    }
    bubbled = n;
    if (!$('needs-menu').hidden) list();
  };

  // --- Opening and closing, as the account menu does ---
  const menu = (open) => {
    $('needs-menu').hidden = !open;
    $('needs-flask').setAttribute('aria-expanded', String(open));
    if (!open) return;
    list();
    readLocks(); // the one thing the page does not already know
  };
  $('needs-flask').addEventListener('click', () => menu($('needs-menu').hidden));
  // By the path the click took: a line that was just dealt with is no longer in the list to be found there.
  document.addEventListener('click', (e) => { if (!$('needs-menu').hidden && !e.composedPath().includes($('needs'))) menu(false); });
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || $('needs-menu').hidden) return;
    menu(false);
    $('needs-flask').focus();
  });
  $('needs-menu').addEventListener('click', async (e) => {
    const b = e.target.closest('[data-needs-fix]');
    const row = e.target.closest('[data-needs-go]');
    if (b) {
      const t = lines[Number(b.dataset.needsFix)];
      if (t.doing) R.doing(b, t.doing);
      try {
        await t.run();
      } catch (err) {
        if (!err.cancelled) toast('The operation failed.', err.message, { tone: 'warn' });
      }
      if (b.isConnected) R.doing(b);
      look();
    } else if (row) {
      menu(false);
      location.hash = lines[Number(row.dataset.needsGo)].go;
    }
  });
  $('needs-menu').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-needs-go]')) e.target.click(); });

  R.needs = { look };
  document.addEventListener('rabbidlab:me', () => { look(); readLocks(); });
  if (R.me()) { look(); readLocks(); }
})();
