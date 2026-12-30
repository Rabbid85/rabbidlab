// security filtering: adding and removing the groups, users and computers a GPO applies to
(() => {
  const R = window.RabbidLab;
  const { svg, get, panel, sure, toast, oops, sameText } = R;
  const policy = R.groupPolicy;

  const MOST_SHOWN = 30;
  const KINDS = { user: 'User', group: 'Group', computer: 'Computer' };
  const ICONS = { user: 'user', group: 'users', computer: 'laptop' };

  async function setApply(gpo, trustee, apply) {
    try {
      await policy.change(`/api/gpo/${encodeURIComponent(gpo.id)}/apply`, { trustee, apply }, panel.body);
    } catch (error) {
      oops(error);
      return;
    }
    const what = apply ? 'added to' : 'removed from';
    const when = 'Takes effect at the next Group Policy refresh, within 90 minutes, or run gpupdate now.';
    toast(`${trustee} ${what} security filtering.`, when);
    policy.forgetSettings(gpo.id);
    policy.panel.draw();
  }

  function askRemove(gpo, trustee) {
    const lead = `${trustee} keeps Read permission, but ${gpo.name} stops applying to it at the next Group Policy refresh.`;
    sure(`Remove ${trustee} from security filtering?`, lead, 'Remove', () => setApply(gpo, trustee, false));
  }

  // CONTOSO, from the names that are on it already
  function domainPrefix(gpo) {
    const names = (policy.settingsOf(gpo.id).data?.who || []).map((trustee) => trustee.name);
    const own = names.find((name) => name.includes('\\') && !/^(NT AUTHORITY|BUILTIN)\\/i.test(name));
    return own ? own.slice(0, own.indexOf('\\') + 1) : '';
  }

  async function findInDirectory(text, prefix) {
    const name = text.slice(text.indexOf('\\') + 1);
    try {
      const found = await get(`/api/ad/find?q=${encodeURIComponent(name)}`);
      return found
        .filter((object) => object.username && object.kind in KINDS)
        .map((object) => {
          const trustee = prefix + object.username;
          return { trustee, shown: object.name, kind: object.kind, detail: `${trustee} · ${KINDS[object.kind]}` };
        });
    } catch {
      return []; // a typed name still works
    }
  }

  async function find(text) {
    const gpo = policy.panel.gpo();
    if (!gpo) {
      return [];
    }
    const found = await findInDirectory(text, domainPrefix(gpo));
    if (text.includes('\\') && !found.some(({ trustee }) => sameText(trustee, text))) {
      found.push({ trustee: text, shown: text, kind: 'group', detail: 'Add by name' });
    }
    return found.slice(0, MOST_SHOWN);
  }

  R.dropdown(panel.body, {
    none: 'No matches. Enter DOMAIN\\name to add by name.',
    find,
    draw: ({ kind, shown, detail }, index) => {
      const picture = `<span class="pic small">${svg(ICONS[kind])}</span>`;
      return R.option(` data-pick="${index}"`, picture, shown, detail);
    },
    pick: ({ trustee }) => {
      const gpo = policy.panel.gpo();
      if (gpo) {
        setApply(gpo, trustee, true);
      }
    },
  });

  policy.trustees = { askRemove };
})();
