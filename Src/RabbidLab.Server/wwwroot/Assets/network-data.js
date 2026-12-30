// Network: what the server last said, and what's new in it
(() => {
  const R = window.RabbidLab;
  const { has, toast, get, count, toMs } = R;
  const N = R.network;
  const { nameOf } = N.words;

  const MOST_NAMED = 4;

  let data = null; // /api/network
  let problem = '';
  const arrivals = new Map(); // device id, when it showed up while the page was open

  const devices = () => data?.devices || [];
  const find = (id) => devices().find((device) => device.id === id);
  const nameAndAddress = (device) => `${nameOf(device)} (${device.ip})`;

  function announce(news) {
    if (news.length === 1) {
      const [device] = news;
      toast('New device on the network:', `${nameAndAddress(device)}.`, {
        stay: true,
        action: { label: 'Open', run: () => N.panel.open(find(device.id)) },
      });
    } else if (news.length > 1) {
      const more = news.length > MOST_NAMED ? ', and more.' : '.';
      toast(`${news.length} new devices on the network.`, news.slice(0, MOST_NAMED).map(nameAndAddress).join(', ') + more);
    }
  }

  function finish(scan) {
    N.strips.waveNext(scan);
    const since = toMs(scan.started);
    const answered = devices().filter((device) => device.online && scan.ranges.includes(device.range)).length;
    const news = devices().filter((device) => device.isNew && toMs(device.first) >= since).length;
    const newsText = news ? `${count(news, 'new device')} found.` : 'No new devices found.';
    toast('Scan complete.', `${count(answered, 'device')} answered. ${newsText}`);
  }

  function take(answer) {
    const before = data;
    data = answer;
    problem = '';
    if (!before) {
      return;
    }

    const known = new Set(before.devices.map((device) => device.id));
    const found = data.devices.filter((device) => !known.has(device.id));
    for (const device of found) {
      arrivals.set(device.id, Date.now());
    }
    announce(found.filter((device) => device.isNew));
    if (before.scan && !data.scan) {
      finish(before.scan);
    }
  }

  // gives back what went wrong, if anything
  async function read() {
    try {
      take(await get('/api/network'));
      return '';
    } catch (error) {
      if (!data) {
        problem = error.message;
      }
      return error.message;
    }
  }

  Object.assign(N, {
    data: () => data,
    problem: () => problem,
    devices,
    find,
    rangeOf: (device) => data?.ranges.find((range) => range.id === device.range),
    canScan: () => has('network.scan'),
    arrivals,
    nameAndAddress,
    take,
    read,
    // for another page, which has no use for toasts
    replace(answer) {
      data = answer;
    },
  });
})();
