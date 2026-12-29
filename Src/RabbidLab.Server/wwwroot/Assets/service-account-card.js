// what the Active Directory pages show until the service account is set up
(() => {
  const R = window.RabbidLab;
  const { esc, svg, directory, serviceAccount } = R;

  function cardHtml(title, text, buttons) {
    return `
      <div class="dgate-card">
        <span class="big-ic ember">${svg('key')}</span>
        <div class="ustatus-text">
          <b>${esc(title)}</b>
          <span>${esc(text)}</span>
        </div>
        <div class="dgate-acts">${buttons}</div>
      </div>`;
  }

  function noDomainCard(canSetUp) {
    const title = 'This server is not joined to a domain';
    if (!canSetUp) {
      return cardHtml(title, 'No domain is connected.', '');
    }
    const button = '<button type="button" class="primary" data-setup>Connect a domain</button>';
    return cardHtml(title, 'Connect a domain to manage it here.', button);
  }

  function noAccountCard(canSetUp, info) {
    const title = 'Set up the service account';
    if (!canSetUp) {
      return cardHtml(title, 'An admin with permission to set up the service account must do this first.', '');
    }
    const later = info.canRead ? '<button type="button" data-not-now>Not now</button>' : '';
    const buttons = `<button type="button" class="primary" data-setup>Set up</button>${later}`;
    return cardHtml(title, `${R.app()} makes all changes in ${info.domain} as this account.`, buttons);
  }

  async function setReadOnly(on) {
    try {
      await R.send('/api/ad/read-only', { on });
    } catch (error) {
      if (!error.cancelled) {
        R.toast('Could not change read-only mode.', error.message, { tone: 'warn' });
      }
      return;
    }
    await directory.accountChanged();
  }

  // info is the answer of /api/ad, null when it couldn't be read
  function showCard(host, info) {
    const canSetUp = R.has('ad.connect');
    host.innerHTML = info?.domain ? noAccountCard(canSetUp, info) : noDomainCard(canSetUp);
    host.hidden = false;
    host.querySelector('[data-setup]')?.addEventListener('click', () => serviceAccount.open(info?.domain));
    host.querySelector('[data-not-now]')?.addEventListener('click', () => setReadOnly(true));
  }

  Object.assign(serviceAccount, { showCard, setReadOnly });
})();
