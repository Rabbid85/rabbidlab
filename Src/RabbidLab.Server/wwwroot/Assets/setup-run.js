// Imaging, the window that runs a setup on computers that have Windows
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, esc, panel, toast, send, say, count, names, oops, options, BRAKE } = R;

  const dialog = $('im-run-dialog');
  let setup = null;

  const computers = () => I.catalog.computers;
  const inGroup = (id) => computers().filter((computer) => computer.chain.includes(id));

  function chosenComputers() {
    const chosen = $('im-run-on').value;
    if (chosen === 'online') {
      return computers().filter((computer) => computer.online);
    }
    if (chosen === 'all') {
      return computers();
    }
    if (chosen.startsWith('g:')) {
      return inGroup(chosen.slice('g:'.length));
    }
    return computers().filter((computer) => `c:${computer.id}` === chosen);
  }

  function depthOf(group) {
    const parent = I.catalog.groups.find((other) => other.id === group.parent);
    return parent ? depthOf(parent) + 1 : 0;
  }

  function computerOptions() {
    // a list swallows plain spaces at the start
    const groups = I.catalog.groups.map((group) => [
      `g:${group.id}`,
      `${'\u00a0\u00a0\u00a0'.repeat(depthOf(group))}${group.name} (${inGroup(group.id).length})`,
    ]);
    const single = computers().map((computer) => [
      `c:${computer.id}`,
      `${computer.computer}${computer.online ? '' : ' (offline)'}`,
    ]);
    const online = computers().filter((computer) => computer.online).length;

    return `
      <option value="" disabled selected>Select computers</option>
      <option value="online">All online computers (${online})</option>
      <option value="all">All approved computers (${computers().length})</option>
      ${groups.length ? `<optgroup label="Group">${options(groups)}</optgroup>` : ''}
      ${single.length ? `<optgroup label="Single computer">${options(single)}</optgroup>` : ''}`;
  }

  function noteText(chosen) {
    const how = 'Each computer runs the steps in order, as Local System. After a restart, the steps that follow wait for the computer to start again. '
      + 'Follow it in the Queue.';
    const off = chosen.filter((computer) => !computer.online).length;
    if (!off) {
      return how;
    }
    return `${how} ${count(off, 'computer is', 'computers are')} off and ${off === 1 ? 'runs' : 'run'} it when back online, within a day.`;
  }

  function draw() {
    const chosen = chosenComputers();
    const number = chosen.length;
    for (const id of ['im-run-count', 'im-run-count-label']) {
      $(id).hidden = number <= BRAKE;
    }
    $('im-run-count-label').textContent = `This affects ${number} computers. Type ${number} to confirm`;
    $('im-run-go').disabled = !number;
    $('im-run-note').textContent = noteText(chosen);
  }

  async function open(wanted) {
    try {
      // who's online changes all the time
      await I.loadCatalog();
    } catch (error) {
      oops(error);
      return;
    }

    setup = wanted;
    const blocks = setup.blocks.map((id) => I.findBlock(id)?.name).filter(Boolean);
    $('im-run-title').textContent = `Run ${setup.name}`;
    $('im-run-lead').textContent = blocks.join(', then ');
    $('im-run-on').innerHTML = computerOptions();
    $('im-run-count').value = '';
    say('im-run-problem', '');
    draw();
    dialog.showModal();
  }

  async function reloadList(id) {
    await I.load().catch(() => {});
    I.drawSetups();
    const now = I.findSetup(id);
    if (now && panel.shows('setup', id)) {
      I.openSetup(now);
    }
  }

  async function run() {
    const chosen = chosenComputers();
    const { id, name } = setup;
    const body = { clients: chosen.map((computer) => computer.id) };
    if (chosen.length > BRAKE) {
      body.count = Number($('im-run-count').value) || 0;
    }

    R.doing($('im-run-go'), 'Starting');
    try {
      const { problem } = await send(`/api/imaging/setups/${encodeURIComponent(id)}/run`, body);
      dialog.close();
      if (problem) {
        toast(`${name} did not run.`, problem, { tone: 'warn' });
      } else {
        toast(`${name} started.`, `On ${names(chosen)}.`);
      }
      await reloadList(id);
    } catch (error) {
      if (!error.cancelled) {
        say('im-run-problem', error.message);
      }
    }
    R.doing($('im-run-go'));
  }

  $('im-run-on').addEventListener('change', draw);
  $('im-run-cancel').addEventListener('click', () => dialog.close());
  $('im-run-go').addEventListener('click', run);

  I.openRun = open;
})();
