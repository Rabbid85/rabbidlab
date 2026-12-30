// Imaging, Boot media: the USB drive, the ISO and the boot image that start a new computer
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, esc, svg, toast, sure, get, send, when, oops } = R;

  const page = $('im-boot');
  let boot = null;
  // what they clicked, done as soon as the media is made
  let wanted = null;

  // --- drawing ---
  // it can't be made on this server at all, or null
  function whyNever() {
    if (!boot.supported) {
      return 'Boot media can only be made on a Windows server, with Microsoft\'s ADK. This server is not running Windows.';
    }
    return boot.https
      ? null
      : 'Boot media trusts this server by its HTTPS certificate, and the console is not using HTTPS. Set up a certificate first.';
  }

  function card({ action, icon, title, about, label, isOn }) {
    const isAllowed = action === 'usb' ? boot.canUsb : boot.canManage;
    const button = `
      <button type="button" class="ds-btn" data-boot="${action}"${isOn ? '' : ' disabled'}>
        ${svg(action === 'usb' ? 'save' : 'download')}${label}
      </button>`;
    return `
      <section class="card dp-card">
        <div class="dp-head">
          <span class="big-ic ember">${svg(icon)}</span>
          <div class="dp-title">
            <b>${title}</b>
            <span>${about}</span>
          </div>
          ${isAllowed ? button : ''}
        </div>
      </section>`;
  }

  function adkCard() {
    return card({
      action: 'adk',
      icon: 'box',
      title: 'Windows ADK',
      about: 'Boot media is made with Microsoft\'s Windows ADK and its Windows PE add-on. '
        + 'They are downloaded from Microsoft and installed on this server.',
      label: 'Install the ADK',
      isOn: !boot.step,
    });
  }

  function mediaCards(isOn) {
    const size = (bytes) => (boot.ready ? ` ${I.megabytes(bytes)}.` : '');
    return [
      card({
        action: 'usb',
        icon: 'save',
        title: 'USB drive',
        about: 'Start a new computer from it, and it connects to this server. Works on any network, with nothing to set up first.',
        label: 'Make a USB drive…',
        isOn,
      }),
      card({
        action: 'iso',
        icon: 'download',
        title: 'ISO file',
        about: `For a virtual machine, or to make a USB drive with a tool of your own.${size(boot.iso)}`,
        label: 'Download the ISO',
        isOn,
      }),
      card({
        action: 'wim',
        icon: 'globe',
        title: 'Boot image for your own network boot server',
        about: `A WIM file for Windows Deployment Services or another network boot server you already run.${size(boot.wim)}`,
        label: 'Download the boot image',
        isOn,
      }),
    ].join('');
  }

  function draw() {
    if (I.list !== 'boot') {
      return;
    }
    if (!boot) {
      page.innerHTML = '';
      R.skeleton(page, 'cards', 3);
      return;
    }

    const never = whyNever();
    const problem = (text) => (text ? `<p class="hint problem">${esc(text)}</p>` : '');
    const made = boot.ready ? ` Made ${esc(when(boot.made))}.` : '';
    page.innerHTML = `
      ${problem(never)}
      ${never || boot.adk ? '' : adkCard()}
      ${problem(boot.problem)}
      ${mediaCards(!never && boot.adk && !boot.step)}
      <p class="im-under">Every one is Windows PE from Microsoft's ADK with Rabbid Lab's imaging tool, so Secure Boot stays on. It trusts only ${esc(boot.server)}'s certificate and holds no password.${made}</p>`;
    R.busy(page, boot.step ? `${boot.step}…` : '', 'This takes several minutes.');
  }

  // --- getting it ---
  function download(file) {
    const link = document.createElement('a');
    link.href = `/api/imaging/boot/${file}`;
    link.download = '';
    document.body.append(link);
    link.click();
    link.remove();
  }

  // microsoft signs its boot manager twice, and a computer has to trust the one it gets
  function pickIso() {
    R.actions.open(page.querySelector('[data-boot=iso]'), {
      items: [
        { act: 'iso', label: 'For most computers', hint: '2011 certificate' },
        { act: 'iso2023', label: 'For computers that refuse it', hint: '2023 certificate' },
      ],
      pick: download,
    });
  }

  function hand(action) {
    if (action === 'usb') {
      I.openUsbWindow();
    } else if (action === 'iso') {
      pickIso();
    } else {
      download(action);
    }
  }

  // --- making it ---
  function finish() {
    const action = wanted;
    wanted = null;
    if (boot.problem) {
      return;
    }
    if (action === 'adk') {
      toast('The Windows ADK is installed.', 'Boot media can be made now.');
      return;
    }
    if (!boot.ready) {
      return;
    }

    toast('The boot media is ready.');
    if (action && I.list === 'boot') {
      hand(action);
    }
  }

  function show(now) {
    const wasMaking = boot?.step;
    boot = now;
    draw();
    if (wasMaking && !boot.step) {
      finish();
    }
  }

  const read = () => get('/api/imaging/boot');

  const live = R.live({
    page: () => I.list === 'boot',
    every: () => (boot?.step ? 3000 : 15000),
    read,
    now: () => boot,
    draw: show,
  });

  async function make(action) {
    try {
      await send(action === 'adk' ? '/api/imaging/boot/adk' : '/api/imaging/boot/make');
      wanted = action;
      show(await read());
      live.now();
    } catch (error) {
      if (!error.cancelled) {
        toast(action === 'adk' ? 'Could not install the ADK.' : 'Could not make the boot media.', error.message, { tone: 'warn' });
      }
    }
  }

  page.addEventListener('click', ({ target }) => {
    const action = target.closest('[data-boot]')?.dataset.boot;
    if (!action) {
      return;
    }

    if (action === 'adk') {
      const lead = `The Deployment Tools and the Windows PE add-on are downloaded from Microsoft and installed on ${boot.server}. `
        + 'They take several GB of disk space. Installing them accepts Microsoft\'s license terms.';
      sure('Install the Windows ADK?', lead, 'Install', () => make('adk'));
    } else if (boot.ready) {
      hand(action);
    } else {
      make(action);
    }
  });

  document.addEventListener('rabbidlab:show', () => {
    if (I.list === 'boot') {
      draw();
      read().then(show).catch(oops);
    }
  });
})();
