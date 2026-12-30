// how an AD account signs in while company sign-in is on: with the company, or with its password and a code
(() => {
  const R = window.RabbidLab;
  const { esc, svg, send, toast, say, initials, listed, sameText, fact } = R;

  const PASSWORD = 'Password and code';
  const MOST_NAMED = 3;

  const isCompany = (way) => way === 'company';
  const name = (company, way) => (isCompany(way) ? company.name : PASSWORD);
  const optionsHtml = (company, selected) => R.options(['password', 'company'].map((way) => [way, name(company, way)]), selected);

  const shownName = (account) => account.display || account.name;
  const firstName = (account) => shownName(account).split(' ')[0];

  const withWhat = (company, way) => (isCompany(way) ? company.name : 'a password and a code');
  const howText = (company, way) => (isCompany(way) ? `The Sign in with ${company.word} button` : 'The AD password, then a code');

  function alreadyText(company, accounts, way) {
    const who = accounts.length === 1 ? `${shownName(accounts[0])} already signs` : 'They already sign';
    return `${who} in with ${withWhat(company, way)}.`;
  }

  // --- in a person's side panel ---
  function wayHtml(company, way) {
    const about = isCompany(way)
      ? 'The password is not used here, except on the server itself.'
      : `The Sign in with ${company.word} button is refused.`;
    const from = isCompany(way) ? '' : ' from the authenticator app';
    const picker = `<select data-sw-way aria-label="Signs in with">${optionsHtml(company, way)}</select>`;
    return `
      ${company.change ? picker : esc(name(company, way))}
      <small>${esc(`${howText(company, way)}${from}. ${about}`)}</small>`;
  }

  function secondStepText(company, way) {
    return isCompany(way)
      ? `Asked by ${company.word}. When ${company.word} skips it, ${R.app()} asks for its code.`
      : `A code from the authenticator app, asked by ${R.app()}.`;
  }

  function unreachableText(company, way, account) {
    return isCompany(way)
      ? `${firstName(account)} cannot sign in until it can, or until this is set back to ${PASSWORD}.`
      : 'Nothing changes. The password and code still work.';
  }

  function section(company, account) {
    const { signIn, companyLast } = account.person;
    return `
      <div class="dw-facts sw-facts">
        ${fact('Signs in with', wayHtml(company, signIn))}
        ${fact('Second step', esc(secondStepText(company, signIn)))}
        ${fact(`If ${company.word} cannot be reached`, esc(unreachableText(company, signIn, account)))}
        ${fact(`Last signed in with ${company.word}`, companyLast ? esc(R.when(companyLast)) : 'Never')}
      </div>`;
  }

  // --- the change ---
  function sayChanged(company, changed, way) {
    const isOne = changed.length === 1;
    const who = changed.length > MOST_NAMED ? `${changed.length} people` : listed(changed.map(shownName));
    const refused = isCompany(way) ? 'password' : `${company.word} button`;
    toast(
      `${who} ${isOne ? 'signs' : 'sign'} in with ${withWhat(company, way)}.`,
      `From ${isOne ? 'the' : 'their'} next sign-in the ${refused} is refused for ${isOne ? 'this account' : 'these accounts'}.`,
    );
  }

  async function set(company, accounts, way) {
    const usernames = accounts.map((account) => account.name);
    const answer = await send('/api/settings/signin/company/people', { usernames, with: way });
    const changed = accounts.filter((account) => answer.changed.some((username) => sameText(username, account.name)));
    if (changed.length) {
      sayChanged(company, changed, way);
    } else {
      toast('Nothing changed.', alreadyText(company, accounts, way));
    }
  }

  // --- the window ---
  let dialog = null;
  let request = null; // { company, accounts, done } while it's open

  const part = (id) => dialog.querySelector(`[data-sw-${id}]`);

  function whatChanges(company, accounts, way) {
    const changing = accounts.filter((account) => account.person.signIn !== way);
    const others = accounts.length - changing.length;
    if (!changing.length) {
      return alreadyText(company, accounts, way);
    }

    const isOne = changing.length === 1;
    const does = isCompany(way)
      ? `the Sign in with ${company.word} button, and the password is refused here.`
      : `the AD password and a code, and the Sign in with ${company.word} button is refused.`;
    const start = isOne
      ? `From the next sign-in ${shownName(changing[0])} uses`
      : `From their next sign-in ${others ? `${changing.length} of them` : `these ${changing.length} people`} use`;

    if (!others) {
      return `${start} ${does}`;
    }
    return `${start} ${does} ${others === 1 ? 'The other already does.' : 'The others already do.'}`;
  }

  function draw() {
    const { company, accounts } = request;
    const way = part('to').value;
    part('under').textContent = howText(company, way);
    part('says').textContent = whatChanges(company, accounts, way);
    part('go').disabled = accounts.every((account) => account.person.signIn === way);
  }

  async function apply() {
    const { company, accounts, done } = request;
    R.doing(part('go'), 'Changing');
    say('sw-problem', '');
    try {
      await set(company, accounts, part('to').value);
      dialog.close();
      done();
    } catch (error) {
      if (!error.cancelled) {
        say('sw-problem', error.message);
      }
    }
    R.doing(part('go'));
  }

  const WIRE = '<i class="sw-wire" aria-hidden="true"></i>';

  function build() {
    dialog = document.createElement('dialog');
    dialog.className = 'dialog sw-dialog';
    dialog.setAttribute('aria-labelledby', 'sw-title');
    dialog.innerHTML = `
      <button type="button" class="sw-x" data-sw-close aria-label="Close" data-tip="Close">${svg('x')}</button>
      <div class="sw-map">
        <div class="sw-node what">
          <i class="sw-face">${svg('key')}</i>
          <b>Change sign-in</b>
          <span>How an account gets in to ${esc(R.app())}</span>
        </div>
        ${WIRE}
        <label class="sw-node pick">
          <small>${svg('key')}Signs in with</small>
          <select data-sw-to></select>
          <span data-sw-under></span>
        </label>
        ${WIRE}
        <div class="sw-node who" data-sw-who></div>
      </div>
      <div class="sw-under">
        <h2 id="sw-title">Change sign-in</h2>
        <p data-sw-says></p>
        <p class="hint problem" id="sw-problem" role="alert" hidden></p>
      </div>
      <div class="dialog-foot">
        <button type="button" data-sw-close>Cancel</button>
        <button type="button" class="primary" data-sw-go>Change</button>
      </div>`;
    document.body.append(dialog);

    part('to').addEventListener('change', draw);
    part('go').addEventListener('click', apply);
    dialog.addEventListener('click', (event) => {
      if (event.target.closest('[data-sw-close]')) {
        dialog.close();
      }
    });
  }

  function whoHtml(accounts) {
    const isOne = accounts.length === 1;
    const [first] = accounts;
    return `
      <i class="sw-face">${isOne ? esc(initials(shownName(first))) : svg('users')}</i>
      <b>${esc(isOne ? shownName(first) : `${accounts.length} people`)}</b>
      <span>${esc(isOne ? first.name : listed(accounts.map(firstName)))}</span>`;
  }

  function change(company, accounts, done) {
    if (!dialog) {
      build();
    }
    request = { company, accounts, done };

    // starts on the way that changes something
    const areAllCompany = accounts.every((account) => isCompany(account.person.signIn));
    part('to').innerHTML = optionsHtml(company, areAllCompany ? 'password' : 'company');
    part('who').innerHTML = whoHtml(accounts);
    say('sw-problem', '');
    draw();
    dialog.showModal();
    part('to').focus();
  }

  // open, or its box in the side panel has the focus: the page mustn't redraw under it
  const busy = () => !!dialog?.open || !!document.activeElement?.matches('[data-sw-way]');

  R.signWith = { name, section, set, change, busy };
})();
