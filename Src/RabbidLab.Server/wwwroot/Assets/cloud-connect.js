// the card on the Microsoft cloud pages until they're connected, and the sign-in at Microsoft
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, send, toast } = R;
  const { cloud } = R;

  const READS = [
    { icon: 'user-check', name: 'Entra ID', what: 'Users, groups, devices and admin roles' },
    { icon: 'mail', name: 'Exchange', what: 'Mailboxes, distribution lists and mail flow rules' },
    { icon: 'license', name: 'Microsoft 365', what: 'Licences and who has them' },
    { icon: 'cloud', name: 'Azure', what: 'Your subscriptions, as Reader' },
  ];
  const POLL_EVERY = 2000;
  const SHOW_CONNECTED_FOR = 1600;
  const WINDOW = { width: 520, height: 680 };

  const MANUAL = '<button type="button" data-cl-manual>Set up manually</button>';
  const MANUAL_FIRST = '<button type="button" class="primary" data-cl-manual>Set up manually</button>';
  const CONNECT = '<button type="button" class="primary" data-cl-connect>Connect</button>';
  const TRY_AGAIN = '<button type="button" class="primary" data-cl-connect>Try again</button>';
  const READ_AGAIN = '<button type="button" class="primary" data-cl-retry>Try again</button>';
  const SIGN_IN = '<button type="button" class="primary" data-cl-signin>Open Microsoft sign-in</button>';
  const BACK = '<button type="button" data-cl-back>Back</button>';

  const drawn = {}; // page -> what's on it now
  let connectedUntil = 0; // it says Connected for a moment
  let isAway = false; // tried to connect from another computer
  let timer = 0;

  const cancelButton = (label) => `<button type="button" data-cl-cancel>${label}</button>`;

  // --- the card ---
  // the picture they gave Rabbid Lab, or our own mark
  function labIcon() {
    const own = $('brand-img');
    if (own && !own.hidden) {
      return `<img alt="" src="${esc(own.src)}">`;
    }
    const mark = document.querySelector('.brand svg.mark').cloneNode(true);
    mark.removeAttribute('class');
    mark.removeAttribute('data-brand-mark');
    return mark.outerHTML;
  }

  const labMark = () => `<span class="cl-mark cl-lab">${labIcon()}</span>`;
  const microsoftMark = () => `<span class="cl-mark cl-ms">${svg('ms')}</span>`;

  // the numbers go with where cloud.css puts everything
  function wires(tip) {
    const branches = READS.map((_, index) => {
      const y = 41 + index * 56;
      return `M405,125 C445,125 445,${y} 481,${y}`;
    });
    return ['M91,125 L127,125', 'M311,125 L347,125', ...branches]
      .map((path) => `<path d="${path}" marker-end="url(#${tip})"/>`)
      .join('');
  }

  function drawingHtml(service) {
    const tip = `cl-tip-${service}`;
    const leaves = READS.map(({ icon, name, what }, index) => `
      <div class="cl-leaf" data-n="${index}">
        ${svg(icon)}
        <b>${esc(name)}</b>
        <span>${esc(what)}</span>
      </div>`);
    return `
      <div class="cl-map" aria-hidden="true">
        <svg viewBox="0 0 820 250">
          <defs>
            <marker id="${tip}" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="6" markerHeight="6" orient="auto">
              <path d="M0,0 L8,4 L0,8 Z"/>
            </marker>
          </defs>
          ${wires(tip)}
        </svg>
        ${labMark()}
        <div class="cl-you">
          <small>${svg('user')}You</small>
          <b>Sign in once, at Microsoft</b>
        </div>
        ${microsoftMark()}
        ${leaves.join('')}
      </div>`;
  }

  function cardHtml(service, { title, text, buttons = '' }) {
    return `
      <div class="cl-card">
        ${drawingHtml(service)}
        <div class="cl-row">
          <div class="cl-words">
            <h2>${esc(title)}</h2>
            <p>${esc(text)}</p>
          </div>
          <div class="cl-acts">${buttons}</div>
        </div>
      </div>`;
  }

  // the state goes next to the page's name
  function signingInCard({ url, expires, by }) {
    if (url) {
      const until = new Date(expires).toLocaleTimeString([], { timeStyle: 'short' });
      return {
        state: 'Signing in',
        title: 'Sign in at Microsoft',
        text: 'Microsoft’s sign-in is open in its own window. Pick your account there, and Rabbid Lab carries on by itself. '
          + `It waits until ${until}.`,
        buttons: cancelButton('Cancel') + SIGN_IN,
      };
    }
    return {
      state: 'Signing in',
      title: 'Someone is signing in at Microsoft',
      text: `${by || 'An administrator'} is connecting Microsoft cloud now. This page carries on by itself when they have signed in.`,
      buttons: has('cloud.connect') ? cancelButton('Cancel it') : '',
    };
  }

  function failedCard({ problem, done }) {
    const before = done.length ? ` Done before that: ${done.join(', ')}.` : '';
    return {
      title: 'Microsoft cloud did not connect',
      text: `${problem}${before}`,
      buttons: has('cloud.connect') ? MANUAL + TRY_AGAIN : '',
    };
  }

  function currentCard() {
    const { connecting, computer } = cloud.connection;
    if (cloud.isConnecting()) {
      return signingInCard(connecting);
    }
    if (connecting?.problem) {
      return failedCard(connecting);
    }
    if (!has('cloud.connect')) {
      return {
        title: 'Microsoft cloud is not connected',
        text: 'Someone with the Connect Microsoft cloud permission connects it once, for everyone.',
      };
    }
    if (isAway) {
      return {
        title: 'Connect from the server itself',
        text: 'Microsoft sends the sign-in back to the computer the browser is on, '
          + `so Connect works in a browser on ${computer}. From here, set it up manually.`,
        buttons: BACK + MANUAL_FIRST,
      };
    }
    return {
      title: 'Connect Rabbid Lab to Microsoft cloud',
      text: 'Sign in once as a Privileged Role Administrator. Rabbid Lab makes its own app in your tenant. '
        + 'Read only, and your sign-in is never kept.',
      buttons: MANUAL + CONNECT,
    };
  }

  // --- setting up, after the sign-in ---
  function linkHtml() {
    return `
      <div class="cl-link" role="status">
        <div class="cl-pair">
          ${labMark()}
          <span class="cl-flow">${'<i></i>'.repeat(5)}</span>
          ${microsoftMark()}
          <em>${svg('check')}</em>
        </div>
        <b></b>
        <small></small>
        <p></p>
      </div>`;
  }

  function linkWords(connecting, isConnected) {
    if (isConnected) {
      return ['Connected', `${R.listed(READS.map((read) => read.name))} show their lists now.`, ''];
    }
    const step = `Step ${connecting.at} of ${connecting.of}: ${connecting.step}`;
    if (connecting.manual) {
      return [
        'Checking the app',
        step,
        'Rabbid Lab is signing in as the app you made, to see what it can read. No administrator signs in here.',
      ];
    }
    // only the one who started it gets the address
    const who = connecting.url ? 'You are' : `${R.personName(connecting.by) || 'An administrator'} is`;
    return [
      'Setting up Microsoft cloud',
      step,
      `${who} signed in. Rabbid Lab is making its own app registration in your tenant and giving it read access, `
        + 'which takes about a minute. It carries on if you leave this page.',
    ];
  }

  function put(service, html) {
    if (drawn[service] !== html) {
      $(`cl-${service}-gate`).innerHTML = html;
      drawn[service] = html;
    }
  }

  // drawn once and then only its words change, or the lights start over
  function drawLink(service, connecting, isConnected) {
    put(service, linkHtml());
    const link = $(`cl-${service}-gate`).firstElementChild;
    const [title, step, about] = linkWords(connecting, isConnected);
    link.classList.toggle('ok', isConnected);
    link.querySelector('b').textContent = title;
    link.querySelector('small').textContent = step;
    link.querySelector('p').textContent = about;
  }

  // gives what the top of the page says, null once the lists can show
  function draw(service) {
    const connecting = cloud.connection?.connecting;
    const isConnected = connectedUntil > Date.now();
    if (isConnected || (cloud.isConnecting() && connecting.at)) {
      drawLink(service, connecting, isConnected);
      return isConnected ? 'Connected' : 'Connecting';
    }
    if (cloud.problem) {
      put(service, cardHtml(service, {
        title: 'Could not read the Microsoft cloud connection',
        text: cloud.problem,
        buttons: READ_AGAIN,
      }));
      return 'Could not read';
    }
    if (!cloud.connection || cloud.isConnected()) {
      put(service, '');
      return cloud.connection ? null : '';
    }
    const card = currentCard();
    put(service, cardHtml(service, card));
    return card.state || 'Not connected';
  }

  // --- connecting ---
  function sayConnected() {
    cloud.draw();
    const { tenant, notes } = cloud.connection;
    toast('Microsoft cloud is connected.', tenant || '');
    if (notes.length) {
      toast('Some of it needs a look.', notes.join(' '), { tone: 'warn', stay: true });
    }
  }

  // also while they're on another page, they want to know when it's done
  function poll() {
    clearTimeout(timer);
    if (cloud.isConnecting()) {
      timer = setTimeout(readAgain, POLL_EVERY);
    }
  }

  // before is the connection shown until now, somebody else may have changed it
  function showChange(before) {
    const { connected, since } = cloud.connection || {};
    if (connected !== before?.connected || since !== before?.since) {
      cloud.forget();
    }
    if (connected && before?.connected === false) {
      connectedUntil = Date.now() + SHOW_CONNECTED_FOR;
      setTimeout(sayConnected, SHOW_CONNECTED_FOR + 50);
    }
    const service = cloud.openService();
    if (service) {
      cloud.load(service);
    }
    cloud.draw();
    poll();
  }

  async function readAgain() {
    const before = cloud.connection;
    await cloud.readConnection();
    showChange(before);
  }

  async function readAndPoll() {
    await cloud.readConnection();
    poll();
  }

  function openSignIn(url) {
    const left = Math.round(window.screenX + (window.outerWidth - WINDOW.width) / 2);
    const top = Math.round(window.screenY + (window.outerHeight - WINDOW.height) / 2);
    const look = `popup,width=${WINDOW.width},height=${WINDOW.height},left=${left},top=${top}`;
    const opened = window.open(url, 'rabbidlab-microsoft', look);
    if (!opened) {
      toast('The browser stopped the sign-in window.', 'Select Open Microsoft sign-in on the card.', { tone: 'warn' });
      return;
    }
    opened.opener = null;
  }

  function setAway(isNowAway) {
    isAway = isNowAway;
    cloud.draw();
  }

  async function connect(button) {
    if (!cloud.connection.here) {
      setAway(true);
      return;
    }
    R.doing(button, 'Connecting');
    try {
      const { url } = await send('/api/cloud/connect');
      openSignIn(url);
      await readAndPoll();
    } catch (error) {
      if (error.answer?.away) {
        isAway = true;
      } else if (!error.cancelled) {
        toast('Could not start connecting.', error.message, { tone: 'warn' });
      }
    }
    R.doing(button);
    cloud.draw();
  }

  async function cancel() {
    try {
      await send('/api/cloud/cancel');
      await cloud.readConnection();
    } catch (error) {
      toast('Could not cancel.', error.message, { tone: 'warn' });
    }
    cloud.draw();
  }

  cloud.connect = {
    draw,
    poll,
    showChange,
    readAgain,
    readAndPoll,
    connect,
    cancel,
    setAway,
    openSignIn: () => openSignIn(cloud.connection.connecting.url),
  };
})();
