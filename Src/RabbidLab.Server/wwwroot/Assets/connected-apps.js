// Connected apps: the apps, the access rules and what waits, and everything you can do to them. the page, panels and windows all use this
(() => {
  const R = window.RabbidLab;
  const { esc, svg, get, send, toast, sure, count, listed, oops, badge } = R;

  const MATCH_WAYS = { email: 'Email address', username: 'Username', hand: 'By hand' };
  const CHANGE_SIGNS = { create: '+', add: '+', drift: '−', blocked: '!' };

  // the answer of /api/apps, null until it's read
  let data = null;
  const redraws = [];

  // --- reading ---
  function take(answer) {
    data = answer;
    redraws.forEach((redraw) => redraw());
  }

  async function load() {
    try {
      const answer = await get('/api/apps');
      R.say('ap-problem', '');
      if (JSON.stringify(answer) !== JSON.stringify(data)) {
        take(answer);
      }
    } catch (error) {
      R.say('ap-problem', error.message);
      if (!data) {
        take({ apps: [], rules: [], plan: [], kinds: [], canManage: false });
      }
    }
  }

  // --- finding things ---
  const findApp = (id) => data?.apps.find((app) => app.id === id);
  const findRule = (id) => data?.rules.find((rule) => rule.id === id);
  const changesOf = (rule, ...kinds) => data.plan.filter((change) => change.rule === rule.id && kinds.includes(change.kind));
  const accountsIn = (app, state) => app.accounts.filter((account) => account.state === state).length;

  function statusOf(app) {
    if (app.problem) {
      return { text: 'Sync failed', tone: 'red' };
    }
    if (app.paused) {
      return { text: 'Paused', tone: 'grey' };
    }
    return accountsIn(app, 'torn') ? { text: 'Needs attention', tone: 'amber' } : { text: 'Connected', tone: 'green' };
  }

  // accounts that aren't a person don't count
  const matchedText = (app) => `${accountsIn(app, 'matched')} of ${app.accounts.length - accountsIn(app, 'np')}`;
  const lastSyncText = (app) => (app.lastSync ? R.when(app.lastSync) : 'Never');

  // what a rule gives, by app: { app, names }
  function gives(rule) {
    return data.apps
      .map((app) => {
        const ids = rule.to.filter((target) => target.app === app.id).map((target) => target.group);
        const names = ids.map((id) => app.groups.find((group) => group.id === id)?.name).filter(Boolean);
        return { app, names };
      })
      .filter(({ names }) => names.length);
  }

  // --- in words ---
  // "3 accounts", or whatever this app calls them
  const accountCount = (app, number) => count(number, app.account, `${app.account}s`);
  const groupCount = (app, number) => count(number, app.group, `${app.group}s`);

  // "Agents, Editors and 3 more"
  function shortList(names, most = 2) {
    return names.length <= most ? listed(names) : `${names.slice(0, most).join(', ')} and ${names.length - most} more`;
  }

  // --- small pieces ---
  const statusBadge = (app) => badge(statusOf(app).text, statusOf(app).tone);
  const appPicture = (app, size = '') => `<span class="pic ${size}">${esc(R.initials(app.name))}</span>`;
  const changeSign = ({ kind }) => `<span class="ap-mark ${kind}">${CHANGE_SIGNS[kind]}</span>`;

  function changeRow(change, button = '') {
    return `
      <div class="mrow">
        ${changeSign(change)}
        <div class="two">
          <b class="ap-wrap">${esc(change.text)}</b>
          <small>${esc(`${change.appName} · ${change.why}`)}</small>
        </div>
        ${button}
      </div>`;
  }

  // a section of the side panel with a button at the right of its name
  function sectionWith(button, title, body) {
    return R.section(title, body, button && `<span class="dw-sec-do">${button}</span>`);
  }

  const smallButton = (attributes, icon, text) => `<button type="button" class="small" ${attributes}>${svg(icon)}${text}</button>`;

  // buttons next to each other for one of a few, { value: label }
  function choiceButtons(attribute, label, choices, selected, isLocked = false) {
    const buttons = Object.entries(choices).map(([value, text]) => `
      <button type="button" ${attribute}="${value}" aria-pressed="${value === selected}"${isLocked ? ' disabled' : ''}>${text}</button>`);
    return `<div class="seg" role="group" aria-label="${label}">${buttons.join('')}</div>`;
  }

  // --- changing an app ---
  // some may have worked before one failed, so read it all again either way
  async function change(work) {
    try {
      await work();
    } catch (error) {
      oops(error);
    }
    await load();
  }

  async function sync(apps) {
    const isOne = apps.length === 1;
    toast(isOne ? `Syncing ${apps[0].name}` : `Syncing ${apps.length} apps`, 'Reading accounts, groups and roles…', { stay: true });

    const failed = [];
    for (const app of apps) {
      try {
        const { ok, problem } = await send(`/api/apps/${app.id}/sync`, {});
        if (!ok) {
          failed.push(`${app.name}: ${problem}`);
        }
      } catch (error) {
        failed.push(`${app.name}: ${error.message}`);
      }
    }
    await load();

    if (failed.length) {
      toast('Sync failed.', failed.join(' '), { tone: 'warn' });
    } else {
      toast('Sync completed.', isOne ? `${apps[0].name} is up to date.` : `${apps.length} apps are up to date.`);
    }
  }

  // says what was done, or why one of them failed
  async function sendAndSay(rows, sendOne, title, text) {
    const { done, problem } = await R.sendEach(rows, sendOne);
    await load();
    if (problem) {
      toast('The operation failed.', problem, { tone: 'warn' });
    } else if (done) {
      toast(title, text);
    }
  }

  function pause(apps, isPaused) {
    return sendAndSay(
      apps,
      (app) => send(`/api/apps/${app.id}/pause`, { on: isPaused }),
      isPaused ? 'Sync paused.' : 'Sync resumed.',
      listed(apps.map((app) => app.name)),
    );
  }

  function removeApps(apps) {
    const isOne = apps.length === 1;
    const lead = `${R.app()} stops reading ${isOne ? 'the app' : 'these apps'} and deletes the saved secret.`
      + ' Nothing is changed in the app. Access rules stop giving its groups and roles.';
    sure(isOne ? `Remove ${apps[0].name}?` : `Remove ${apps.length} apps?`, lead, 'Remove', () => sendAndSay(
      apps,
      (app) => send(`/api/apps/${app.id}/delete`, {}),
      isOne ? 'App removed.' : `${apps.length} apps removed.`,
      listed(apps.map((app) => app.name)),
    ));
  }

  function deleteRules(rules) {
    const isOne = rules.length === 1;
    const lead = 'Nobody loses access now. The groups and roles stop following the Active Directory group.';
    sure(isOne ? `Delete the rule for ${rules[0].adName}?` : `Delete ${rules.length} rules?`, lead, 'Delete', () => sendAndSay(
      rules,
      (rule) => send(`/api/apps/rules/${rule.id}/delete`, {}),
      isOne ? 'Rule deleted.' : `${rules.length} rules deleted.`,
      'Nobody lost access in any app.',
    ));
  }

  R.connectedApps = {
    MATCH_WAYS,
    data: () => data,
    canManage: () => !!data?.canManage,
    isOpen: () => R.where()[0] === 'apps',
    onRead: (redraw) => redraws.push(redraw),
    take,
    load,
    findApp,
    findRule,
    changesOf,
    accountsIn,
    statusOf,
    matchedText,
    lastSyncText,
    gives,
    accountCount,
    groupCount,
    shortList,
    statusBadge,
    appPicture,
    changeSign,
    changeRow,
    sectionWith,
    smallButton,
    choiceButtons,
    change,
    sync,
    pause,
    removeApps,
    deleteRules,
  };
})();
