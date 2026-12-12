// The sign-in page (SignIn.cs): one form for first-run setup and for signing in. Before setup it creates the first local account or connects AD; afterwards the same form signs in. A signed-in visitor goes to the console.
(() => {
  // Try it's window (Settings, Sign-in, Company accounts) back from the company: Settings is told, and the window closes. Opened some other way, it goes to Settings.
  const came = new URLSearchParams(location.search);
  if (came.has('tried')) {
    try { new BroadcastChannel('rabbidlab-company').postMessage('tried'); } catch { /* Settings reads it again when it gets focus */ }
    window.close();
    setTimeout(() => location.replace('/#settings/signin'), 300);
    return;
  }
  const $ = (id) => document.getElementById(id);
  const headers = { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/json', Accept: 'application/json' };
  const KIND = 'rabbidlab-signin-kind'; // which way this browser signed in last
  // Setting up from another computer: the setup code, once typed, goes with every setup request (SetupCode.cs).
  let setupCode = '';
  const withCode = (h) => (setupCode ? { ...h, 'X-Rabbid-Lab-Setup': setupCode } : h);
  const getJson = async (url) => {
    const r = await fetch(url, { headers: withCode({ Accept: 'application/json' }) });
    return { ok: r.ok, status: r.status, body: await r.json().catch(() => ({})) };
  };
  const remember = (kind) => { try { localStorage.setItem(KIND, kind); } catch { /* private browsing */ } };
  const remembered = () => { try { return localStorage.getItem(KIND); } catch { return null; } };
  // The last person who signed in on this browser (picture.js keeps them here): greeted by name, with their picture or their initials and their user name filled in. Nothing is asked of the server. Not you? forgets them.
  const LAST = 'rabbidlab.lastperson';
  const plainAv = document.querySelector('.hello-av').innerHTML;
  const welcome = () => {
    let p = null;
    try { p = JSON.parse(localStorage.getItem(LAST) || 'null'); } catch { p = null; }
    const av = document.querySelector('.hello-av');
    const words = String(p?.name || p?.user || '').trim().split(/\s+/).filter(Boolean);
    $('not-me').hidden = !words.length;
    if (!words.length) return;
    $('heading').textContent = `Welcome back, ${words[0]}`;
    $('not-me').textContent = `Not ${words[0]}?`;
    av.classList.add('known');
    if (/^data:image\/(png|jpeg);base64,[A-Za-z0-9+/=]+$/.test(p.picture || '')) {
      av.classList.add('has-pic');
      av.style.setProperty('--pic', `url("${p.picture}")`);
      av.textContent = '';
    } else av.textContent = words.slice(0, 2).map((w) => w[0]).join('').toUpperCase();
    const box = $(p.source === 'ad' ? 'ad-user' : 'local-user');
    if (box && !box.value && typeof p.user === 'string') box.value = p.user;
  };
  $('not-me').addEventListener('click', () => {
    let user = '';
    try { user = JSON.parse(localStorage.getItem(LAST) || 'null')?.user || ''; localStorage.removeItem(LAST); } catch { /* nothing kept */ }
    const av = document.querySelector('.hello-av');
    av.classList.remove('known', 'has-pic');
    av.style.removeProperty('--pic');
    av.innerHTML = plainAv;
    $('heading').textContent = 'Welcome back';
    $('not-me').hidden = true;
    for (const id of ['ad-user', 'local-user']) if ($(id).value === user) $(id).value = '';
  });
  // Each input's border: a fieldset over the input whose legend opens a gap the width of the label, for the label to float into (signin.css). The legend text is kept in sync with the label.
  document.querySelectorAll('.input').forEach((box) => {
    const label = box.querySelector('.fld');
    const line = document.createElement('fieldset');
    line.className = 'in-line';
    line.setAttribute('aria-hidden', 'true');
    const words = line.appendChild(document.createElement('legend')).appendChild(document.createElement('span'));
    const same = () => { words.textContent = label.textContent; };
    same();
    new MutationObserver(same).observe(label, { childList: true, characterData: true, subtree: true });
    label.after(line);
  });

  const showError = (text) => {
    $('error').textContent = text;
    $('error').hidden = !text;
  };

  // The left side's time, date and day-progress bar: this computer's, like a lock screen. Updated every minute.
  const ink = document.createElement('canvas').getContext('2d');
  const clock = () => {
    const now = new Date();
    const time = $('side-time');
    time.textContent = new Intl.DateTimeFormat([], { hour: 'numeric', minute: '2-digit' }).formatToParts(now)
      .filter((p) => p.type !== 'dayPeriod').map((p) => p.value).join('').trim();
    // Large digits have side bearing (a 2 more than a 1): shift the first digit left by its own bearing so the time lines up with the date below.
    const style = getComputedStyle(time);
    ink.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
    time.style.marginLeft = `${Math.min(0, ink.measureText(time.textContent[0] || '0').actualBoundingBoxLeft)}px`;
    $('side-date').textContent = now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });
    const gone = Math.round(((now.getHours() * 60 + now.getMinutes()) / 1440) * 100);
    $('side-day-fill').style.width = `${gone}%`;
    $('side-day-text').textContent = `${now.toLocaleDateString([], { weekday: 'long' })} · ${gone}% of the day elapsed`;
    setTimeout(clock, 60000 - (Date.now() % 60000) + 50);
  };
  clock();
  // What moves behind the card: the lab's (Settings, Appearance), or what this browser picked at the page's foot.
  const Backdrop = window.RabbidLabBackdrop;
  const Theme = window.RabbidLabTheme;
  const BG = 'rabbidlab.backdrop';
  const showBackdrop = Backdrop.on(document.querySelector('canvas.backdrop'), { fit: true });
  let labBg = 'squares';
  let pickedBg = '';
  try { pickedBg = localStorage.getItem(BG) || ''; } catch { /* the lab's */ }
  if (!Backdrop.KINDS.some(([k]) => k === pickedBg)) pickedBg = '';
  const bgNow = () => pickedBg || labBg;
  const showBg = () => {
    showBackdrop(bgNow());
    $('look-name').textContent = Backdrop.KINDS.find(([k]) => k === bgNow())?.[1] || 'Squares';
  };
  // The quote on the left side: when it changes and which kind, as the lab set it. The button next to it shows another.
  const Quotes = window.RabbidLabQuotes;
  let quotes = [];
  let quoteAt = -1;
  const showQuote = (i, fade = false) => {
    const fig = $('side-quote');
    const put = () => {
      quoteAt = i;
      fig.hidden = i < 0;
      if (i < 0) return;
      $('quote-text').textContent = quotes[i][0];
      $('quote-by').textContent = quotes[i][1] || '';
      fig.classList.remove('swap');
    };
    if (!fade || fig.hidden) { put(); return; }
    fig.classList.add('swap');
    setTimeout(put, 200);
  };
  // Re-picked only when the lab's quote settings change, so the server's response never swaps the one on screen.
  let quoteKey = '';
  const quote = (brand) => {
    const key = JSON.stringify([brand.quote, brand.quoteKind, brand.quotes]);
    if (key === quoteKey) return;
    quoteKey = key;
    quotes = brand.quote === 'off' ? [] : Quotes.list(brand.quoteKind, brand.quotes);
    showQuote(Quotes.pick(quotes, brand.quote));
  };
  $('quote-next').addEventListener('click', () => showQuote(Quotes.pick(quotes, 'visit', quoteAt), true));
  const look = (brand) => {
    labBg = brand.background || 'squares';
    showBg();
    quote(brand);
  };
  look(window.RabbidLabBrand.now);

  // The page's foot: a pill that opens tiles of every background, each animated like the page (only while open), plus the themes.
  let tiles = [];
  const drawLook = () => {
    tiles.forEach((stop) => stop());
    $('look-bgs').replaceChildren(...Backdrop.KINDS.map(([k, name]) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'look-bg';
      b.dataset.kind = k;
      b.setAttribute('role', 'radio');
      b.setAttribute('aria-checked', String(k === bgNow()));
      b.innerHTML = '<canvas aria-hidden="true"></canvas><span></span>';
      b.lastChild.textContent = name;
      return b;
    }));
    tiles = [...$('look-bgs').querySelectorAll('canvas')].map((c) => Backdrop.run(c, c.parentElement.dataset.kind, { width: 240 }));
    const [, , lp] = Theme.THEMES.find(([t]) => t === 'light');
    const [, , dp] = Theme.THEMES.find(([t]) => t === 'dark');
    $('look-themes').replaceChildren(...Theme.THEMES.map(([k, name, page, , card]) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'look-th';
      b.dataset.pick = k; // not data-theme: that would put the theme's rules on the button
      b.setAttribute('role', 'radio');
      b.setAttribute('aria-checked', String(Theme.picked === k));
      b.innerHTML = '<i></i><span></span>';
      b.lastChild.textContent = name;
      b.firstChild.style.background = `linear-gradient(135deg, ${k === 'system' ? lp : page} 0 50%, ${k === 'system' ? dp : card} 50%)`;
      return b;
    }));
  };
  const lookOpen = (open) => {
    $('look-pop').hidden = !open;
    $('look-open').setAttribute('aria-expanded', String(open));
    if (open) drawLook();
    else {
      tiles.forEach((stop) => stop());
      tiles = [];
    }
  };
  $('look-open').addEventListener('click', () => lookOpen($('look-pop').hidden));
  document.addEventListener('pointerdown', (e) => { if (!$('look-pop').hidden && !$('look').contains(e.target)) lookOpen(false); });
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || $('look-pop').hidden) return;
    lookOpen(false);
    $('look-open').focus();
  });
  $('look-bgs').addEventListener('click', (e) => {
    const b = e.target.closest('.look-bg');
    if (!b) return;
    // The lab's own again: this browser follows the lab's from then on.
    pickedBg = b.dataset.kind === labBg ? '' : b.dataset.kind;
    try {
      if (pickedBg) localStorage.setItem(BG, pickedBg);
      else localStorage.removeItem(BG);
    } catch { /* this visit only */ }
    $('look-bgs').querySelectorAll('.look-bg').forEach((t) => t.setAttribute('aria-checked', String(t === b)));
    showBg();
  });
  $('look-themes').addEventListener('click', (e) => {
    const b = e.target.closest('.look-th');
    if (b) Theme.set(b.dataset.pick);
  });
  // Another theme: the background again in its colours, and the tiles too while they show.
  window.addEventListener('rabbidlab:theme', () => {
    showBg();
    if (!$('look-pop').hidden) drawLook();
  });

  // Signed out for being idle (console.js): said here, and signing in goes back to the page they were on.
  const idleFor = Number(new URLSearchParams(location.search).get('idle'));
  if (idleFor > 0) {
    $('idle-text').textContent = `You were signed out after ${idleFor % 60 ? `${idleFor} minutes` : idleFor === 60 ? '1 hour' : `${idleFor / 60} hours`} of inactivity.`;
    $('idle-note').hidden = false;
  }
  const home = () => {
    let back = '';
    try {
      back = sessionStorage.getItem('rabbidlab.back') || '';
      sessionStorage.removeItem('rabbidlab.back');
    } catch { /* none */ }
    return back.startsWith('#') ? `/${back}` : '/';
  };
  // Just signed in: flag it so the console plays its opening screen (not on a refresh). The card fades over the background, then the console's opening window appears on the same one.
  const enter = () => {
    try { sessionStorage.setItem('rabbidlab.signedin', '1'); } catch { /* it opens without it */ }
    document.body.classList.add('leaving');
    setTimeout(() => location.replace(home()), matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : 380);
  };

  const unreachable = (then) => `Could not connect to the server. Check that the Rabbid Lab service is running, then ${then}.`;
  // Posts a form with its button disabled meanwhile. Returns null if the server can't be reached (the page then says so). Includes the notice wording accepted in this tab, if any (see the notice below).
  const send = async (url, body, button) => {
    showError('');
    button.disabled = true;
    try {
      const r = await fetch(url, { method: 'POST', headers: withCode(headers), body: JSON.stringify({ ...body, notice: noticeHere() || undefined }) });
      const said = await r.json().catch(() => null);
      return { ok: r.ok, said, problem: said?.error || `The server returned HTTP ${r.status}. Try again.` };
    } catch {
      showError(unreachable('try again'));
      button.disabled = false;
      return null;
    }
  };

  // MFA after a correct password: the response is a ticket to send the code with, and nobody is signed in yet. MFA is required for everyone, so an account without it gets the QR code to enrol, and after a reset the one-time code too.
  let ticket = '';
  let appName = 'Rabbid Lab'; // the lab's own name once the page knows it
  const hideForms = () => ['setup-form', 'local-form', 'ad-form', 'co-ways', 'other-kind', 'admin-unlock'].forEach((id) => { $(id).hidden = true; });
  const askCode = (said) => {
    ticket = said.ticket;
    const setup = said.mfa === 'setup';
    hideForms();
    $('heading').textContent = setup ? 'Set up MFA' : 'Enter your code';
    $('lead').hidden = false;
    $('lead').textContent = !setup ? 'Enter the 6-digit code from your authenticator app.'
      : said.reset ? 'Your MFA was reset. Enter the one-time code you received, then scan the QR code with your authenticator app and enter the 6-digit code.'
        : 'Sign-in requires a code from an authenticator app, such as Microsoft Authenticator or Google Authenticator. Scan the QR code with the app, then enter the 6-digit code.';
    // Back from the company without its own second step: Rabbid Lab asks for its code instead, and says why.
    if (said.company && !said.reset) {
      $('lead').textContent = setup ? `${said.company} let you in without a second step, so ${appName} asks for its own. Scan the QR code with an authenticator app, then enter the 6-digit code.`
        : `${said.company} let you in without a second step this time, so ${appName} asks for its own. Enter the 6-digit code from your authenticator app.`;
    }
    $('mfa-reset').value = '';
    if (setup) {
      $('mfa-qr').innerHTML = said.setup.qr; // an SVG picture drawn by the server
      $('mfa-secret').textContent = said.setup.secret.replace(/(.{4})/g, '$1 ').trim();
    }
    $('mfa-code').value = '';
    // Rabbid Lab Dev, while Settings, Developer allows it: a checkbox to sign in without the code while testing.
    $('mfa-skip-row').hidden = !said.skip;
    $('mfa-skip').checked = false;
    resetShown = !!said.reset;
    skipping(setup);
    $('mfa-form').hidden = false;
    $('mfa-back').hidden = false;
    // It pops in where the form was (signin.css step-in).
    const body = document.querySelector('.card-body');
    body.classList.remove('step-in');
    void body.offsetWidth;
    body.classList.add('step-in');
    (said.reset ? $('mfa-reset') : $('mfa-code')).focus();
  };
  // With Skip ticked, the code boxes and the QR code step aside and the button says what it does.
  let setupShown = false;
  let resetShown = false;
  const skipping = (setup = setupShown) => {
    setupShown = setup;
    const skip = $('mfa-skip').checked;
    $('mfa-code-box').hidden = skip;
    $('mfa-setup').hidden = !setup || skip;
    $('mfa-reset-box').hidden = skip || !resetShown;
    $('mfa-go').textContent = skip ? 'Sign in without a code' : setup ? 'Enable and sign in' : 'Verify';
  };
  $('mfa-skip').addEventListener('change', () => skipping());
  $('mfa-back').addEventListener('click', () => location.reload());
  $('mfa-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    const skip = $('mfa-skip').checked && !$('mfa-skip-row').hidden;
    const r = await send('/api/signin/mfa', { ticket, code: skip ? null : $('mfa-code').value, reset: skip ? null : $('mfa-reset').value || null, skip }, $('mfa-go'));
    if (!r) return;
    if (r.ok && r.said?.notice) return notice(r.said.notice, r.said.ticket);
    if (r.ok) return enter();
    if (r.said?.again) return location.reload(); // the ticket ran out: the password again
    showError(r.problem);
    $('mfa-go').disabled = false;
    $('mfa-code').select();
  });

  // The risk notice (RiskNotice.cs): once per account, and again when its wording changes. It opens with the page if this browser hasn't accepted this wording; otherwise an account that hasn't accepted it gets it after the password. Decline opens nothing.
  const NOTICE = 'rabbidlab.notice'; // this browser's: { wording, prints } (older pages kept the wording alone)
  const NOTICE_HERE = 'rabbidlab.notice.here'; // this tab's: the wording accepted here, sent with the sign-in
  const noticeTaken = () => {
    try {
      const v = localStorage.getItem(NOTICE) || '';
      if (!v.startsWith('{')) return { wording: v, prints: [] };
      const o = JSON.parse(v);
      return { wording: String(o.wording || ''), prints: Array.isArray(o.prints) ? o.prints : [] };
    } catch { return { wording: '', prints: [] }; }
  };
  const noticeHere = () => { try { return sessionStorage.getItem(NOTICE_HERE) || ''; } catch { return ''; } };
  let noticeShown = null; // the notice as the server sent it
  let noticeTicket = ''; // set when it came after the password
  let noticeWhy = { note: '', changed: [] }; // the line at its top and the sections marked as changed
  // The notice takes the sign-in card's place and size, and keeps them as the window resizes.
  const place = () => {
    const card = document.querySelector('.signin-card').getBoundingClientRect();
    const high = Math.max(card.height, Math.min(440, innerHeight - 24));
    const box = { x: card.left, y: Math.max(12, Math.min(card.top, innerHeight - high - 12)), w: card.width, h: high };
    Object.entries(box).forEach(([k, v]) => $('rn').style.setProperty(`--rn-${k}`, `${Math.round(v)}px`));
  };
  // Reading progress. The current section is the one under a reading line that moves down the notice as it scrolls: at the top when opened, at the bottom when the end is reached. Sections before it are read; at the end all are, and the tick box enables.
  const reading = () => {
    const doc = $('rn-doc');
    const most = doc.scrollHeight - doc.clientHeight;
    const share = most > 2 ? Math.min(1, doc.scrollTop / most) : 1;
    const box = doc.getBoundingClientRect();
    const line = box.top + share * box.height;
    const sections = [...doc.querySelectorAll('.rn-sec')];
    let at = 0;
    sections.forEach((s, i) => { if (s.getBoundingClientRect().top <= line) at = i; });
    const read = share > 0.98 ? sections.length : at;
    [...$('rn-list').children].forEach((li, i) => { li.classList.toggle('read', i < read); li.classList.toggle('at', i === at); });
    $('rn-count').textContent = `${read} of ${sections.length} read`;
    if (share > 0.98 && $('rn-accept').disabled) {
      $('rn-accept').disabled = false;
      $('rn-tick').classList.remove('off');
      $('rn-tick-text').textContent = 'I understand and accept the risk';
    }
  };
  // Why it opens, from what was accepted before: on page open, the wording this browser accepted; after the password, what the server says about the account. With nothing accepted before, the page says nothing, and after the password it says the account hasn't accepted it.
  const whyNotice = (n, ticket) => {
    const was = noticeTaken();
    const before = ticket ? !!n.before : !!was.wording;
    const changed = ticket ? (n.changed || []) : was.prints.length ? n.sections.map((s, i) => (was.prints.includes(s.print) ? -1 : i)).filter((i) => i >= 0) : [];
    const note = before
      ? `This notice has changed. ${changed.length ? 'The changed sections are marked. ' : ''}Read it to the end and accept it again to keep using Rabbid Lab.`
      : ticket ? 'This account hasn\'t accepted this notice yet. Every account accepts it once, before its first sign-in.' : '';
    return { note, changed, before };
  };
  const notice = (n, ticket = '', why = whyNotice(n, ticket)) => {
    noticeShown = n;
    noticeTicket = ticket;
    noticeWhy = why;
    $('rn-title').textContent = n.title;
    $('rn-meta').textContent = `Notice version ${n.version}${why.before ? ' · Updated' : ''} · About a ${n.minutes} minute read`;
    const doc = $('rn-doc');
    doc.replaceChildren(...n.sections.map((s, i) => {
      const sec = document.createElement('section');
      sec.className = why.changed.includes(i) ? 'rn-sec changed' : 'rn-sec';
      const h = document.createElement('h3');
      h.textContent = `${i + 1}. ${s.heading}`;
      if (why.changed.includes(i)) h.append(Object.assign(document.createElement('em'), { className: 'rn-tag', textContent: 'Changed' }));
      const p = document.createElement('p');
      p.textContent = s.text;
      sec.append(h, p);
      return sec;
    }));
    if (why.note) {
      const line = document.createElement('p');
      line.className = 'rn-note';
      line.insertAdjacentHTML('beforeend', '<svg aria-hidden="true"><use href="#i-info"/></svg>');
      line.append(Object.assign(document.createElement('span'), { textContent: why.note }));
      doc.prepend(line);
    }
    doc.insertAdjacentHTML('beforeend', '<p class="rn-end"><svg aria-hidden="true"><use href="#i-check"/></svg>You reached the end.</p>');
    // Its sections, listed beside it: each goes to its section when clicked.
    $('rn-list').replaceChildren(...n.sections.map((s, i) => {
      const li = document.createElement('li');
      const go = document.createElement('button');
      go.type = 'button';
      go.dataset.section = String(i);
      go.insertAdjacentHTML('beforeend', '<i><svg aria-hidden="true"><use href="#i-check"/></svg></i>');
      go.append(Object.assign(document.createElement('span'), { textContent: s.heading }));
      li.append(go);
      return li;
    }));
    place();
    $('rn-error').hidden = true;
    $('rn-go').disabled = true;
    $('rn-decline').disabled = false;
    // Unticked each time it opens, so the tick and Continue always agree; reading() wakes the tick at the end.
    $('rn-accept').checked = false;
    $('rn-accept').disabled = true;
    $('rn-tick').classList.add('off');
    $('rn-tick-text').textContent = 'Scroll to the end to accept';
    $('rn').showModal();
    doc.scrollTop = 0;
    reading();
    doc.focus();
  };
  $('rn-doc').addEventListener('scroll', reading, { passive: true });
  addEventListener('resize', () => { if ($('rn').open) { place(); reading(); } });
  $('rn-list').addEventListener('click', (e) => {
    const go = e.target.closest('button');
    if (!go) return;
    const doc = $('rn-doc');
    doc.scrollTo({ top: doc.querySelectorAll('.rn-sec')[Number(go.dataset.section)].offsetTop - doc.offsetTop - 6, behavior: 'smooth' });
  });
  $('rn').addEventListener('cancel', (e) => e.preventDefault()); // Esc doesn't close it: accept or decline
  $('rn-accept').addEventListener('change', () => { $('rn-go').disabled = !$('rn-accept').checked; });
  const keepNotice = () => {
    try { localStorage.setItem(NOTICE, JSON.stringify({ wording: noticeShown.wording, prints: noticeShown.sections.map((s) => s.print) })); } catch { /* asked again next visit */ }
    try { sessionStorage.setItem(NOTICE_HERE, noticeShown.wording); } catch { /* asked after the password instead */ }
  };
  // Declined: the forms step aside for a line that says so, with the notice a click away.
  const declined = (on) => {
    document.body.classList.toggle('declined', on);
    $('declined-note').hidden = !on;
  };
  $('rn-go').addEventListener('click', async () => {
    // Before signing in: kept in this browser and sent with the password.
    if (!noticeTicket) {
      keepNotice();
      $('rn').close();
      declined(false);
      document.querySelector('form:not([hidden]) input:not([readonly])')?.focus();
      return;
    }
    $('rn-error').hidden = true;
    $('rn-decline').disabled = true;
    const r = await send('/api/signin/notice', { ticket: noticeTicket, accept: true }, $('rn-go'));
    if (r?.ok) {
      keepNotice();
      return enter();
    }
    if (r?.said?.again) return location.reload(); // the ticket ran out: the password again
    $('rn-error').textContent = r ? r.problem : unreachable('select Continue again');
    $('rn-error').hidden = false;
    $('rn-go').disabled = false;
    $('rn-decline').disabled = false;
  });
  $('rn-decline').addEventListener('click', async () => {
    if (!noticeTicket) {
      $('rn').close();
      declined(true);
      return;
    }
    // After the password: the half-made sign-in is dropped, and the page starts again with nobody signed in.
    $('rn-go').disabled = true;
    await send('/api/signin/notice', { ticket: noticeTicket, accept: false }, $('rn-decline'));
    location.replace('signin.html?declined=1');
  });
  $('declined-read').addEventListener('click', () => notice(noticeShown, noticeTicket, noticeWhy));
  const declinedNow = new URLSearchParams(location.search).has('declined');
  if (declinedNow) history.replaceState(null, '', 'signin.html');

  // The eye in a password box shows or hides what's typed.
  const reveal = (button, show) => {
    $(button.dataset.reveal).type = show ? 'text' : 'password';
    button.classList.toggle('on', show);
    button.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
  };
  document.querySelectorAll('[data-reveal]').forEach((button) => button.addEventListener('click', () => {
    reveal(button, $(button.dataset.reveal).type === 'password');
    $(button.dataset.reveal).focus();
  }));

  // A password that was sent isn't left in its box or showing: not behind the MFA step, and not after a wrong one.
  const PASSWORDS = ['local-password', 'local-confirm', 'ad-password'];
  const forget = () => {
    [...PASSWORDS, 'local-code', 'ad-code'].forEach((id) => { $(id).value = ''; });
    document.querySelectorAll('[data-reveal]').forEach((button) => reveal(button, false));
  };

  // Wrong passwords make the next try wait longer, and enough lock the name (SignInLocks.cs). The button counts the wait down. A locked name offers an administrator the code input, to send with the password.
  let counting = 0;
  const kindOf = (button) => button.form.id.split('-')[0]; // local or ad: what its boxes' ids start with
  const coded = (kind) => !$(`${kind}-code-box`).hidden;
  const codeOf = (kind) => (coded(kind) ? $(`${kind}-code`).value : undefined);
  // Back to a form that can be sent.
  const release = (button) => {
    clearInterval(counting);
    button.disabled = false;
    button.classList.remove('wait', 'fill', 'locked');
    button.style.removeProperty('transition');
    button.style.removeProperty('background-size');
    button.textContent = coded(kindOf(button)) ? 'Unlock and sign in' : button.dataset.words;
    $(`${kindOf(button)}-password`).disabled = false;
  };
  const hold = (button, said) => {
    const kind = kindOf(button);
    button.dataset.words ||= button.textContent;
    release(button);
    if (said?.locked && !coded(kind)) {
      button.disabled = true;
      button.classList.add('wait', 'locked');
      button.textContent = 'Locked out';
      $(`${kind}-password`).disabled = true;
      $('admin-unlock').hidden = false;
      return;
    }
    if (!said?.wait) return;
    // The fill is one CSS transition over the whole wait; only the words change, once a second.
    const until = Date.now() + said.wait * 1000;
    button.disabled = true;
    button.classList.add('wait', 'fill');
    button.style.setProperty('transition', 'none');
    button.style.setProperty('background-size', '0% 100%');
    void button.offsetWidth;
    button.style.setProperty('transition', `background-size ${said.wait}s linear`);
    button.style.setProperty('background-size', '100% 100%');
    const tick = () => {
      const left = Math.ceil((until - Date.now()) / 1000);
      if (left <= 0) return release(button);
      button.textContent = `${coded(kind) ? 'Try again in' : 'Retry in'}${left < 60 ? `${left} s` : `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}`}`;
    };
    tick();
    counting = setInterval(tick, 1000);
  };
  // A different name typed, or the other account kind picked: reset whatever was holding the form for the previous name.
  const fresh = (kind) => {
    const button = $(`${kind}-go`);
    if (!button.dataset.words) return;
    $(`${kind}-code-box`).hidden = true;
    $('admin-unlock').hidden = true;
    showError('');
    release(button);
  };
  ['local', 'ad'].forEach((kind) => $(`${kind}-user`).addEventListener('input', () => fresh(kind)));
  $('admin-unlock').addEventListener('click', () => {
    const kind = $('ad-form').hidden ? 'local' : 'ad';
    $(`${kind}-code-box`).hidden = false;
    $('admin-unlock').hidden = true;
    showError('');
    release($(`${kind}-go`));
    $(`${kind}-password`).focus();
  });

  const post = async (url, body, button) => {
    const r = await send(url, body, button);
    if (!r) return;
    forget();
    if (r.ok && !r.said?.mfa && !r.said?.notice) return enter();
    button.disabled = false;
    if (r.ok) return r.said.notice ? notice(r.said.notice, r.said.ticket) : askCode(r.said);
    showError(r.problem);
    hold(button, r.said);
  };

  // Caps Lock on while typing a password: the box says so, beside its eye (signin.css), so nothing moves.
  PASSWORDS.forEach((id) => {
    const warn = $(`${id}-caps`);
    const check = (e) => { warn.hidden = !e.getModifierState?.('CapsLock'); };
    ['keydown', 'keyup', 'mousedown'].forEach((type) => $(id).addEventListener(type, check));
    $(id).addEventListener('blur', () => { warn.hidden = true; });
  });

  // A combo box: typing filters the list (when typing is allowed), arrow keys move, Enter picks. A row is one line: a status dot (dots), its name, a short note (brief), and a tick on the one in use.
  const combo = ({ input, list, toggle, items, label, brief = () => '', tone = () => '', dots = false, empty, typing = true, pick }) => {
    let shown = [];
    let active = -1;
    let closing = 0; // the close that waits a moment after the box loses focus

    const render = (opening) => {
      if (!opening) list.classList.remove('fresh'); // the arrow keys redraw it: its rows don't come in again
      list.replaceChildren();
      if (!shown.length) {
        const li = document.createElement('li');
        li.className = 'empty';
        li.textContent = empty();
        list.append(li);
        return;
      }
      const inUse = input.value.trim().toLowerCase();
      shown.forEach((x, i) => {
        const li = document.createElement('li');
        li.id = `${list.id}-${i}`;
        li.setAttribute('role', 'option');
        li.setAttribute('aria-selected', String(label(x).toLowerCase() === inUse));
        li.classList.toggle('active', i === active);
        li.style.setProperty('--i', String(Math.min(i, 9))); // its turn to come in
        if (dots) li.append(Object.assign(document.createElement('i'), { className: tone(x) }));
        li.append(Object.assign(document.createElement('b'), { textContent: label(x) }));
        const about = brief(x);
        if (about) li.append(Object.assign(document.createElement('small'), { textContent: about, className: tone(x) }));
        li.insertAdjacentHTML('beforeend', '<svg aria-hidden="true"><use href="#i-check"/></svg>');
        li.addEventListener('mousedown', (e) => {
          e.preventDefault();
          choose(x);
        });
        list.append(li);
      });
      // Scroll the list only, never the page. On opening, the item before the chosen one sits whole at the top.
      const item = active >= 0 ? $(`${list.id}-${active}`) : null;
      if (item && opening) {
        list.scrollTop = item.previousElementSibling ? item.previousElementSibling.offsetTop - 4 : 0;
      } else if (item && item.offsetTop < list.scrollTop) {
        list.scrollTop = item.offsetTop;
      } else if (item && item.offsetTop + item.offsetHeight > list.scrollTop + list.clientHeight) {
        list.scrollTop = item.offsetTop + item.offsetHeight - list.clientHeight;
      }
    };

    const open = () => {
      clearTimeout(closing);
      const all = items();
      const text = input.value.trim().toLowerCase();
      const exact = all.some((x) => label(x).toLowerCase() === text);
      shown = (!typing || exact || !text ? all : all.filter((x) => `${label(x)} ${brief(x) || ''}`.toLowerCase().includes(text))).slice(0, 200);
      active = shown.findIndex((x) => label(x).toLowerCase() === text);
      list.classList.toggle('fresh', list.hidden); // just opened: its rows come in one after another
      list.hidden = false; // shown before drawing, so the chosen item can be scrolled to
      input.setAttribute('aria-expanded', 'true');
      render(true);
    };
    const close = () => {
      list.hidden = true;
      input.setAttribute('aria-expanded', 'false');
    };
    const choose = (x) => {
      input.value = label(x);
      close();
      pick?.(x);
    };

    input.addEventListener('focus', open);
    input.addEventListener('click', () => { if (list.hidden) open(); });
    input.addEventListener('blur', () => { closing = setTimeout(close, 120); });
    input.addEventListener('input', open);
    input.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        if (list.hidden) open();
        active = Math.max(0, Math.min(shown.length - 1, active + (e.key === 'ArrowDown' ? 1 : -1)));
        render(false);
      } else if (e.key === 'Enter' && !list.hidden && shown[active]) {
        e.preventDefault();
        choose(shown[active]);
      } else if (e.key === 'Escape') {
        close();
      }
    });
    // The arrow leaves the box its focus, so the list doesn't close under the click.
    toggle.addEventListener('mousedown', (e) => e.preventDefault());
    toggle.addEventListener('click', () => {
      if (!list.hidden) close();
      else if (document.activeElement === input) open();
      else input.focus();
    });
    return { refresh: () => { if (!list.hidden) open(); }, close };
  };

  // The marker in the domain controller box: which one Automatic would use now, or whether the chosen one answers.
  const short = (name) => name.split('.')[0].toUpperCase();
  const markServer = (controllers, server) => {
    const now = $('server-now');
    const chosen = controllers.find((c) => c.name === server);
    const nearest = controllers.find((c) => c.online);
    const text = server ? (chosen ? (chosen.online ? 'online' : 'unreachable') : '') : nearest ? `using ${short(nearest.name)}` : controllers.length ? 'none reachable' : '';
    now.textContent = text;
    now.hidden = !text;
    now.classList.toggle('off', server ? !!chosen && !chosen.online : !nearest);
    // The same, on the line above the account boxes when signing in.
    const dc = $('ad-context-dc');
    dc.textContent = server ? short(server) + (chosen && !chosen.online ? ' (unreachable)' : '')
      : nearest ? short(nearest.name) : controllers.length ? 'a domain controller (none reachable)' : 'the fastest domain controller';
    dc.classList.toggle('off', server ? !!chosen && !chosen.online : controllers.length > 0 && !nearest);
    dc.classList.toggle('unknown', !controllers.length);
  };

  // Update status at the foot of the card: checked on open and every 30 seconds, and every second during an update. Once Rabbid Lab answers with a different version, the page reloads.
  const watchUpdates = () => {
    let timer = null;
    let target = '';
    let under = false; // the last answer said an update is downloading or installing
    let running = ''; // the version that answered first: another one means it updated
    let since = 0; // when installing began
    let tick = null;
    // Shown only while something is happening: update available, waiting, downloading, installing or failed. Up to date and checking show nothing, so there is no pill.
    const say = (text, tone = '', offerInstall = false) => {
      $('update-text').textContent = text;
      $('update').className = `update ${tone}`;
      $('update').hidden = false;
      $('update-install').hidden = !offerInstall;
    };
    const quiet = () => {
      $('update').hidden = true;
    };
    // Every open page shows the bar while it updates, with the same numbers.
    const bar = (pct) => {
      $('update-bar').hidden = pct == null;
      if (pct != null) $('update-fill').style.width = `${Math.min(100, pct)}%`;
    };
    // The download fills two thirds of the bar; while Rabbid Lab is stopped to install, it advances over the minute that takes. Counted from when the server said installing began, like the console's pages.
    const installing = (forSeconds) => {
      if (forSeconds != null) since = Date.now() - forSeconds * 1000;
      since ||= Date.now();
      const move = () => bar(66 + 32 * (1 - Math.exp(-(Date.now() - since) / 12000)));
      move();
      say(`Installing version ${target}. This page reloads when the update is complete.`, 'busy');
      tick ||= setInterval(move, 250);
    };
    const draw = (u) => {
      target = u.available || target;
      under = ['waiting', 'downloading', 'installing'].includes(u.status);
      if (u.status === 'installing') return installing(u.installingFor);
      clearInterval(tick);
      tick = null;
      since = 0;
      bar(u.status === 'downloading' ? 4 + 62 * (u.total ? (u.downloaded || 0) / u.total : 0) : null);
      // Said only when it can be installed from here: most people who sign in can't install it, and would only ask.
      if (u.status === 'available' && u.installHere) say(`Version ${u.available} is available.`, 'busy', true);
      else if (u.status === 'available') quiet();
      else if (u.status === 'waiting') say(`Version ${u.available} will install shortly.`, 'busy');
      else if (u.status === 'downloading') say(`Downloading version ${u.available}…`, 'busy');
      else if (u.status === 'failed') say(`Version ${u.available} failed to install. Sign in for details.`, 'bad');
      else quiet();
    };
    const ask = async (opened = false, wait = false) => {
      clearTimeout(timer);
      let busy = under;
      try {
        const r = await fetch(`/api/update/watch?opened=${opened}&wait=${wait}`, { headers: { Accept: 'application/json' } });
        if (!r.ok) throw new Error(r.statusText);
        const u = await r.json();
        // Back as a new version: a full bar and the version for a moment, then the new page.
        if (running && u.version !== running) {
          clearInterval(tick);
          bar(100);
          say(`Update installed. Now running version ${u.version}.`, 'ok');
          return setTimeout(() => location.reload(), 1500);
        }
        running = u.version;
        draw(u);
        busy = u.checking || under;
      } catch {
        // No answer in the middle of an update means it is restarting as the new version. At any other time nothing is installing.
        if (under) installing();
      }
      timer = setTimeout(ask, busy ? 1000 : 30000);
    };
    $('update-install').addEventListener('click', async () => {
      say(`Starting the update to version ${target}…`, 'busy');
      bar(4);
      try {
        const r = await fetch('/api/update/watch/install', { method: 'POST', headers: { 'X-Rabbid-Lab': '1', Accept: 'application/json' } });
        const u = await r.json();
        if (r.ok) draw(u);
        else {
          bar(null);
          say(u.error || r.statusText, 'bad');
        }
      } catch {
        // The next look says where it stands.
      }
      ask();
    });
    ask(true, true); // opening the page has the server look on GitHub when its last look is a minute old
  };

  const start = async () => {
    const s = (await getJson('/api/signin')).body;
    if (s.user) return location.replace(home());
    const setup = !s.setUp;

    // The lab's own look: its colours (brand.js), its name in place of Rabbid Lab's, its icon in place of the mark.
    const brand = window.RabbidLabBrand.apply(s.brand);
    const product = s.product.replace(/ Dev$/, ''); // the DEV tag says it's Dev
    const name = brand.name || product;
    appName = name;
    document.title = (setup ? 'Set up ' : 'Sign in to ') + name;
    document.querySelectorAll('[data-product]').forEach((e) => { e.textContent = name; });
    // The tagline above the name, with what is known before sign-in. One that needs {username} or {name} isn't shown here.
    const tag = window.RabbidLabBrand.fill(brand.tagline, { hostname: s.machine, version: s.version, domain: s.domain });
    $('side-tag').textContent = tag || '';
    $('side-tag').hidden = !tag;
    look(brand);
    document.querySelectorAll('[data-version]').forEach((e) => {
      e.textContent = `${s.machine} · ${s.version}`;
      e.title = `${product} ${s.version} on ${s.machine} (${s.platform})`;
    });
    document.body.classList.toggle('is-dev', !!s.dev);
    // What changes between setting up and signing in: the words and the confirm box.
    $('heading').textContent = setup ? 'Set up' : 'Welcome back';
    if (!setup) welcome();
    $('other-kind').hidden = !setup && !s.domain;
    $('confirm-row').hidden = !setup;
    // For AD sign-in the domain and its DC show on one line under the button. Their inputs are in the form only during setup; when signing in they are in the Where you sign in window, opened by Change.
    $('ad-context').hidden = setup;
    if (!setup) $('where-boxes').append($('ad-where'));
    // The same line for a local account, where there is a domain to tell it from.
    $('local-context').hidden = setup || !s.domain;
    $('local-context-name').textContent = s.machine;
    $('local-go').textContent = setup ? 'Create account' : 'Sign in';
    $('ad-go').textContent = setup ? 'Connect and sign in' : 'Sign in';
    if (setup) {
      $('local-user').value = 'admin';
      $('local-password-label').textContent = 'Password (at least 8 characters)';// the box's name, in the box until it's typed in
      $('local-password').autocomplete = 'new-password';
    }
    // Panic mode: away from the server the forms step aside and the page gives nothing else away.
    document.body.classList.toggle('panic-away', s.panic === 'away');
    $('panic-away').hidden = s.panic !== 'away';
    $('panic-here').hidden = s.panic !== 'here';
    if (s.panic === 'away') $('heading').textContent = 'Sign-in is turned off';

    // The Domain and Domain controller inputs. A domain can be typed or picked: any domain during setup; when signing in, only one accounts can sign in from (the configured one, the rest of its forest, and trusted domains), decided by the server.
    let domains = setup ? [] : [s.domain];
    let controllers = [];
    let server = setup ? '' : s.server || ''; // empty is Automatic
    let lookedUp = '';
    let good = setup ? '' : s.domain; // signing in: the last domain the server took
    const whereError = (text) => {
      $('where-error').textContent = text;
      $('where-error').hidden = !text;
    };
    let started = false;
    let asked = 0; // counts the controller lookups, so only the last one's answer shows
    const domain = () => $('ad-domain').value.trim();
    const showServer = () => markServer(controllers, server);
    // No domain controller answers: the server's warning over the form, with why (a VPN, DNS or the network).
    let why = null;
    let again = 0;
    const showNet = () => {
      const on = !setup && showing === 'ad' && !!why;
      $('net-note').hidden = !on;
      if (!on) return;
      $('net-head').textContent = why.title;
      $('net-text').textContent = why.text;
    };

    // quiet: asked again while none answer, so the box and its marker don't blank meanwhile.
    const loadControllers = async (quiet = false) => {
      const mine = ++asked;
      clearTimeout(again);
      if (!quiet) {
        controllers = [];
        showServer();
      }
      if (!domain()) return;
      const url = `${setup ? '/api/setup/directory/controllers' : '/api/signin/controllers'}?domain=${encodeURIComponent(domain())}`;
      const r = await getJson(url).catch(() => null);
      if (mine !== asked) return; // the domain changed meanwhile
      // Signing in with a typed domain accounts can't sign in from: the server says why and the input reverts to the last accepted one.
      if (!setup && r && !r.ok && r.body.error && domain().toLowerCase() !== good) {
        whereError(r.body.error);
        $('ad-domain').value = good;
        domainChanged();
        return;
      }
      if (!setup && r?.ok) good = domain().toLowerCase();
      controllers = r?.ok ? r.body.controllers : [];
      why = r?.ok ? r.body.why || null : null;
      showServer();
      showNet();
      serverBox.refresh();
      // Until one answers, asked again every 10 seconds, so the warning goes once the VPN is off.
      if (why) again = setTimeout(() => loadControllers(true), 10000);
    };
    const domainChanged = () => {
      if (domain().toLowerCase() === lookedUp) return;
      lookedUp = domain().toLowerCase();
      // A new domain starts on Automatic, except the one set up, which keeps its own controller.
      server = !setup && domain() === s.domain ? s.server || '' : '';
      $('ad-server').value = server || 'Automatic';
      $('ad-context-domain').textContent = domain();
      loadControllers();
    };

    const domainBox = combo({
      input: $('ad-domain'), list: $('domain-list'), toggle: $('domain-open'),
      items: () => domains, label: (d) => d,
      empty: () => (setup ? 'No domains found from this computer. Enter the domain name.' : 'No domain in the list matches. Press Enter to use the one you typed.'),
      pick: () => {
        whereError('');
        home = null; // picked by hand: this is where the page is now
        domainChanged();
      },
    });
    // A typed domain is applied on blur or Enter. When signing in, an empty input reverts to the last domain.
    const typedDomain = () => {
      whereError('');
      home = null;
      if (!setup) $('ad-domain').value = domain().toLowerCase() || good;
      domainChanged();
    };
    $('ad-domain').addEventListener('change', typedDomain);
    if (!setup) {
      $('ad-domain').addEventListener('keydown', (e) => {
        if (e.key !== 'Enter' || e.defaultPrevented) return; // Enter on a row of the list picked that row
        domainBox.close();
        typedDomain();
      });
    }

    const serverBox = combo({
      input: $('ad-server'), list: $('server-list'), toggle: $('server-open'), typing: false,
      items: () => [{ auto: true }, ...controllers],
      label: (c) => (c.auto ? 'Automatic' : c.name),
      // Automatic is the fastest domain controller that answers at each sign-in: its row says which one that is now.
      brief: (c) => {
        if (c.auto) {
          const nearest = controllers.find((x) => x.online);
          return nearest ? `Currently ${short(nearest.name)}` : '';
        }
        return c.online ? `${c.ms} ms` : 'Unreachable';
      },
      tone: (c) => (c.auto ? '' : c.online ? 'ok' : 'bad'),
      dots: true,
      empty: () => 'Enter the domain first.',
      pick: (c) => {
        home = null;
        server = c.auto ? '' : c.name;
        showServer();
      },
    });
    $('ad-server').value = server || 'Automatic';

    // Opening Active Directory the first time: during setup, the domains this computer can find; then the domain's DCs.
    const startDirectory = async () => {
      if (started) return;
      started = true;
      if (setup) {
        if (s.thisDomain) $('ad-domain').value = s.thisDomain;
        const r = await getJson('/api/setup/directory/domains').catch(() => null);
        domains = r?.ok ? r.body.domains : [];
        if (!domain() && domains.length) $('ad-domain').value = domains[0];
        domainBox.refresh();
      } else {
        $('ad-domain').value = s.domain;
        $('ad-context-domain').textContent = s.domain;
      }
      if (domain()) domainChanged();
    };

    // One way shows at a time; the link under the button switches to the other. With the company's sign-in on, AD accounts use its button ('co'), except on the server itself, where it sits under the AD form.
    const co = !setup && s.panic !== 'away' ? s.company : null;
    const domainWay = co?.only ? 'co' : 'ad';
    if (co) {
      $('co-mark').className = `co-mark ${co.kind === 'google' ? 'g' : 'ms'}`;
      $('co-word').textContent = `Sign in with ${co.word}`;
      $('co-go').addEventListener('click', () => { remember(domainWay); $('co-go').classList.add('going'); });
    }
    let showing = 'local';
    const choose = (kind, focus = true) => {
      showing = kind;
      $('local-form').hidden = kind !== 'local';
      $('ad-form').hidden = kind !== 'ad';
      $('co-ways').hidden = !co || kind === 'local';
      // Sign-in with a domain configured has no lead text: the line under the button says which account it is, so switching kinds moves nothing.
      const lead = setup ? (kind === 'ad' ? 'Connect to your Active Directory domain.' : 'Create the administrator account.')
        : kind === 'co' ? 'Sign in with your work account.' : s.domain ? '' : 'Sign in with your local account.';
      $('lead').textContent = lead;
      $('lead').hidden = !lead;
      $('other-kind').textContent = kind !== 'local' ? 'Use a local account instead' : domainWay === 'co' ? `Sign in with ${co.word} instead` : 'Use Active Directory instead';
      $('other-kind').classList.toggle('to-ad', kind === 'local'); // its icon: what it switches to
      $('admin-unlock').hidden = kind === 'co' || !$(`${kind}-go`).classList.contains('locked');
      showError('');
      showNet();
      if (kind === 'ad') startDirectory();
      if (!focus) return;
      if (kind === 'co') $('co-go').focus();
      else if (kind === 'ad') ($('ad-domain').value || s.thisDomain || s.domain ? $('ad-user') : $('ad-domain')).focus();
      else (setup ? $('local-password') : $('local-user')).focus();
    };
    $('other-kind').addEventListener('click', () => {
      home = null;
      choose(showing === 'local' ? domainWay : 'local');
    });
    // The domains accounts can sign in from, with NetBIOS names (AMW for amw.com). Fetched once: when Change opens, or when a name with a domain in it is typed.
    let named = setup || !s.domain ? [] : [{ name: s.domain, short: '' }];
    let listing = null;
    const list = () => {
      listing ??= (async () => {
        const r = await getJson('/api/signin/domains').catch(() => null);
        if (!r?.ok) {
          setTimeout(() => { listing = null; }, 10000); // asked again after a while
          return;
        }
        domains = r.body.domains;
        named = domains.map((name) => ({ name, short: (r.body.shortNames?.[name] || '').toLowerCase() }));
        domainBox.refresh();
      })();
      return listing;
    };
    // Change, for AD sign-in: the Where you sign in window pops in over the form (signin.css) with the Domain and Domain controller inputs. Back to sign in, its X or Esc closes it. The form under it fades out and is inert meanwhile.
    let gone = 0;
    const where = (open) => {
      const slot = $('where-slot');
      clearTimeout(gone);
      $('ad-change').setAttribute('aria-expanded', String(open));
      document.querySelectorAll('.card-body, .card-foot').forEach((part) => { part.inert = open; });
      if (open) {
        whereError('');
        slot.hidden = false;
        void slot.offsetWidth; // drawn closed first, so it pops in
        slot.classList.add('open');
        $('where-win').focus({ preventScroll: true });
        return;
      }
      slot.classList.remove('open');
      gone = setTimeout(() => { slot.hidden = true; }, 140);
      ($('ad-user').value ? $('ad-password') : $('ad-user')).focus();
    };
    $('ad-change').addEventListener('click', () => {
      where(true);
      list();
    });
    $('where-back').addEventListener('click', () => where(false));
    $('where-x').addEventListener('click', () => where(false));
    // Esc closes an open list first (the box's own key); with no list open, it closes the window.
    $('where-win').addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && !$('where-win').querySelector('.combo-list:not([hidden])')) where(false);
    }, true);

    // A name typed with a location switches the page to it, as in Windows: .\name and SERVER\name to this server's accounts, DOMAIN\name and name@domain to that domain. Once the name no longer says where, the page goes back.
    let home = null; // where the page was before a typed name took it elsewhere
    const placeOf = (typed) => {
      const name = typed.trim();
      if (name.startsWith('.\\') || name.startsWith('./')) return { kind: 'local' };
      const slash = name.indexOf('\\');
      const at = name.lastIndexOf('@');
      const said = (slash > 0 ? name.slice(0, slash) : at > 0 ? name.slice(at + 1) : '').toLowerCase();
      if (!said) return null;
      if (slash > 0 && said === s.machine.toLowerCase()) return { kind: 'local' };
      const to = named.find((d) => d.name === said || (slash > 0 && d.short === said));
      return to ? { kind: 'ad', domain: to.name } : null;
    };
    const go = (place, from) => {
      if (place.kind !== showing) {
        // The other form's boxes take what was typed, and the caret stays where it was.
        const to = $(`${place.kind}-user`);
        const caret = [from.selectionStart, from.selectionEnd];
        to.value = from.value;
        from.value = '';
        $(`${place.kind}-password`).value = $(`${showing}-password`).value;
        $(`${showing}-password`).value = '';
        fresh(place.kind);
        choose(place.kind);
        to.setSelectionRange(...caret);
      }
      if (!place.domain || !started || place.domain === domain().toLowerCase()) return;
      whereError('');
      $('ad-domain').value = place.domain;
      domainChanged();
      if (!place.server) return;
      server = place.server; // going back: the domain controller picked by hand
      $('ad-server').value = server;
    };
    const follow = () => {
      const box = $(`${showing}-user`);
      if (/[\\@]/.test(box.value) && !listing) list().then(follow);
      const place = placeOf(box.value);
      if (place) {
        home ??= { kind: showing, domain: domain().toLowerCase() || s.domain, server };
        go(place, box);
      } else if (home) {
        const back = home;
        home = null;
        go(back, box);
      }
    };
    if (!setup && s.domain && domainWay === 'ad') ['local', 'ad'].forEach((kind) => $(`${kind}-user`).addEventListener('input', follow));

    $('local-form').addEventListener('submit', (e) => {
      e.preventDefault();
      if (setup) {
        if ($('local-password').value !== $('local-confirm').value) return showError("The passwords don't match.");
        post('/api/setup/local', { username: $('local-user').value, password: $('local-password').value }, e.submitter);
        return;
      }
      remember(home?.kind ?? 'local'); // a typed .\name is for this once: the page opens next time where it was chosen by hand
      post('/api/signin', { username: $('local-user').value, password: $('local-password').value, local: true, code: codeOf('local') }, e.submitter);
    });
    $('ad-form').addEventListener('submit', (e) => {
      e.preventDefault();
      if (setup) {
        post('/api/setup/directory', { domain: domain(), server, username: $('ad-user').value, password: $('ad-password').value }, e.submitter);
        return;
      }
      remember(home?.kind ?? 'ad');
      post('/api/signin', {
        username: $('ad-user').value, password: $('ad-password').value,
        server, domain: domain() !== s.domain ? domain() : undefined, code: codeOf('ad'),
      }, e.submitter);
    });

    // Setting up from another computer: the setup code first. Until the server takes it, only its box shows.
    const needsCode = setup && s.setupCode && s.plain !== 'refused';
    choose(setup ? (!needsCode && location.hash === '#ad' ? 'ad' : 'local') : s.domain && remembered() !== 'local' ? domainWay : 'local');
    $('setup-form').addEventListener('submit', async (e) => {
      e.preventDefault();
      setupCode = $('setup-code').value.trim();
      const r = await send('/api/setup/code', {}, e.submitter);
      if (!r) return;
      e.submitter.disabled = false;
      if (!r.ok) {
        setupCode = '';
        return showError(r.problem);
      }
      s.thisDomain = r.said.thisDomain;
      $('setup-form').hidden = true;
      $('setup-note').hidden = true;
      $('other-kind').hidden = false;
      choose(location.hash === '#ad' ? 'ad' : 'local');
    });
    if (needsCode) {
      hideForms();
      $('setup-form').hidden = false;
      $('setup-note').hidden = false;
      $('lead').textContent = 'Enter the setup code from the server.';
      $('lead').hidden = false;
      $('setup-code').focus();
    }
    // Plain HTTP from another computer (PlainHttp.cs): no form, just what to do instead. If AllowPlainHttp permits it, a warning above the form.
    if (s.plain) {
      const https = location.hostname ? ` (such as https://${location.hostname})` : '';
      $('plain-note').textContent = s.plain === 'refused'
        ? `This console uses plain HTTP, so your password and session would be sent over the network unencrypted. Open the console at its HTTPS address${https}. To set up HTTPS, run Setup again and select a certificate, or put an HTTPS reverse proxy in front of the console.`
        : 'This console uses plain HTTP. Your password and session are sent over the network unencrypted. An administrator allowed this with AllowPlainHttp.';
      $('plain-note').classList.toggle('warn', s.plain !== 'refused');
      $('plain-note').hidden = false;
      if (s.plain === 'refused') hideForms();
    }
    document.body.classList.remove('loading'); // drawn once, already in its final layout
    watchUpdates();
    // Back from the company (CompanySignIn.cs): what it said waits on the server for this browser. The address is put back first, so a refresh doesn't ask again.
    const from = came.get('company');
    if (from) {
      history.replaceState(null, '', location.pathname);
      if (from === 'gone') showError('The sign-in timed out, or was started in another tab. Try again.');
      else {
        const r = await send('/api/signin/company', {}, $('co-go'));
        if (r?.ok && !r.said?.mfa && !r.said?.notice) return enter();
        if (r?.ok) return r.said.notice ? notice(r.said.notice, r.said.ticket) : askCode(r.said);
        if (r) showError(r.problem);
      }
    }
    // Show the notice on page open if this browser hasn't accepted this wording. If it was just declined after the password, show the line saying so instead. Not in panic mode away from the server: nobody is signing in.
    if (s.notice && s.plain !== 'refused' && s.panic !== 'away') {
      noticeShown = s.notice;
      if (declinedNow) declined(true);
      else if (noticeTaken().wording !== s.notice.wording) notice(s.notice);
    }
  };

  start().catch(() => {
    document.body.classList.remove('loading');
    showError(unreachable('refresh the page'));
  });
})();
