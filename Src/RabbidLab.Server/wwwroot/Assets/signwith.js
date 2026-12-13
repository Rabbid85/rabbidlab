// How an AD account signs in while company sign-in is on (CompanySignIn.cs): with the company, or with its password and code. Set on the account, in its panel, or for many at once from the People list (people.js).
(() => {
  const R = window.RabbidLab;
  const { esc, svg, send, toast, doing, say, initials, sameText: same } = R;
  const PASSWORD = 'Password and code';
  const WAYS = ['password', 'company'];
  const name = (co, way) => (way === 'company' ? co.name : PASSWORD);
  const shown = (x) => x.display || x.name;
  const first = (x) => shown(x).split(' ')[0];
  const listed = (xs) => (xs.length < 3 ? xs.join(' and ') : `${xs.slice(0, -1).join(', ')} and ${xs.at(-1)}`);
  const options = (co, way) => WAYS.map((k) => `<option value="${k}"${k === way ? ' selected' : ''}>${esc(name(co, k))}</option>`).join('');
  const short = (co, way) => (way === 'company' ? `The Sign in with ${co.word} button` : 'The AD password, then a code');

  // The Sign-in part of a person's panel: the box, and what the choice means for them.
  const fact = (label, value) => `<div class="dw-fact"><span class="l">${esc(label)}</span><span class="v">${value}</span></div>`;
  const section = (co, x) => {
    const way = x.p.signIn;
    const on = way === 'company';
    return `<div class="dw-facts sw-facts">${fact('Signs in with', (co.change ? `<select data-sw-way aria-label="Signs in with">${options(co, way)}</select>` : esc(name(co, way)))
      + `<small>${esc(on ? `${short(co, way)}. The password is not used here, except on the server itself.` : `${short(co, way)} from the authenticator app. The Sign in with ${co.word} button is refused.`)}</small>`)}`
      + fact('Second step', esc(on ? `Asked by ${co.word}. When ${co.word} skips it, ${R.app()} asks for its code.` : `A code from the authenticator app, asked by ${R.app()}.`))
      + fact(`If ${co.word} cannot be reached`, esc(on ? `${first(x)} cannot sign in until it can, or until this is set back to ${PASSWORD}.` : 'Nothing changes. The password and code still work.'))
      + fact(`Last signed in with ${co.word}`, x.p.companyLast ? esc(R.when(x.p.companyLast)) : 'Never') + '</div>';
  };

  // Sends the change and says what happened. Answers who changed; throws when it was not made.
  const set = async (co, people, way) => {
    const got = await R.devices.confirmed(() => send('/api/settings/signin/company/people', { usernames: people.map((x) => x.name), with: way }));
    const moved = people.filter((x) => got.changed.some((u) => same(u, x.name)));
    const many = moved.length > 1;
    if (!moved.length) toast('Nothing changed.', `${people.length > 1 ? 'They already sign' : `${shown(people[0])} already signs`} in with ${way === 'company' ? co.name : 'a password and a code'}.`);
    else {
      toast(`${moved.length > 3 ? `${moved.length} people` : listed(moved.map(shown))} ${many ? 'sign' : 'signs'} in with ${way === 'company' ? co.name : 'a password and a code'}.`,
        `From ${many ? 'their' : 'the'} next sign-in the ${way === 'company' ? 'password' : `${co.word} button`} is refused for ${many ? 'these accounts' : 'this account'}.`);
    }
    return moved;
  };

  // --- The window: a drawing of the change, as the Connect card is. What changes, to what (the box), for whom. ---
  let dlg = null;
  let cur = null; // { co, people, done } while it is open
  const wire = '<i class="sw-wire" aria-hidden="true"></i>';
  const q = (name) => dlg.querySelector(`[data-sw-${name}]`);
  const draw = () => {
    const { co, people } = cur;
    const way = q('to').value;
    const go = people.filter((x) => x.p.signIn !== way);
    const one = go.length === 1;
    q('under').textContent = short(co, way);
    q('says').textContent = !go.length ? `${people.length === 1 ? `${shown(people[0])} already signs` : 'They already sign'} in with ${way === 'company' ? co.name : 'a password and a code'}.`
      : `From ${one ? 'the' : 'their'} next sign-in ${one ? shown(go[0]) : go.length === people.length ? `these ${go.length} people` : `${go.length} of them`} ${one ? 'uses' : 'use'} `
        + (way === 'company' ? `the Sign in with ${co.word} button, and the password is refused here.` : `the AD password and a code, and the Sign in with ${co.word} button is refused.`)
        + (go.length < people.length ? ` The ${people.length - go.length === 1 ? 'other already does' : 'others already do'}.` : '');
    q('go').disabled = !go.length;
  };
  const build = () => {
    dlg = document.createElement('dialog');
    dlg.className = 'dialog sw-dialog';
    dlg.setAttribute('aria-labelledby', 'sw-title');
    dlg.innerHTML = `<button type="button" class="sw-x" data-sw-close aria-label="Close" data-tip="Close">${svg('x')}</button>`
      + `<div class="sw-map"><div class="sw-node what"><i class="sw-face">${svg('key')}</i><b>Change sign-in</b><span>How an account gets in to ${esc(R.app())}</span></div>${wire}`
      + `<label class="sw-node pick"><small>${svg('key')}Signs in with</small><select data-sw-to></select><span data-sw-under></span></label>${wire}<div class="sw-node who" data-sw-who></div></div>`
      + '<div class="sw-under"><h2 id="sw-title">Change sign-in</h2><p data-sw-says></p><p class="hint problem" id="sw-problem" role="alert" hidden></p></div>'
      + '<div class="dialog-foot"><button type="button" data-sw-close>Cancel</button><button type="button" class="primary" data-sw-go>Change</button></div>';
    document.body.append(dlg);
    q('to').addEventListener('change', draw);
    dlg.addEventListener('click', async (e) => {
      if (e.target.closest('[data-sw-close]')) { dlg.close(); return; }
      if (!e.target.closest('[data-sw-go]') || !cur) return;
      const { co, people, done } = cur;
      doing(q('go'), 'Changing');
      say('sw-problem', '');
      try {
        await set(co, people, q('to').value);
        dlg.close();
        done();
      } catch (err) {
        if (!err.cancelled) say('sw-problem', err.message);
      }
      doing(q('go'));
    });
    dlg.addEventListener('close', () => { cur = null; });
  };
  const change = (co, people, done) => {
    if (!dlg) build();
    cur = { co, people, done };
    const one = people.length === 1;
    q('who').innerHTML = `<i class="sw-face">${one ? esc(initials(shown(people[0]))) : svg('users')}</i><b>${esc(one ? shown(people[0]) : `${people.length} people`)}</b><span>${esc(one ? people[0].name : listed(people.map(first)))}</span>`;
    // Starts on the way that changes something: back to the password only when they are all on the company already.
    q('to').innerHTML = options(co, people.every((x) => x.p.signIn === 'company') ? 'password' : 'company');
    say('sw-problem', '');
    draw();
    dlg.showModal();
    q('to').focus();
  };


  R.signWith = { name, section, set, change, busy: () => !!dlg?.open || !!document.activeElement?.matches?.('[data-sw-way]') };
})();
