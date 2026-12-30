// Settings, Lab, Network: the SNMP community and Reset
(() => {
  const R = window.RabbidLab;
  const { $, has, toast, sure, send } = R;
  const N = R.network;

  const community = $('ns-community');
  const resetButton = $('ns-reset');

  const isOpen = ([page, sub]) => page === 'settings' && sub === 'network';

  function jobsText({ any, list }) {
    if (!any) {
      return 'There are no scan jobs, so the network is scanned only when someone selects Scan now on Network.';
    }
    // no list without the permission to see jobs
    let who = 'Scan jobs decide';
    if (list) {
      who = list.length === 1 ? '1 scan job decides' : `${list.length} scan jobs decide`;
    }
    return `${who} which ranges are scanned on a schedule, and how. Each is changed in Automation, Jobs.`;
  }

  function draw() {
    const data = N.data();
    if (!data || !isOpen(R.where())) {
      return;
    }
    $('ns-jobs').textContent = jobsText(data.jobs);
    if (document.activeElement !== community) {
      community.value = data.community || 'public';
    }
    resetButton.disabled = !!data.scan;
    resetButton.dataset.tip = data.scan ? 'A scan is running' : '';
  }

  async function load() {
    const problem = await N.read();
    R.say('ns-problem', problem);
    draw();
  }

  async function saveCommunity() {
    try {
      N.take(await send('/api/network/settings', { community: community.value.trim() }));
      R.say('ns-problem', '');
      toast('SNMP community saved.');
    } catch (error) {
      if (!error.cancelled) {
        R.say('ns-problem', error.message);
      }
    }
    draw();
  }

  async function reset() {
    if (await N.act(() => send('/api/network/reset', {}))) {
      draw();
      toast('Network reset.', 'The next scan finds the devices again.');
    }
  }

  function askReset() {
    const lead = 'Every discovered device is removed from Network, with any name or type set here by hand. '
      + 'Nothing changes on the devices, and the computers on Devices and their clients stay. '
      + 'The next scan finds them again and marks none as new.';
    sure('Reset Network?', lead, 'Reset', reset);
  }

  community.addEventListener('change', saveCommunity);
  resetButton.addEventListener('click', askReset);
  document.addEventListener('rabbidlab:show', (event) => {
    if (isOpen(event.detail) && has('network.settings')) {
      load();
    }
  });
})();
