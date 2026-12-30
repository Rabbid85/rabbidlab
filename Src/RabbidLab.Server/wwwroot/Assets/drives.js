// Tools, Drives: what's in the computer and what's mapped, how full, and clearing it out
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { esc, svg, toast, sure, panel, muted, ell } = R;

  const KINDS = {
    nvme: 'NVMe SSD',
    ssd: 'SSD',
    hdd: 'Hard disk',
    usb: 'USB drive',
    cd: 'CD or DVD drive',
    disk: 'Local disk',
    net: 'Mapped',
  };
  const PARTS = [
    ['updates', 'Windows Update downloads'],
    ['recycle', 'Recycle Bin, every user'],
    ['temp', 'Temporary files'],
    ['delivery', 'Delivery Optimization files'],
  ];

  const isMapped = (drive) => drive.kind === 'net';
  const kindOf = (drive) => KINDS[drive.kind] || drive.kind;
  const personOf = (drive) => drive.user.split('\\').pop();
  const sizeText = (bytes) => (bytes === null ? '' : T.size(bytes));

  // two people can both have an H:
  function withId(drive) {
    return {
      ...drive,
      id: isMapped(drive) ? `${drive.drive}|${drive.user}` : drive.drive,
      name: `${drive.label || KINDS[drive.kind] || 'Drive'} (${drive.drive})`,
    };
  }

  // --- the list ---
  function nameCell(drive) {
    const under = isMapped(drive) ? drive.path : drive.disk;
    return `
      <span class="drv-name">
        ${svg(isMapped(drive) ? 'server' : 'disk')}
        <span>
          <b class="ell">${esc(drive.name)}</b>
          ${under ? `<small class="ell">${esc(under)}</small>` : ''}
        </span>
      </span>`;
  }

  function kindCell(drive) {
    const health = { warning: 'Warning', healthy: '', '': '' }[drive.health] ?? 'Unhealthy';
    const kind = isMapped(drive) ? `Mapped for ${personOf(drive)}` : kindOf(drive);
    return `${ell(kind, 'muted')}${health ? ` <span class="state waiting">${health}</span>` : ''}`;
  }

  function lockCell(drive) {
    if (drive.bitlocker === 'on') {
      return '<span class="state online">On</span>';
    }
    return drive.bitlocker === 'off' ? '<span class="state waiting">Off</span>' : muted('–');
  }

  function freeCell(drive) {
    if (drive.free === null) {
      return muted('–');
    }

    const used = drive.size ? Math.round(100 - (drive.free * 100) / drive.size) : 0;
    return `
      <span class="drv-free">
        <i${used > 90 ? ' class="low"' : ''} data-used="${used}"><b></b></i>
        <span class="tools-num">${sizeText(drive.free)}</span>
      </span>`;
  }

  // the page can't have style attributes, so the bars are filled afterwards
  function fillBars() {
    for (const bar of panel.body.querySelectorAll('[data-used]')) {
      bar.firstChild.style.setProperty('--p', `${bar.dataset.used}%`);
    }
  }

  const COLUMNS = [
    {
      key: 'drive',
      label: 'Drive',
      w: 175,
      fixed: true,
      // mapped ones last
      get: (drive) => `${isMapped(drive) ? 1 : 0}${drive.drive}`,
      text: (drive) => drive.name,
      cell: nameCell,
    },
    {
      key: 'kind',
      label: 'Kind',
      w: 105,
      on: true,
      get: (drive) => (isMapped(drive) ? `Mapped for ${drive.user}` : kindOf(drive)),
      cell: kindCell,
    },
    {
      key: 'fs',
      label: 'File system',
      w: 75,
      on: true,
      get: (drive) => drive.fs,
      cell: (drive) => muted(drive.fs || '–'),
    },
    {
      key: 'bitlocker',
      label: 'BitLocker',
      w: 75,
      on: true,
      get: (drive) => drive.bitlocker,
      cell: lockCell,
    },
    {
      key: 'free',
      label: 'Free',
      w: 120,
      on: true,
      get: (drive) => drive.free ?? -1,
      text: (drive) => sizeText(drive.free),
      cell: (drive) => list.busyCell(drive) || freeCell(drive),
    },
    {
      key: 'size',
      label: 'Size',
      w: 75,
      on: true,
      get: (drive) => drive.size ?? -1,
      text: (drive) => sizeText(drive.size),
      cell: (drive) => `<span class="tools-num">${sizeText(drive.size) || '–'}</span>`,
    },
  ];

  const list = T.addList({
    id: 'drives',
    name: 'Drives',
    icon: 'disk',
    permission: 'seats.drives',
    every: 30000,
    noun: 'drive',
    about: 'Drives, disks and BitLocker, read as SYSTEM.',
    foot: 'Free up space, Check for errors and Eject run as jobs, so their output is in the Run history tab. '
      + 'Every change is recorded in the activity log.',
    sort: { key: 'drive', dir: 1 },
    columns: COLUMNS,
    empty: 'No drives.',
    rowsIn: (answer) => answer.drives.map(withId),
    drawn: fillBars,
    openMenu,
  });

  // --- what you can do to one ---
  async function startJob(drive, title, body) {
    const computer = T.computer();
    try {
      await list.whileBusy(drive, 'Starting', () => computer.send('drives/do', { drive: drive.drive, ...body }));
      toast(title, 'It runs as a job. Its result is in the Run history tab.');
    } catch (error) {
      T.failed(`Could not start that on ${drive.drive}.`, error);
    }
    list.read();
  }

  async function askClean(drive) {
    // only the Windows drive has the rest
    const parts = PARTS.filter(([part]) => drive.drive === 'C:' || part === 'recycle');
    const chosen = await T.ask({
      title: `Free up space on ${drive.drive}`,
      lead: `${drive.name} on ${T.computer().name} has ${sizeText(drive.free)} free of ${sizeText(drive.size)}. `
        + "Choose what to clear. Nobody's own files are touched.",
      button: 'Free up space',
      fields: `
        <div class="drv-parts">
          ${parts.map(([part, label]) => `
            <label>
              <input type="checkbox" value="${part}" checked>
              <span>${label}</span>
            </label>`).join('')}
        </div>
        <p class="tools-foot">It runs as a job. When it ends, the Run history tab says how much was freed.</p>`,
      read: (dialog) => [...dialog.querySelectorAll(':checked')].map((box) => box.value),
    });

    if (chosen?.length) {
      startJob(drive, `Freeing up space on ${drive.drive}`, { what: 'clean', parts: chosen });
    }
  }

  function check(drive) {
    startJob(drive, `Checking ${drive.drive} for errors`, { what: 'check' });
  }

  function askEject(drive) {
    const lead = `Anything still copying to it stops. It can be taken out of ${T.computer().name} once it is ejected.`;
    const eject = () => startJob(drive, `Ejecting ${drive.drive}`, { what: 'eject' });
    sure(`Eject ${drive.name}?`, lead, 'Eject', eject, { safe: true });
  }

  function askDisconnect(drive) {
    const lead = `${drive.path} goes from their This PC. It comes back at their next sign-in if Group Policy or a sign-in script maps it.`;
    sure(`Disconnect ${drive.drive} for ${personOf(drive)}?`, lead, 'Disconnect', () => disconnect(drive));
  }

  async function disconnect(drive) {
    const computer = T.computer();
    const { drive: letter, user, path } = drive;
    try {
      await list.whileBusy(drive, 'Disconnecting', () => (
        computer.send('drives/do', { what: 'unmap', drive: letter, user, path })
      ));
      toast(`${letter} was disconnected for ${personOf(drive)}.`, `${path} on ${computer.name}.`);
    } catch (error) {
      T.failed(`Could not disconnect ${letter}.`, error);
    }
    list.read();
  }

  function openMappedMenu(button, drive) {
    R.actions.open(button, {
      items: [
        { act: 'copy', label: 'Copy path' },
        { act: 'disconnect', label: `Disconnect for ${personOf(drive)}…`, danger: true },
      ],
      pick: (act) => (act === 'copy' ? R.copyText(drive.path, 'the path') : askDisconnect(drive)),
    });
  }

  function openMenu(button, drives) {
    const only = drives.length === 1 ? drives[0] : null;
    if (only && isMapped(only)) {
      openMappedMenu(button, only);
      return;
    }

    const disks = drives.filter((drive) => !isMapped(drive) && drive.kind !== 'cd');
    const checkLabel = disks.length > 1 ? `Check ${disks.length} drives for errors` : 'Check for errors';

    R.actions.open(button, {
      items: [
        ...(only ? [{ act: 'clean', label: 'Free up space…', disabled: !disks.length || list.isBusy(only) }] : []),
        { act: 'check', label: checkLabel, disabled: !disks.length },
        ...(only?.kind === 'usb' ? [{ act: 'eject', label: 'Eject…' }] : []),
      ],
      pick: (act) => {
        if (act === 'clean') {
          askClean(only);
        } else if (act === 'eject') {
          askEject(only);
        } else {
          disks.forEach(check);
        }
        list.clear();
      },
    });
  }
})();
