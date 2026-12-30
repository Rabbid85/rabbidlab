// A role's levels: in the groups of computers, for the device policies and for the scripts. The side panel and New role both draw these
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, listed, people } = R;

  const GROUPS_ABOUT = 'View: sees the computers and their tabs. Run: also restarts, scripts, tools and installs, as far as this role\'s permissions go. Change: also their fields, group and notes. '
    + 'Remove: also decommissions them and removes them from Devices.';
  const POLICIES_ABOUT = 'View: sees the policy and which computers it reaches. Edit: also changes what it sets and which groups use it. Delete: also deletes one that no group uses. '
    + 'A role that edits new policies also makes them.';
  const SCRIPTS_ABOUT = 'Run: runs it without seeing what is in it. View: also reads it. Edit: also changes it. Delete: also removes it. A script in two categories runs only for a role with access to both. '
    + 'Every script runs as SYSTEM.';
  const RUN = 2; // from here up a role runs things in a group

  // --- the pieces ---
  function levelLook(level, highest) {
    if (level === 0) {
      return 'none';
    }
    return level === highest ? 'all' : 'some';
  }

  // o: attribute, id, text, level, highest (there is), mine (the most I may give), why (nobody may change it), beyond
  function levelButton(o) {
    const locked = o.why || (o.level > o.mine ? o.beyond : '');
    return `<button type="button" class="pp-lv pp-glv lv-${levelLook(o.level, o.highest)}" data-${o.attribute}="${esc(o.id)}" aria-haspopup="menu" aria-expanded="false"${locked ? ` disabled data-tip="${esc(locked)}"` : ''}>
        <span class="ell">${esc(o.text)}</span>
        ${svg('chevron-down')}
      </button>`;
  }

  const levelRow = ({ look = '', name, isChanged, about, extra = '', button }) => `
    <div class="pp-gl${look}">
      ${people.twoLines(`${esc(name)}${isChanged ? '<i class="pp-chg add">Will change</i>' : ''}`, esc(about))}
      ${extra}
      ${button}
    </div>`;

  const everything = (icon, text) => `<p class="pp-where">${svg(icon)}<span>${text}</span></p>`;
  const about = (text) => `<p class="hint pp-gkey">${esc(text)}</p>`;

  // isOwn is false when it follows another one, then its own level can be picked too
  function levelItems(names, now, mine, isOwn = true) {
    return names.map((label, level) => {
      const isNow = isOwn && level === now;
      const tooHigh = level > mine ? 'Above your own' : '';
      return { act: String(level), label, hint: isNow ? 'Now' : tooHigh, disabled: isNow || level > mine };
    });
  }

  // --- groups of computers: { levels: { group id: level }, newGroups } ---
  // groups.js comes later, the roles can be here before the groups
  const allGroups = () => R.groups?.list() || [];

  function groupLevel(x, group) {
    const parent = group.parent && R.groups.find(group.parent);
    return x.levels[group.id] ?? (parent ? groupLevel(x, parent) : x.newGroups);
  }

  const isGroupChanged = (x, was, group) =>
    groupLevel(x, group) !== groupLevel(was, group) || (group.id in x.levels) !== (group.id in was.levels);

  const groups = {
    attribute: 'glv',
    none: { levels: {}, newGroups: 0 },
    of: (role) => ({ levels: role.levels, newGroups: role.newGroups }),
    body: (x) => x,

    changes(x, was) {
      return allGroups().filter((group) => isGroupChanged(x, was, group)).length + (x.newGroups === was.newGroups ? 0 : 1);
    },

    // o: at, x, was (nothing for a new role), why, isAdmin
    view(o) {
      if (o.isAdmin) {
        return everything('monitor', 'Every computer, in every group.');
      }

      const button = (id, level, text, mine) => levelButton({
        attribute: `${o.at}-glv`,
        id,
        level,
        text,
        highest: 4,
        mine,
        why: o.why,
        beyond: 'Above your own roles\' level there.',
      });
      const rows = allGroups().map((group) => {
        const level = groupLevel(o.x, group);
        const follows = group.parent && !(group.id in o.x.levels);
        return levelRow({
          look: group.parent ? ' kid' : '',
          name: group.name,
          isChanged: o.was && isGroupChanged(o.x, o.was, group),
          about: count(group.computers, 'computer'),
          button: button(group.id, level, follows ? `Same as ${R.groups.name(group.parent)}` : R.groups.level(level), group.mine),
        });
      });
      const newOnes = levelRow({
        look: ' pp-gnew',
        name: 'New groups',
        isChanged: o.was && o.x.newGroups !== o.was.newGroups,
        about: 'What a group of its own made later starts with',
        button: button('new', o.x.newGroups, R.groups.level(o.x.newGroups), people.data.me.newGroups),
      });
      return `<div class="pp-access">${rows.join('')}${newOnes}</div>${about(GROUPS_ABOUT)}`;
    },

    menu(button, id, x, roleName, done) {
      const group = id === 'new' ? null : R.groups.find(id);
      const parent = group?.parent && R.groups.find(group.parent);
      const isOwn = !group || group.id in x.levels;
      const now = group ? groupLevel(x, group) : x.newGroups;
      const names = [0, 1, 2, 3, 4].map(R.groups.level);
      const same = { act: 'same', label: `Same as ${parent?.name}`, hint: isOwn ? R.groups.level(parent ? groupLevel(x, parent) : 0) : 'Now', disabled: !isOwn };

      R.actions.open(button, {
        items: [...(parent ? [same] : []), ...levelItems(names, now, group ? group.mine : people.data.me.newGroups, isOwn)],
        pick: (act) => {
          const next = { levels: { ...x.levels }, newGroups: x.newGroups };
          if (!group) {
            next.newGroups = Number(act);
          } else if (act === 'same') {
            delete next.levels[group.id];
          } else {
            next.levels[group.id] = Number(act);
          }
          askAboutServers(roleName, x, next, () => done(next));
        },
      });
    },

    // no higher than my own
    capped(x) {
      const levels = Object.entries(x.levels)
        .filter(([id]) => R.groups.find(id))
        .map(([id, level]) => [id, Math.min(level, R.groups.find(id).mine)]);
      return { levels: Object.fromEntries(levels), newGroups: Math.min(x.newGroups, people.data.me.newGroups) };
    },
  };

  const runsOnServers = (x) => allGroups().some((group) => R.groups.holds('servers', group.id) && groupLevel(x, group) >= RUN);

  // running things on a domain controller is owning the domain
  function askAboutServers(roleName, was, next, go) {
    if (!runsOnServers(next) || runsOnServers(was)) {
      go();
      return;
    }
    R.sure(`Let ${roleName} run things on the servers?`, `People with ${roleName} will be able to run scripts and tools on the computers in Servers as SYSTEM, as far as its permissions go. `
      + 'Anyone who can work on a domain controller can take over the domain.', 'Allow', go);
  }

  // for the list: every group, their names or how many
  function computersOf(role) {
    if (role.id === 'admin') {
      return 'All computers';
    }

    const all = allGroups();
    const seen = all.filter((group) => groupLevel(groups.of(role), group) > 0);
    if (!all.length) {
      return '';
    }
    if (seen.length === all.length) {
      return 'Every group';
    }
    return seen.length > 2 ? `${seen.length} of ${all.length} groups` : listed(seen.map((group) => group.name)) || 'No computers';
  }

  // --- device policies: { policies: { policy id: level }, newPolicies } ---
  const allPolicies = () => R.policies?.list() || [];
  const policyLevel = (x, policy) => x.policies[policy.id] ?? x.newPolicies;

  // a level for each one there is, so what new ones get is only about new ones
  const eachPolicy = (levelOf) => Object.fromEntries(allPolicies().map((policy) => [policy.id, levelOf(policy)]));

  function policyUse(policy) {
    if (!policy.mine) {
      return 'Your own roles cannot see it';
    }
    const names = policy.groups.map((group) => R.groups.name(group)).filter(Boolean);
    return `${count(policy.computers, 'computer')}${policy.groups.length ? ` in ${listed(names)}` : ', no group uses it'}`;
  }

  const policies = {
    attribute: 'plv',
    none: { policies: {}, newPolicies: 0 },
    of: (role) => ({ policies: role.policies, newPolicies: role.newPolicies }),
    body: (x) => x,

    changes(x, was) {
      const changed = allPolicies().filter((policy) => policyLevel(x, policy) !== policyLevel(was, policy));
      return changed.length + (x.newPolicies === was.newPolicies ? 0 : 1);
    },

    view(o) {
      if (o.isAdmin) {
        return everything('policy', 'Every device policy, to view, edit and delete.');
      }

      const button = (id, level, mine) => levelButton({
        attribute: `${o.at}-plv`,
        id,
        level,
        text: R.policies.level(level),
        highest: 3,
        mine,
        why: o.why,
        beyond: 'Above your own roles\' level for it.',
      });
      const rows = allPolicies().map((policy) => levelRow({
        name: policy.name,
        isChanged: o.was && policyLevel(o.x, policy) !== policyLevel(o.was, policy),
        about: policyUse(policy),
        button: button(policy.id, policyLevel(o.x, policy), policy.mine),
      }));
      const newOnes = levelRow({
        look: ' pp-gnew',
        name: 'New policies',
        isChanged: o.was && o.x.newPolicies !== o.was.newPolicies,
        about: 'What a policy made later starts with',
        button: button('new', o.x.newPolicies, people.data.me.newPolicies),
      });
      return `<div class="pp-access">${rows.join('')}${newOnes}</div>${about(POLICIES_ABOUT)}`;
    },

    menu(button, id, x, roleName, done) {
      const policy = id === 'new' ? null : R.policies.find(id);
      const now = policy ? policyLevel(x, policy) : x.newPolicies;
      const names = [0, 1, 2, 3].map(R.policies.level);

      R.actions.open(button, {
        items: levelItems(names, now, policy ? policy.mine : people.data.me.newPolicies),
        pick: (act) => {
          const next = { policies: eachPolicy((p) => policyLevel(x, p)), newPolicies: x.newPolicies };
          if (policy) {
            next.policies[policy.id] = Number(act);
          } else {
            next.newPolicies = Number(act);
          }
          done(next);
        },
      });
    },

    capped(x) {
      return {
        policies: eachPolicy((policy) => Math.min(policyLevel(x, policy), policy.mine)),
        newPolicies: Math.min(x.newPolicies, people.data.me.newPolicies),
      };
    },
  };

  // --- scripts: { categories: { name: level }, every, own: { script id: level } } ---
  const allCategories = () => people.scripts?.categories || [];
  const scriptsWithOwn = () => (people.scripts?.scripts || []).filter((script) => script.own);
  const categoryLevel = (x, name) => x.categories[name] ?? x.every;
  const ownLevel = (x, script) => x.own[script.id] ?? 0;
  const scriptLevelName = (level) => people.scripts.levels[level];

  function categoryAbout(category, own) {
    const withOwn = own.length ? `, ${own.length} with ${own.length === 1 ? 'its' : 'their'} own` : '';
    return `${count(category.scripts, 'script')}${withOwn}`;
  }

  const scripts = {
    attribute: 'slv',
    none: { categories: {}, every: 0, own: {} },
    of: (role) => ({ categories: role.scriptCategories, every: role.scriptDefault, own: role.scriptOwn }),
    body: (x) => ({ scriptCategories: x.categories, scriptDefault: x.every, scriptOwn: x.own }),

    changes(x, was) {
      return allCategories().filter(({ name }) => categoryLevel(x, name) !== categoryLevel(was, name)).length
        + scriptsWithOwn().filter((script) => ownLevel(x, script) !== ownLevel(was, script)).length
        + (x.every === was.every ? 0 : 1);
    },

    // canGiveOwn adds the button for a script of its own, and the cross that puts one back
    view(o) {
      if (o.isAdmin) {
        return everything('code', 'Every script in every category, to view, run, edit and delete.');
      }
      if (!people.scripts) {
        return '<p class="hint">The script categories could not be loaded.</p>';
      }

      const button = (id, level, mine, follows) => levelButton({
        attribute: `${o.at}-slv`,
        id,
        level,
        text: follows ? `Default: ${scriptLevelName(level)}` : scriptLevelName(level),
        highest: 4,
        mine,
        why: o.why,
        beyond: 'Above your own roles\' level for it.',
      });
      const putBack = (script) => `<button type="button" class="icon pp-sback" data-${o.at}-sback="${esc(script.id)}" aria-label="Back to its categories" data-tip="Back to its categories">${svg('x')}</button>`;
      const scriptRow = (script) => levelRow({
        look: ' pp-sown',
        name: script.name,
        isChanged: o.was && ownLevel(o.x, script) !== ownLevel(o.was, script),
        about: `Its own, set apart from ${listed(script.categories)}`,
        extra: o.canGiveOwn ? putBack(script) : '',
        button: button(`s:${script.id}`, ownLevel(o.x, script), script.mine),
      });
      const categoryRow = (category) => {
        const own = scriptsWithOwn().filter((script) => script.categories[0] === category.name);
        const row = levelRow({
          name: category.name,
          isChanged: o.was && categoryLevel(o.x, category.name) !== categoryLevel(o.was, category.name),
          about: categoryAbout(category, own),
          button: button(`c:${category.name}`, categoryLevel(o.x, category.name), category.mine, o.x.categories[category.name] === undefined),
        });
        return row + own.map(scriptRow).join('');
      };
      const everyCategory = levelRow({
        look: ' pp-gnew pp-sdef',
        name: 'Every category',
        isChanged: o.was && o.x.every !== o.was.every,
        about: 'Each category follows it unless set apart',
        button: button('def', o.x.every, people.scripts.mine),
      });
      const canAdd = o.canGiveOwn && people.scripts.scripts.some((script) => !script.own);
      const add = `<div class="pp-saddown"><button type="button" class="small" data-${o.at}-sown aria-haspopup="menu">${svg('plus')}A script of its own…</button></div>`;
      return `<div class="pp-access">${everyCategory}${allCategories().map(categoryRow).join('')}</div>${canAdd ? add : ''}${about(SCRIPTS_ABOUT)}`;
    },

    // id is def, c:category or s:script
    menu(button, id, x, roleName, done) {
      const isEvery = id === 'def';
      const isCategory = id.startsWith('c:');
      const key = id.slice(2);
      const { now, mine } = scriptNow(x, id, key);
      const same = { act: 'same', label: `Default: ${scriptLevelName(x.every)}`, hint: now === undefined ? 'Now' : 'Follows Every category', disabled: now === undefined };

      R.actions.open(button, {
        items: [...(isCategory ? [same] : []), ...levelItems(people.scripts.levels, now, mine)],
        pick: (act) => {
          const next = { categories: { ...x.categories }, every: x.every, own: { ...x.own } };
          if (isEvery) {
            next.every = Number(act);
          } else if (!isCategory) {
            next.own[key] = Number(act);
          } else if (act === 'same') {
            delete next.categories[key];
          } else {
            next.categories[key] = Number(act);
          }
          done(next);
        },
      });
    },

    // scripts are looked up by name too, so a copied role starts with No access to the ones with levels of their own
    capped(x) {
      const cap = (levels, list) => Object.fromEntries(Object.entries(levels)
        .map(([key, level]) => [key, Math.min(level, list.find((item) => item.name === key)?.mine ?? 0)]));
      return {
        categories: cap(x.categories, allCategories()),
        every: Math.min(x.every, people.scripts?.mine ?? 0),
        own: cap(x.own, people.scripts?.scripts || []),
      };
    },
  };

  function scriptNow(x, id, key) {
    if (id === 'def') {
      return { now: x.every, mine: people.scripts.mine };
    }
    if (id.startsWith('c:')) {
      return { now: x.categories[key], mine: allCategories().find((category) => category.name === key).mine };
    }
    const script = scriptsWithOwn().find((s) => s.id === key);
    return { now: ownLevel(x, script), mine: script.mine };
  }

  // one script gets its own levels, or goes back to its categories, for every role at once
  async function setOwnLevels(role, script, isOwn) {
    const categories = listed(script.categories);
    try {
      await R.send(`/api/devices/scripts/${encodeURIComponent(script.id)}/own`, { own: isOwn });
      await people.refresh();
      if (isOwn) {
        const give = script.categories.length > 1 ? 'give' : 'gives';
        R.toast(`${script.name} has its own levels now.`, `Every role starts with what ${categories} ${give} it. Change ${role.name}'s here; the others are on their own roles and on the script.`);
      } else {
        R.toast(`${script.name} follows ${categories} again.`, 'For every role.');
      }
    } catch (error) {
      R.toast('Could not change the script.', error.message, { tone: 'warn' });
    }
  }

  function pickOwnScript(button, role) {
    const free = people.scripts.scripts.filter((script) => !script.own);
    const items = allCategories().flatMap(({ name }) => {
      const inIt = free.filter((script) => script.categories[0] === name).map((script) => ({ act: script.id, label: script.name }));
      return inIt.length ? [{ act: '', label: name, disabled: true }, ...inIt] : [];
    });
    R.actions.open(button, {
      items,
      pick: (id) => setOwnLevels(role, free.find((script) => script.id === id), true),
    });
  }

  function putScriptBack(role, id) {
    const script = people.scripts.scripts.find((s) => s.id === id);
    const give = script.categories.length > 1 ? 'give' : 'gives';
    R.sure(`Put ${script.name} back to its categories?`, `Every role runs it again as ${listed(script.categories)} ${give} it, and its own levels are gone.`, 'Put back', () => {
      setOwnLevels(role, script, false);
    });
  }

  R.roleLevels = { groups, policies, scripts, kinds: { groups, policies, scripts }, allPolicies, computersOf, pickOwnScript, putScriptBack };
})();
