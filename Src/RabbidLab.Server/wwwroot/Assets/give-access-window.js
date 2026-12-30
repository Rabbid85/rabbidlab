// Connected apps: the window for an access rule, a group in Active Directory and what its members get in each app
(() => {
  const R = window.RabbidLab;
  const A = R.connectedApps;
  const { $, esc, svg, send, toast, count, sameText } = R;

  const dialog = $('ap-give');
  const body = $('ap-give-body');
  const MODES = { auto: 'Automatically', hand: 'After I approve each one' };

  // to is a set of group ids by app id. plan is what saving would do, null while the server works it out.
  // ofRule and ownMode are for going back when they pick another group
  let giving = null;
  let adGroups = [];

  function idsIn(app) {
    if (!giving.to.has(app)) {
      giving.to.set(app, new Set());
    }
    return giving.to.get(app);
  }

  const targets = () => [...giving.to].flatMap(([app, groups]) => [...groups].map((group) => ({ app, group })));
  const isReady = () => giving.ad && targets().length > 0;
  const isGroup = (dn) => sameText(dn, giving.ad);

  // --- drawing ---
  function appHtml(app) {
    const names = app.groups.filter((group) => idsIn(app.id).has(group.id)).map((group) => group.name);
    return `
      <div class="ap-v">
        <span>${esc(app.name)}</span>
        <button type="button" class="ap-pickb${names.length ? '' : ' none'}" data-ap-roles="${esc(app.id)}">
          ${R.ell(names.length ? R.shortList(names, 2) : 'Nothing')}
          ${names.length > 1 ? `<small>${names.length}</small>` : ''}
          ${svg('chevron-down')}
        </button>
      </div>`;
  }

  function planSummary() {
    if (!giving.plan) {
      return '';
    }
    const number = (kind) => giving.plan.filter((change) => change.kind === kind).length;
    const parts = [
      number('create') && count(number('create'), 'account to make', 'accounts to make'),
      number('add') && `${number('add')} to give`,
      number('blocked') && `${number('blocked')} blocked`,
    ];
    return parts.filter(Boolean).join(' · ') || 'Nothing changes now';
  }

  function planHtml() {
    if (!isReady()) {
      return '<p class="muted">Select a group, and at least one group or role to give.</p>';
    }
    if (!giving.plan) {
      return '<div data-skel="rows:2"></div>';
    }
    return giving.plan.map((change) => A.changeRow(change)).join('')
      || '<p class="muted">Everyone in the group already has these. New members get them when they join.</p>';
  }

  function draw() {
    const groups = adGroups.map(({ dn, name }) => `<option value="${esc(dn)}"${isGroup(dn) ? ' selected' : ''}>${esc(name)}</option>`);
    body.innerHTML = `
      <label class="ap-v">
        <span>Members of this Active Directory group</span>
        <select data-ap-ad${giving.id ? ' disabled' : ''}><option value="">Select a group</option>${groups.join('')}</select>
      </label>
      <h3>Get these groups and roles</h3>
      ${A.data().apps.map(appHtml).join('')}
      <div class="ap-when">
        <span>Members get them</span>
        ${A.choiceButtons('data-ap-mode', 'Members get them', MODES, giving.mode)}
      </div>
      <h3>What happens <small>${esc(planSummary())}</small></h3>
      <div class="ap-plan">${planHtml()}</div>`;
    R.skeleton.scan(body);
    $('ap-give-go').disabled = !isReady();
  }

  const ruleToSend = () => ({ id: giving.id || null, ad: giving.ad, adName: giving.adName, to: targets(), mode: giving.mode });

  // asked again after every change, only the newest answer counts
  async function preview() {
    const mine = giving;
    mine.asked += 1;
    const asked = mine.asked;
    mine.plan = null;
    draw();
    if (!isReady()) {
      return;
    }

    let plan = [];
    let problem = '';
    try {
      ({ plan } = await send('/api/apps/rules/preview', ruleToSend()));
    } catch (error) {
      problem = error.message;
    }
    if (giving === mine && mine.asked === asked) {
      mine.plan = plan;
      draw();
      R.say('ap-give-problem', problem);
    }
  }

  // --- opening ---
  // rule to edit one, app and group to start with those
  A.openGive = async ({ rule = null, app = '', group = '' } = {}) => {
    const mine = {
      id: rule?.id || '',
      ad: rule?.ad || '',
      adName: rule?.adName || '',
      mode: rule?.mode || 'auto',
      to: new Map(),
      ofRule: [],
      ownMode: rule?.mode || 'auto',
      plan: null,
      asked: 0,
    };
    giving = mine;
    (rule?.to || []).forEach((target) => idsIn(target.app).add(target.group));
    if (group) {
      idsIn(app).add(group);
    }

    $('ap-give-title').textContent = rule ? `Edit the rule for ${rule.adName}` : 'Give access';
    $('ap-give-go').disabled = true;
    R.say('ap-give-problem', '');
    dialog.showModal();
    R.skeleton(body, 'form', 4);

    let problem = '';
    try {
      const groups = await R.keep('/api/ad/groups', 60000);
      adGroups = [...groups].sort((a, b) => a.name.localeCompare(b.name));
    } catch (error) {
      problem = error.message;
      adGroups = rule ? [{ dn: rule.ad, name: rule.adName }] : [];
    }
    if (giving === mine) {
      R.say('ap-give-problem', problem);
      preview();
    }
  };

  // --- choosing ---
  // a group has one rule. when it has one already that's what they edit, so start with what it gives
  function chooseGroup(dn) {
    giving.ofRule.forEach(({ app, group }) => idsIn(app).delete(group));
    giving.ad = dn;
    giving.adName = adGroups.find((group) => group.dn === dn)?.name || '';

    const rule = A.data().rules.find((other) => isGroup(other.ad));
    giving.ofRule = (rule?.to || []).filter(({ app, group }) => !idsIn(app).has(group));
    giving.ofRule.forEach(({ app, group }) => idsIn(app).add(group));
    giving.mode = rule?.mode || giving.ownMode;
    preview();
  }

  function openGroupsOf(app, button) {
    // only say which is a role when there are both
    const hasTypes = new Set(app.groups.map((group) => group.type)).size > 1;
    R.picker.open(button, {
      key: `ap-roles:${app.id}`,
      stars: false,
      items: app.groups.map(({ id, name, type }) => ({ key: id, label: hasTypes ? `${name} (${type.toLowerCase()})` : name })),
      picked: idsIn(app.id),
      change: preview,
    });
  }

  dialog.addEventListener('change', ({ target }) => {
    if (target.matches('[data-ap-ad]')) {
      chooseGroup(target.value);
    }
  });

  dialog.addEventListener('click', ({ target }) => {
    const mode = target.closest('[data-ap-mode]')?.dataset.apMode;
    const button = target.closest('[data-ap-roles]');
    if (mode) {
      giving.mode = mode;
      giving.ownMode = mode;
      draw();
    } else if (button) {
      openGroupsOf(A.findApp(button.dataset.apRoles), button);
    }
  });

  // --- saving ---
  async function save() {
    const { adName, mode } = giving;
    const isAutomatic = mode === 'auto';
    R.say('ap-give-problem', '');
    R.busy(dialog, `Giving ${adName} access`, isAutomatic ? 'Making accounts and giving groups and roles…' : 'Saving the rule…');
    try {
      const { id, done, failed } = await send('/api/apps/rules', ruleToSend());
      dialog.close();
      await A.load();
      if (failed) {
        const text = `${done} made. Each app's Activity says why the rest failed.`;
        toast(`${adName}: ${count(failed, 'change')} failed.`, text, { tone: 'warn' });
      } else {
        const rule = A.findRule(id);
        const names = rule ? A.gives(rule).flatMap((gives) => gives.names) : [];
        toast(`${adName} gets ${R.shortList(names, 3)}.`, savedText(isAutomatic, done));
      }
    } catch (error) {
      if (!error.cancelled) {
        R.say('ap-give-problem', error.message);
      }
    } finally {
      R.busy(dialog, '');
    }
  }

  function savedText(isAutomatic, done) {
    if (!isAutomatic) {
      return 'The changes wait under Review changes.';
    }
    return done ? `${count(done, 'change')} made in the apps.` : 'Everyone already had them.';
  }

  $('ap-give-cancel').addEventListener('click', () => dialog.close());
  $('ap-give-go').addEventListener('click', save);
  dialog.addEventListener('close', () => {
    R.picker.close();
    giving = null;
  });
})();
