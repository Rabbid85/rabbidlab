// Devices, Device policies: what reaches the computers of each group
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, get, send, toast, has, many, listed, head, section, qa, strip, none, when, panel, nameCell, ell, muted, toMs } = R;

  const NEVER_RELEASED = { value: 0, label: 'Never released' };
  const releasedAfter = (days) => ({ value: days, label: `Released after ${days} days offline` });

  // label is what the menu says, short is what the list and the box say when that's too long
  const SETTINGS = {
    watch: {
      title: 'What the client does',
      column: 'Watched programs',
      choices: [
        { value: 'end', label: 'Look for them, and block the ones set to block', short: 'Blocked and reported' },
        { value: 'report', label: 'Look for them, and only report', short: 'Reported only' },
        { value: 'off', label: 'Do not look for them', short: 'Not looked for' },
      ],
    },
    offline: {
      title: 'Alert when a computer stops checking in',
      column: 'Stops checking in',
      choices: [
        { value: 0, label: 'No alert' },
        { value: 5, label: 'After 5 minutes' },
        { value: 15, label: 'After 15 minutes' },
        { value: 30, label: 'After 30 minutes' },
        { value: 60, label: 'After 1 hour' },
      ],
    },
    help: {
      title: 'Ask IT for help',
      column: 'Ask IT for help',
      choices: [
        { value: true, label: 'Shown in the client' },
        { value: false, label: 'Not shown' },
      ],
    },
    pictures: {
      title: 'Pictures of the screens, with a request',
      column: 'Pictures of the screens',
      choices: [
        { value: 'all', label: 'Every screen' },
        { value: 'ask', label: 'Only if they tick it' },
        { value: 'never', label: 'Never' },
      ],
    },
    unlock: {
      title: 'Uninstall lock',
      column: 'Uninstall lock',
      choices: [releasedAfter(30), NEVER_RELEASED],
    },
  };

  const VIEW_ONLY = 'Your roles can view this policy and cannot change it.';
  const HIDDEN_POLICY = 'A policy you cannot see';
  const LEVEL = { view: 1, edit: 2, full: 3 };

  let data = null;
  const all = () => data?.policies || [];
  const groups = () => data?.groups || [];
  const workflows = () => data?.workflows || [];
  const find = (id) => all().find((policy) => policy.id === id);
  const findGroup = (id) => groups().find((group) => group.id === id);
  const encoded = (policy) => encodeURIComponent(policy.id);

  // the server also names the ones they can't open, for setting levels on a role
  const visible = () => all().filter((policy) => policy.mine >= LEVEL.view);
  const canDelete = (policy) => policy.mine >= LEVEL.full && !policy.groups.length;

  async function load() {
    data = await get('/api/devices/policies');
  }

  async function reload() {
    // a failed read keeps the old list
    await load().catch(() => {});
    D.draw();

    const id = openId();
    if (id) {
      const policy = find(id);
      if (policy?.mine) {
        openPolicy(policy, true);
      } else {
        panel.close();
      }
    }

    D.panelAgain();
    document.dispatchEvent(new CustomEvent('rabbidlab:policies'));
  }

  // --- in words ---
  function choicesOf(key, policy) {
    const { choices } = SETTINGS[key];
    // an old policy can have some other number of days
    if (key === 'unlock' && !choices.some((choice) => choice.value === policy.unlock)) {
      return [...choices, releasedAfter(policy.unlock)];
    }
    return choices;
  }

  function settingText(key, policy) {
    const choice = choicesOf(key, policy).find(({ value }) => value === policy[key]);
    return choice ? choice.short || choice.label : '';
  }

  function usedBy(policy) {
    return listed(policy.groups.map((id) => findGroup(id)?.name).filter(Boolean)) || 'No group';
  }

  const workflowsOn = (policy) => workflows().filter((workflow) => !policy.off.includes(workflow.id));

  function workflowsText(policy) {
    const total = workflows().length;
    const on = workflowsOn(policy).length;
    if (!total) {
      return 'None yet';
    }
    if (on === total) {
      return `All ${total}`;
    }
    return on ? `${on} of ${total}` : 'None';
  }

  function reachText(count) {
    return `${many(count)} ${count === 1 ? 'gets' : 'get'} it at the next check-in, within 5 minutes.`;
  }

  // what a group's computers get, empty until the policies are read
  function policyOf(groupId) {
    const group = findGroup(groupId);
    if (!group) {
      return '';
    }
    return group.gets ? find(group.gets)?.name || HIDDEN_POLICY : 'By what each computer is';
  }

  // --- the list ---
  function settingColumn(key, width, on = false) {
    return {
      key,
      label: SETTINGS[key].column,
      w: width,
      on,
      filter: on,
      get: (policy) => settingText(key, policy),
      cell: (policy) => ell(settingText(key, policy)),
    };
  }

  const COLUMNS = [
    { key: 'name', label: 'Policy', w: 210, fixed: true, get: (p) => p.name, cell: (p) => nameCell('policy', p.name) },
    { key: 'used', label: 'Used by', w: 230, on: true, get: usedBy, cell: (p) => ell(usedBy(p), p.groups.length ? '' : 'muted') },
    { key: 'computers', label: 'Computers', w: 110, on: true, nofilter: true, get: (p) => p.computers },
    {
      key: 'flows',
      label: 'Workflows',
      w: 120,
      on: true,
      nofilter: true,
      get: (p) => workflowsOn(p).length,
      text: workflowsText,
      cell: (p) => ell(workflowsText(p)),
    },
    settingColumn('watch', 170, true),
    settingColumn('offline', 160),
    settingColumn('help', 160),
    settingColumn('pictures', 170),
    settingColumn('unlock', 220),
    { key: 'who', label: 'Changed by', w: 130, get: (p) => R.personName(p.by) },
    {
      key: 'changed',
      label: 'Modified',
      w: 150,
      nofilter: true,
      get: (p) => toMs(p.changed),
      text: (p) => p.changed || '',
      cell: (p) => muted(when(p.changed)),
    },
  ];

  let gridMade = null;

  function grid() {
    gridMade ||= R.grid({
      el: $('dv-policies'),
      key: 'policies',
      sort: { key: 'name', dir: 1 },
      lead: R.grid.tickColumn('polTick'),
      picked: () => list.rows().length,
      clear: () => list.clear(),
      cols: COLUMNS,
      row: (policy) => ` data-row="policy:${esc(policy.id)}"`,
      empty: emptyText,
      loading: () => !data && !D.failed(),
      redraw: () => D.draw(),
    });
    return gridMade;
  }

  const list = R.tickedList({
    table: $('dv-policies'),
    attr: 'polTick',
    grid,
    rows: visible,
    file: 'device-policies-ticked',
    changed: () => D.drawPicked(),
    menu: openActions,
    open: (row) => {
      if (panel.shows('devices', row)) {
        panel.close();
      } else {
        openPolicy(find(row.slice('policy:'.length)));
      }
    },
  });

  function emptyText() {
    if (!data) {
      return 'Could not load the list.';
    }
    if (visible().length) {
      return 'No matching policies.';
    }
    return 'Your roles have no level for any device policy. A level is set on the role, in Roles and people.';
  }

  function openActions(place, ticked) {
    const deletable = ticked.filter(canDelete).length;

    list.openActions(place, ticked, {
      last: [{ act: 'delete', label: 'Delete…', hint: String(deletable), danger: true, disabled: !deletable }],
      pick: () => deletePolicies(ticked),
    });
  }

  D.lists.policies = [
    'Device policies',
    'policy',
    'What reaches the computers of each group: the workflows that run, watched programs, alerts, and what the client shows.',
  ];
  D.more.policies = {
    table: 'dv-policies',
    grid,
    rows: visible,
    count: () => (data ? visible().length : ''),
    can: () => has('seats.view'),
    noun: 'policies',
    load,
    empty: emptyText,
    acts: {
      can: () => true,
      count: () => list.rows().length,
      open: list.openMenu,
    },
  };

  function deletePolicies(policies) {
    const deletable = policies.filter(canDelete);
    const left = policies.length - deletable.length;

    let lead = 'No group uses it, so nothing changes on any computer.';
    if (deletable.length > 1) {
      lead = `${listed(deletable.map((policy) => policy.name))}. No group uses them, so nothing changes on any computer.`;
    }
    if (left) {
      lead += ` ${left} that a group uses or that your roles cannot delete ${left === 1 ? 'is' : 'are'} left out.`;
    }

    R.deleteRows({
      rows: deletable,
      noun: 'policy',
      nouns: 'policies',
      lead,
      sendOne: async (policy) => {
        await send(`/api/devices/policies/${encoded(policy)}/delete`);
        list.picked.delete(policy.id);
      },
      after: reload,
    });
  }

  // --- the panel ---
  let drawnFrom = '';

  function openId() {
    return panel.is('devices') && panel.key.startsWith('policy:') ? panel.key.slice('policy:'.length) : '';
  }

  function everythingShown(policy) {
    return JSON.stringify([policy, data.groups, data.workflows, data.alert]);
  }

  function whyNotSetting(policy, key) {
    if (policy.mine < LEVEL.edit) {
      return VIEW_ONLY;
    }
    if (key === 'watch' && !has('seats.watch')) {
      return 'Takes Change watched programs.';
    }
    return '';
  }

  function whyNotWorkflows(policy) {
    if (policy.mine < LEVEL.edit) {
      return VIEW_ONLY;
    }
    return has('seats.workflows') ? '' : 'Takes Manage workflows.';
  }

  function whyNotGroup(group) {
    const isLocked = group.gets && !(find(group.gets)?.mine >= LEVEL.edit);
    return isLocked ? 'Your roles cannot change the policy it has now.' : '';
  }

  const disabledHtml = (problem) => (problem ? ` disabled data-tip="${esc(problem)}"` : '');

  function boxHtml(attribute, text, problem) {
    return `
      <button type="button" class="pp-lv pp-glv" ${attribute} aria-haspopup="menu" aria-expanded="false"${disabledHtml(problem)}>
        ${ell(text)}${svg('chevron-down')}
      </button>`;
  }

  function settingHtml(policy, key) {
    return `
      <div class="pp-gl">
        <span class="pp-two pp-wrap"><b>${esc(SETTINGS[key].title)}</b></span>
        ${boxHtml(`data-pol-set="${key}"`, settingText(key, policy), whyNotSetting(policy, key))}
      </div>`;
  }

  function settingsHtml(policy, ...keys) {
    return `<div class="pp-access">${keys.map((key) => settingHtml(policy, key)).join('')}</div>`;
  }

  function noteHtml(text, isWarning = false) {
    return `<p class="dw-how${isWarning ? ' warn' : ''}">${esc(text)}</p>`;
  }

  // a workflow can be kept to some groups, a tick here doesn't get past that
  function leftOutGroups(policy, workflow) {
    if (!workflow.groups || policy.off.includes(workflow.id)) {
      return [];
    }
    return policy.reach
      .filter((id) => !workflow.groups.includes(id))
      .map((id) => findGroup(id)?.name)
      .filter(Boolean);
  }

  function workflowHtml(policy, workflow) {
    const leftOut = leftOutGroups(policy, workflow);
    const checked = policy.off.includes(workflow.id) ? '' : ' checked';

    let about = `${workflow.on ? '' : 'Disabled. '}${R.workflows.whenText(workflow)}. Runs ${workflow.jobs.join(', then ')}.`;
    if (leftOut.length) {
      about += ` It does not start in ${listed(leftOut)}: those computers are not in the workflow.`;
    }

    const problem = whyNotWorkflows(policy);
    return `
      <label class="pp-gl pol-flow">
        <span class="pp-two pp-wrap">
          <b>${esc(workflow.name)}</b>
          <small>${esc(about)}</small>
        </span>
        <input type="checkbox" data-pol-flow="${esc(workflow.id)}" aria-label="${esc(workflow.name)}"${checked}${disabledHtml(problem)}>
      </label>`;
  }

  function workflowsHtml(policy) {
    if (!workflows().length) {
      return none('No workflows yet. One made under Workflows runs on these computers until it is unticked here.');
    }
    return `<div class="pp-access">${workflows().map((workflow) => workflowHtml(policy, workflow)).join('')}</div>`
      + noteHtml('A workflow made later is ticked in every policy until it is unticked.');
  }

  function alertHtml() {
    const { on, to } = data.alert;
    if (on && to.length) {
      return noteHtml(`The alert is sent to ${listed(to)}.`);
    }
    const state = on ? 'sent to nobody yet' : 'turned off';
    return noteHtml(`The alert itself is ${state}: nothing is sent until that is set under Alerts.`, true);
  }

  function groupPolicyText(group) {
    if (group.policy) {
      return find(group.policy)?.name || HIDDEN_POLICY;
    }
    return group.parent ? `Same as ${findGroup(group.parent)?.name || ''}` : 'By what each computer is';
  }

  function groupHtml(group) {
    const about = group.policy || group.parent ? '' : '. Each gets the policy of the group it would be in by itself';
    return `
      <div class="pp-gl${group.parent ? ' kid' : ''}">
        <span class="pp-two pp-wrap">
          <b>${esc(group.name)}</b>
          <small>${esc(many(group.computers) + about)}</small>
        </span>
        ${boxHtml(`data-pol-use="${esc(group.id)}"`, groupPolicyText(group), whyNotGroup(group))}
      </div>`;
  }

  function buttonsHtml(policy) {
    return `
      <div class="dw-bar">
        ${policy.mine >= LEVEL.edit ? qa('data-pol-rename', 'edit', 'Rename') : ''}
        ${data.canMake ? qa('data-pol-copy', 'copy', 'Make a copy') : ''}
        ${canDelete(policy) ? qa('data-pol-delete', 'trash', 'Delete') : ''}
      </div>`;
  }

  function topFacts(policy) {
    const top = [
      ['Computers', String(policy.computers)],
      ['Used by', esc(usedBy(policy))],
    ];
    if (policy.changed) {
      const by = policy.by ? `, by ${R.personName(policy.by)}` : '';
      top.push(['Changed', esc(when(policy.changed) + by)]);
    }
    return strip(top);
  }

  function openPolicy(policy, keepScroll = false) {
    const scroll = keepScroll ? panel.body.scrollTop : 0;
    const about = policy.mine >= LEVEL.edit
      ? 'A change is saved as you make it, and reaches the computers at their next check-in, within 5 minutes.'
      : VIEW_ONLY;
    const users = policy.groups.length ? `used by ${usedBy(policy)}` : 'no group uses it';
    const ticked = workflows().length ? ` <small>${workflowsOn(policy).length} of ${workflows().length}</small>` : '';

    panel.body.innerHTML = head('policy', policy.name, `Device policy · ${users}`)
      + buttonsHtml(policy)
      + topFacts(policy)
      + `<p class="dw-how pol-how">${about}</p>`
      + section(`Workflows${ticked}`, workflowsHtml(policy))
      + section('Watched programs', settingsHtml(policy, 'watch')
        + noteHtml('The programs themselves, and which of them are blocked, are under Devices, Watched programs.'))
      + section('Alerts', settingsHtml(policy, 'offline') + alertHtml())
      + section('The client', settingsHtml(policy, 'help', 'pictures', 'unlock'))
      + section('The policy each group uses', `<div class="pp-access">${groups().map(groupHtml).join('')}</div>`
        + noteHtml('A group inside another uses the same policy until it is given its own. '
          + 'To see what a computer gets, look at its group.'));

    R.paint(panel.body);
    panel.open('devices', `policy:${policy.id}`);
    panel.body.scrollTop = scroll;
    drawnFrom = everythingShown(policy);
    D.mark();
  }

  // --- changing one ---
  // workflows and the alert run on the server, so those count right away
  async function change(policy, values, what, rightAway = false) {
    try {
      await send(`/api/devices/policies/${encoded(policy)}`, values);
    } catch (error) {
      if (!error.cancelled) {
        toast(`Could not change ${policy.name}.`, error.message, { tone: 'warn' });
      }
      await reload(); // puts the tick back
      return;
    }

    await reload();
    const { computers } = find(policy.id) || policy;
    let reach = 'No computer uses it yet.';
    if (computers) {
      reach = rightAway ? `It counts for ${many(computers)} from now.` : reachText(computers);
    }
    toast(`${policy.name} was changed.`, `${what} ${reach}`);
  }

  function openSettingMenu(button, policy) {
    const key = button.dataset.polSet;
    const { title, column } = SETTINGS[key];
    const choices = choicesOf(key, policy);

    R.actions.open(button, {
      items: choices.map(({ value, label }) => {
        const isNow = value === policy[key];
        return { act: String(value), label, hint: isNow ? 'Now' : '', disabled: isNow };
      }),
      pick: (act) => {
        const { value, label } = choices.find((choice) => String(choice.value) === act);
        change(policy, { [key]: value }, `${key === 'watch' ? column : title}: ${label}.`, key === 'offline');
      },
    });
  }

  // what a group does without a policy of its own; Servers and Workstations always have one
  function noOwnPolicy(group) {
    const parent = findGroup(group.parent);
    if (parent) {
      const parentPolicy = find(parent.gets)?.name || '';
      return [{ act: '', label: `Same as ${parent.name}`, hint: group.policy ? parentPolicy : 'Now', disabled: !group.policy }, '-'];
    }
    if (group.id === 'servers' || group.id === 'workstations') {
      return [];
    }
    return [{ act: '', label: 'By what each computer is', hint: group.policy ? '' : 'Now', disabled: !group.policy }, '-'];
  }

  function policyItem(policy, group) {
    const isNow = group.policy === policy.id;
    const isViewOnly = policy.mine < LEVEL.edit;
    let hint = '';
    if (isNow) {
      hint = 'Now';
    } else if (isViewOnly) {
      hint = 'View only';
    }
    return { act: policy.id, label: policy.name, hint, disabled: isNow || isViewOnly };
  }

  function openGroupMenu(button) {
    const group = findGroup(button.dataset.polUse);
    R.actions.open(button, {
      items: [...noOwnPolicy(group), ...visible().map((policy) => policyItem(policy, group))],
      pick: (id) => givePolicy(group, id),
    });
  }

  async function givePolicy(group, id) {
    try {
      await send('/api/devices/policies/use', { group: group.id, policy: id || null });
    } catch (error) {
      if (!error.cancelled) {
        toast(`Could not change the policy of ${group.name}.`, error.message, { tone: 'warn' });
      }
      return;
    }

    await reload();
    const parent = findGroup(group.parent);
    let title = `${group.name} has no policy of its own.`;
    if (id) {
      title = `${group.name} uses ${find(id)?.name}.`;
    } else if (parent) {
      title = `${group.name} uses the same as ${parent.name} again.`;
    }
    toast(title, group.computers ? reachText(group.computers) : 'It holds no computers yet.');
  }

  panel.el.addEventListener('click', (event) => {
    const policy = find(openId());
    const button = policy && event.target.closest('[data-pol-set], [data-pol-use], [data-pol-rename], [data-pol-copy], [data-pol-delete]');
    if (!button) {
      return;
    }

    if ('polSet' in button.dataset) {
      openSettingMenu(button, policy);
    } else if ('polUse' in button.dataset) {
      openGroupMenu(button);
    } else if ('polRename' in button.dataset) {
      R.policies.rename(policy);
    } else if ('polCopy' in button.dataset) {
      R.policies.add(policy.id);
    } else {
      deletePolicies([policy]);
    }
  });

  panel.el.addEventListener('change', (event) => {
    const box = event.target.closest('[data-pol-flow]');
    const policy = box && find(openId());
    if (!policy) {
      return;
    }

    const workflow = workflows().find(({ id }) => id === box.dataset.polFlow);
    const what = `${workflow.name} ${box.checked ? 'runs' : 'no longer runs'} on its computers.`;
    change(policy, { workflow: workflow.id, runs: box.checked }, what, true);
  });

  // --- from other pages ---
  D.hooks.groupNote = (computer) => {
    const policy = find(computer.policy);
    if (!policy?.mine) {
      return '';
    }
    const link = `<a href="#seats/policies" data-pol-open="${esc(policy.id)}">${esc(policy.name)}</a>`;
    return `<p class="dw-how">Its device policy is ${link}, from its group.</p>`;
  };

  function show(id) {
    R.after('#seats/policies', () => D.at() === 'policies' && find(id)?.mine, () => openPolicy(find(id)));
  }

  document.addEventListener('click', (event) => {
    const link = event.target.closest('[data-pol-open]');
    if (link) {
      event.preventDefault();
      show(link.dataset.polOpen);
    }
  });

  // --- keeping it up to date ---
  document.addEventListener('rabbidlab:show', (event) => {
    const [page, part] = event.detail;
    const namesPolicies = page === 'seats' || (page === 'settings' && (part === 'seats' || part === 'people'));
    if (namesPolicies && (has('seats.view') || has('access.view'))) {
      reload();
    }
  });

  D.onDraw('policies', () => {
    list.draw();
    const policy = find(openId());
    if (policy?.mine && everythingShown(policy) !== drawnFrom) {
      openPolicy(policy, true);
    }
  });

  // --- Overview ---
  R.homePart('devpol', {
    group: 'Devices',
    page: 'Devices',
    title: 'Device policies',
    icon: 'policy',
    about: 'Each policy and the computers that get it',
    can: () => has('seats.view'),
    open: ['Device policies', '#seats/policies'],
    cols: ['Policy', 'Computers', 'Used by', 'Changed'],
    none: 'No device policies yet.',
    every: 60000,
    read: async () => {
      await load();
      return visible().map((policy) => ({
        id: policy.id,
        name: policy.name,
        computers: policy.computers,
        used: usedBy(policy),
        changed: policy.changed,
      }));
    },
    rows: (policies) => policies
      .toSorted((a, b) => b.computers - a.computers || a.name.localeCompare(b.name))
      .map((policy) => ({
        id: policy.id,
        name: policy.name,
        v: [{ text: many(policy.computers), n: policy.computers }, policy.used, { at: policy.changed }],
      })),
    go: show,
  });

  R.policies = {
    list: all,
    visible,
    find,
    openId,
    show,
    reload,
    of: policyOf,
    isRead: () => !!data,
    canMake: () => !!data?.canMake,
    level: (number) => data?.levels[number] || '',
    // what New policy shows of the one it copies
    summary: (policy) => [
      ['Workflows', workflowsText(policy)],
      ...Object.keys(SETTINGS).map((key) => [SETTINGS[key].column, settingText(key, policy)]),
    ],
  };
})();
