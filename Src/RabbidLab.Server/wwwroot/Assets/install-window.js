// Install software as a window: from a computer's Actions, or from Software for people who can't make jobs
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, has, toast, send, say, BRAKE, many, names, oops, software } = R;

  let request = null; // { apps, computers, name }, apps or computers is null when it's picked in the window

  D.packageNames = (items) => (items.length <= 3 ? items.map((item) => item.name).join(', ') : many(items.length, 'package'));

  D.install = ({ apps, group = null, name = '' }) => {
    if (!has('jobs.manage')) {
      openWindow({ apps, name });
      return;
    }

    R.jobs.install({
      apps: group ? [] : apps.map((item) => item.id),
      groups: group ? [group] : [],
      back: group ? '#seats/swgroups' : '#seats/installs',
    });
  };

  function approvedComputers() {
    return D.computers()
      .filter((computer) => computer.approved)
      .sort((a, b) => a.computer.localeCompare(b.computer));
  }

  const isOnline = (computer) => D.stateOf(computer) === 'online';

  function chosenComputers() {
    if (request.computers) {
      return request.computers;
    }

    const choice = $('ins-on').value;
    if (choice === 'all') {
      return approvedComputers();
    }
    if (choice === 'online') {
      return approvedComputers().filter(isOnline);
    }
    if (choice === 'ticked') {
      return approvedComputers().filter((computer) => D.picked.has(computer.id));
    }
    return approvedComputers().filter((computer) => `c:${computer.id}` === choice);
  }

  function chosenPackages() {
    return request.apps || [D.app($('ins-app').value)].filter(Boolean);
  }

  async function openWindow({ apps = null, on = null, name = '' }) {
    if (!D.apps().length) {
      try {
        await D.loadApps();
      } catch (error) {
        oops(error);
        return;
      }
    }

    const computers = on && on.filter((computer) => computer.approved && !computer.server);
    if (computers && !computers.length) {
      toast('No computers selected.', 'Select approved computers.', { tone: 'warn' });
      return;
    }

    request = { apps, computers, name };
    const lead = leadText();
    $('ins-title').textContent = titleText();
    $('ins-lead').textContent = lead;
    $('ins-lead').hidden = !lead;
    show(['ins-app', 'ins-app-label'], !apps);
    show(['ins-on', 'ins-on-label'], !computers);

    if (!apps) {
      $('ins-app').innerHTML = packageOptions();
    }
    if (!computers) {
      $('ins-on').innerHTML = computerOptions();
    }

    $('ins-count').value = '';
    say('ins-problem', '');
    draw();
    $('ins-dialog').showModal();
  }

  function show(ids, visible) {
    for (const id of ids) {
      $(id).hidden = !visible;
    }
  }

  function titleText() {
    const { apps, name } = request;
    if (!apps) {
      return 'Install software';
    }
    if (name) {
      return `Install ${name}`;
    }
    return `Install ${apps.length === 1 ? apps[0].name : many(apps.length, 'package')}`;
  }

  function leadText() {
    const { apps, computers, name } = request;
    const parts = [];

    if (apps?.length > 1) {
      parts.push(`${name ? 'In this order: ' : ''}${apps.map((item) => item.name).join(', ')}.`);
    }
    if (computers) {
      parts.push(`On ${names(computers)}.`);
    }
    return parts.join(' ');
  }

  function packageOptions() {
    const groups = software.categories.map((category) => {
      const inCategory = D.apps()
        .filter((item) => item.category === category)
        .sort((a, b) => a.name.localeCompare(b.name))
        .map((item) => [item.id, item.name]);

      return inCategory.length ? `<optgroup label="${esc(category)}">${R.options(inCategory)}</optgroup>` : '';
    });

    return `<option value="" selected disabled>Select a package</option>${groups.join('')}`;
  }

  function computerOptions() {
    const computers = approvedComputers();
    const ticked = computers.filter((computer) => D.picked.has(computer.id)).length;
    const online = computers.filter(isOnline).length;
    const single = computers.map((computer) => [`c:${computer.id}`, `${computer.computer}${isOnline(computer) ? '' : ' (offline)'}`]);

    return `
      <option value="" disabled${ticked ? '' : ' selected'}>Select computers</option>
      ${ticked ? `<option value="ticked" selected>Selected computers (${ticked})</option>` : ''}
      <option value="online">All online computers (${online})</option>
      <option value="all">All approved computers (${computers.length})</option>
      ${single.length ? `<optgroup label="Single computer">${R.options(single)}</optgroup>` : ''}`;
  }

  function draw() {
    const computers = chosenComputers();
    const packages = chosenPackages();
    const count = computers.length;

    show(['ins-count', 'ins-count-label'], count > BRAKE);
    $('ins-count-label').textContent = `This affects ${count} computers. Type ${count} to confirm`;
    $('ins-go').disabled = !count || !packages.length;
    $('ins-note').textContent = [
      howText(packages),
      ...extensionText(packages),
      offlineText(computers),
      'The output and who ran it are recorded in the Queue.',
    ].filter(Boolean).join(' ');
  }

  function howText(packages) {
    const several = packages.length > 1;
    const winget = packages.filter((item) => item.type === 'winget').length;

    if (winget === packages.length) {
      return `winget installs ${several ? 'them' : 'it'} for all users as SYSTEM. Packages that are already installed are updated.`;
    }
    if (winget) {
      return 'Each installs for all users as Local System: winget packages through winget, the others from their file share.'
        + ' A computer where a package is already detected is skipped.';
    }
    return `${several ? 'They install' : 'It installs'} for all users as Local System, from the file share. A computer where it is already detected is skipped.`;
  }

  function extensionText(packages) {
    return packages
      .filter((item) => item.extensions.length)
      .map((item) => `${item.name} also adds ${item.extensions.map((extension) => extension.name).join(', ')} to VS Code for each user.`);
  }

  function offlineText(computers) {
    const offline = computers.filter((computer) => D.stateOf(computer) === 'offline').length;

    if (!offline) {
      return '';
    }
    if (offline < computers.length) {
      return `${offline} ${offline === 1 ? 'is offline and receives' : 'are offline and receive'} the job when back online, within a day.`;
    }
    if (offline === 1) {
      return 'The computer is offline. The job runs when it is back online, within a day.';
    }
    return 'The computers are offline. The job runs when they are back online, within a day.';
  }

  async function install() {
    const computers = chosenComputers();
    const packages = chosenPackages();
    const body = {
      kind: 'install',
      apps: packages.map((item) => item.id),
      clients: computers.map((computer) => computer.id),
    };
    if (computers.length > BRAKE) {
      body.count = Number($('ins-count').value) || 0;
    }

    R.doing($('ins-go'), 'Sending');
    try {
      const job = await D.confirmed(() => send('/api/devices/run', body));
      $('ins-dialog').close();
      D.more.installs.acts.clear();
      toast('Installation requested.', `${request.name || D.packageNames(packages)} on ${names(computers)}.`);
      D.openJob(job.id);
    } catch (error) {
      if (!error.cancelled) {
        say('ins-problem', error.message);
      }
    }
    R.doing($('ins-go'));
  }

  $('ins-app').addEventListener('change', draw);
  $('ins-on').addEventListener('change', draw);
  $('ins-cancel').addEventListener('click', () => $('ins-dialog').close());
  $('ins-go').addEventListener('click', install);

  const itemsBefore = D.hooks.actItems;
  D.hooks.actItems = (item) => {
    const items = itemsBefore?.(item) || [];
    return has('seats.installs') ? [...items, item('install', 'Install software…')] : items;
  };

  const actBefore = D.hooks.act;
  D.hooks.act = (act, computers) => {
    if (act === 'install') {
      openWindow({ on: computers });
      return true;
    }
    return actBefore?.(act, computers) || false;
  };
})();
