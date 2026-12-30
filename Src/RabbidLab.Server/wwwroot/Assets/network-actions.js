// Network: scan, mark as known and remove
(() => {
  const R = window.RabbidLab;
  const { toast, sure, send, count, oops } = R;
  const N = R.network;
  const { nameOf } = N.words;

  let running = 0;

  async function act(work) {
    running += 1;
    N.drawBar();
    try {
      N.take(await work());
      return true;
    } catch (error) {
      oops(error);
      return false;
    } finally {
      running -= 1;
      N.draw();
      N.panel.refresh();
    }
  }

  const idsOf = (devices) => ({ ids: devices.map((device) => device.id) });

  // --- scanning ---
  function sayStarted(text) {
    N.lookSoon();
    toast('Scan started.', text);
  }

  // offers what it scanned last, or else what the scan jobs cover
  function openScanNow() {
    const { chosen, ranges, jobs } = N.data();
    const covered = ranges.map(({ cidr, name }) => ({ cidr, name }));
    R.netjob.now({
      scan: chosen || { ...R.netjob.blank(), targets: covered },
      go: async (scan, words) => {
        N.take(await send('/api/network/scan', { scan }));
        N.draw();
        sayStarted(words);
      },
      job: jobs.canMake ? () => N.load() : null,
    });
  }

  async function scanRange(id) {
    const range = N.data().ranges.find((item) => item.id === id);
    if (await act(() => send('/api/network/scan', { range: id }))) {
      sayStarted(`${count(range.size, 'address', 'addresses')} in ${range.name}.`);
    }
  }

  function sayOneAnswer(device) {
    if (device.online) {
      toast('Device online.', `${N.nameAndAddress(device)}. ${count(device.ports.length, 'open port')}.`);
    } else {
      toast('Device offline.', `${N.nameAndAddress(device)} did not answer.`, { tone: 'warn' });
    }
  }

  async function scanAgain(devices) {
    const what = devices.length === 1 ? devices[0].ip : count(devices.length, 'device');
    toast(`Scanning ${what} again.`, 'Ping, open ports, names and SNMP.', { stay: true, tone: 'work' });
    if (!await act(() => send('/api/network/rescan', idsOf(devices)))) {
      return;
    }

    const scanned = devices.map((device) => N.find(device.id)).filter(Boolean);
    if (devices.length === 1 && scanned.length) {
      sayOneAnswer(scanned[0]);
      return;
    }
    const online = scanned.filter((device) => device.online).length;
    toast('Scan complete.', `${online} online, ${scanned.length - online} offline.`);
  }

  // --- the list ---
  async function markKnown(devices) {
    const news = devices.filter((device) => device.isNew);
    if (!news.length || !await act(() => send('/api/network/known', idsOf(news)))) {
      return;
    }
    if (news.length === 1) {
      toast('Marked as known.', `${N.nameAndAddress(news[0])}.`);
    } else {
      toast(`${news.length} devices marked as known.`);
    }
  }

  async function removeDevices(devices) {
    if (!await act(() => send('/api/network/forget', idsOf(devices)))) {
      return;
    }
    N.list.unpick(devices.map((device) => device.id));
    if (devices.length === 1) {
      toast('Device removed.', `${N.nameAndAddress(devices[0])}.`);
    } else {
      toast(`${devices.length} devices removed.`);
    }
  }

  function forget(devices) {
    if (devices.length === 1) {
      const lead = 'It is removed from Network. Nothing on the device changes. It comes back as new if the next scan finds it.';
      sure(`Remove ${nameOf(devices[0])}?`, lead, 'Remove', () => removeDevices(devices));
    } else if (devices.length) {
      const lead = 'They are removed from Network. Nothing on the devices changes. They come back as new if the next scan finds them.';
      sure(`Remove ${devices.length} devices?`, lead, 'Remove', () => removeDevices(devices));
    }
  }

  Object.assign(N, {
    act,
    isActing: () => running > 0,
    openScanNow,
    scanRange,
    scanAgain,
    markKnown,
    forget,
  });
})();
