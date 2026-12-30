// Group Policy's windows: New GPO, linking, renaming, copying, backups and WMI filters. They all use the same one
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, say, toast, count, stamp, options } = R;
  const policy = R.groupPolicy;
  const { change, changeEach, placeOf, filterOf, nameOf } = policy;
  const dialog = $('gpo-dialog');

  const LONGEST_NAME = 200;

  const pathOf = (gpo, action) => `/api/gpo/${encodeURIComponent(gpo.id)}/${action}`;
  const typed = (id) => $(id).value.trim();
  const optionsOf = (rows, selected = '') => options(rows.map((row) => [row.id, row.name]), selected);

  // --- the window ---
  let onGo = null;
  let doing = ''; // what its button says while it works

  function ask({ title, lead, form, button, busy, go }) {
    $('gpo-d-title').textContent = title;
    $('gpo-d-lead').textContent = lead;
    $('gpo-d-form').innerHTML = form;
    $('gpo-d-go').textContent = button;
    say('gpo-d-problem', '');
    onGo = go;
    doing = busy;
    dialog.showModal();
    $('gpo-d-form').querySelector('input:not([type=checkbox]), select').focus();
  }

  async function submit() {
    R.doing($('gpo-d-go'), doing);
    try {
      await onGo();
      dialog.close();
    } catch (error) {
      if (!error.cancelled) {
        say('gpo-d-problem', error.message);
      }
    } finally {
      R.doing($('gpo-d-go'));
    }
  }

  $('gpo-d-cancel').addEventListener('click', () => dialog.close());
  $('gpo-d-go').addEventListener('click', submit);
  $('gpo-d-form').addEventListener('keydown', ({ key, target }) => {
    if (key === 'Enter' && target.matches('input')) {
      $('gpo-d-go').click();
    }
  });

  // --- fields ---
  function textField(id, label, { value = '', placeholder = '', longest = '', isSentence = false } = {}) {
    const limit = longest ? ` maxlength="${longest}"` : '';
    const check = isSentence ? '' : ' spellcheck="false"';
    return `
      <label for="${id}">${label}</label>
      <input id="${id}" value="${esc(value)}" placeholder="${esc(placeholder)}" autocomplete="off"${limit}${check}>`;
  }

  const nameField = (value, placeholder = '') => textField('gpo-f-name', 'Name', { value, placeholder, longest: LONGEST_NAME });
  const commentField = (placeholder) => textField('gpo-f-comment', 'Comment', {
    placeholder,
    longest: LONGEST_NAME,
    isSentence: true,
  });

  function selectField(id, label, optionsHtml) {
    return `
      <label for="${id}">${label}</label>
      <select id="${id}">${optionsHtml}</select>`;
  }

  // under the domain: Sales / Laptops
  function placeLabel(place) {
    if (place.domain) {
      return place.name;
    }
    return place.path.slice(policy.data.domain.length + 1).split('/').join(' / ');
  }

  function placeField(selected, blank = []) {
    const places = policy.data.places.map((place) => [place.dn, placeLabel(place)]);
    return `
      <label for="gpo-f-ou">Link to</label>
      <div class="ou-row">
        <select id="gpo-f-ou">${options([...blank, ...places], selected)}</select>
        <button type="button" data-browse-ou="gpo-f-ou">${svg('folder')}Browse…</button>
      </div>`;
  }

  // --- GPOs ---
  function newGpo() {
    const { gpmc, gpos } = policy.data;
    const about = 'Create an empty GPO or copy an existing one. Edit its settings in the Group Policy Management Editor (gpmc.msc).';

    async function create() {
      const name = typed('gpo-f-name');
      if (!name) {
        throw new Error('Enter a name for the GPO.');
      }
      const link = $('gpo-f-ou')?.value || '';
      const made = await change('/api/gpo', { name, from: $('gpo-f-from').value, link }, dialog);
      const where = link ? `Linked to ${placeOf(link).path}.` : 'Not linked.';
      await policy.changed(`GPO ${name} created.`, made.warning || where);
      policy.openGpo(made.id);
    }

    ask({
      title: 'New GPO',
      lead: gpmc ? about : 'Requires Group Policy Management on this server.',
      form: nameField('', 'C-Screen lock')
        + selectField('gpo-f-from', 'Source GPO', `<option value="">None (empty GPO)</option>${optionsOf(gpos)}`)
        + (has('gpo.link') ? placeField('', [['', 'Do not link']]) : ''),
      button: 'Create',
      busy: 'Creating',
      go: create,
    });
  }

  function rename(gpo) {
    ask({
      title: 'Rename GPO',
      lead: 'The new name also appears in Group Policy Management. Links and settings are not changed.',
      form: nameField(gpo.name),
      button: 'Rename',
      busy: 'Renaming',
      go: async () => {
        const name = typed('gpo-f-name');
        await change(pathOf(gpo, 'rename'), { name }, dialog);
        await policy.changed(`GPO renamed to ${name}.`);
      },
    });
  }

  function copy(gpo) {
    ask({
      title: 'Copy GPO',
      lead: `Creates a new, unlinked GPO with the settings of ${gpo.name}. It gets the default permissions for a new GPO.`,
      form: nameField(`Copy of ${gpo.name}`),
      button: 'Copy',
      busy: 'Copying',
      go: async () => {
        const name = typed('gpo-f-name');
        const made = await change('/api/gpo', { name, from: gpo.id }, dialog);
        await policy.changed(`GPO copied as ${name}.`, made.warning || '');
      },
    });
  }

  // --- backups ---
  function backup(gpo) {
    ask({
      title: 'Back up GPO',
      lead: `Backs up the settings and permissions of ${gpo.name} to this server. The backup appears under Backups.`,
      form: commentField('Before the firewall change'),
      button: 'Back up',
      busy: 'Backing up',
      go: async () => {
        await change(pathOf(gpo, 'backup'), { comment: typed('gpo-f-comment') }, dialog);
        await policy.changed(`${gpo.name} backed up.`, 'View it under Backups.');
      },
    });
  }

  function backupAll() {
    ask({
      title: 'Back up all GPOs',
      lead: `Backs up all GPOs in ${policy.data.domain} to this server. The backups appear under Backups.`,
      form: commentField('Before the upgrade'),
      button: 'Back up',
      busy: 'Backing up',
      go: async () => {
        const { done, failed } = await change('/api/gpo/backup-all', { comment: typed('gpo-f-comment') }, dialog);
        const said = failed.length
          ? `${done} GPOs backed up. Could not back up ${failed.length}.`
          : `${count(done, 'GPO')} backed up.`;
        await policy.changed(said, failed.join(', '));
      },
    });
  }

  function restore(gpo) {
    const backups = policy.data.backups.filter((one) => one.gpo === gpo.id);
    if (!backups.length) {
      toast(`No backups of ${gpo.name}.`, 'Back up the GPO first.', { tone: 'warn' });
      return;
    }

    const choices = backups.map(({ id, at, comment }) => [id, `${stamp(at)}${comment ? ` · ${comment}` : ''}`]);
    ask({
      title: `Restore ${gpo.name}`,
      lead: 'Restores the settings from the selected backup. Links are not changed. The current settings are backed up first.',
      form: selectField('gpo-f-backup', 'Backup', options(choices)),
      button: 'Restore',
      busy: 'Restoring',
      go: async () => {
        await change('/api/gpo/restore', { backup: $('gpo-f-backup').value }, dialog);
        await policy.changed(`${gpo.name} restored.`, 'Computers apply it at the next Group Policy refresh, within 90 minutes.');
      },
    });
  }

  // --- links ---
  // gpos, or places, or the one place it starts on. What isn't given is asked for
  function linkTitle({ gpos, places, place }) {
    if (gpos) {
      return `Link ${gpos.length === 1 ? gpos[0].name : count(gpos.length, 'GPO')}`;
    }
    if (places?.length > 1) {
      return `Link a GPO to ${count(places.length, 'location')}`;
    }
    return `Link a GPO to ${(places?.[0] || place)?.name || 'an OU'}`;
  }

  function linkForm({ gpos, places, place }) {
    const firstUnit = policy.data.places.find((one) => !one.domain);
    return (gpos ? '' : selectField('gpo-f-gpo', 'GPO', optionsOf(policy.data.gpos)))
      + (places ? '' : placeField((place || firstUnit)?.dn))
      + `
        <span></span>
        <label class="check">
          <input type="checkbox" id="gpo-f-enf">
          Enforced (applies even where inheritance is blocked, and takes precedence over GPOs linked lower down)
        </label>`;
  }

  function missingLinks(ids, places) {
    return ids.flatMap((gpo) => places
      .filter((place) => !place.links.some((link) => link.gpo === gpo))
      .map((place) => ({ gpo, place })));
  }

  // "Screen lock linked to Sales.", with how many when it's more
  function linkedWords(links) {
    const gpos = [...new Set(links.map(({ gpo }) => gpo))];
    const places = [...new Set(links.map(({ place }) => place))];
    const what = gpos.length === 1 ? nameOf(gpos[0]) : count(gpos.length, 'GPO');
    const where = places.length === 1 ? places[0].name : count(places.length, 'location');
    return `${what} linked to ${where}.`;
  }

  async function createLinks(ids, places) {
    const missing = missingLinks(ids, places);
    if (!missing.length) {
      const isOne = ids.length === 1 && places.length === 1;
      throw new Error(isOne ? 'The GPO is already linked there.' : 'The GPOs are already linked there.');
    }

    const enforced = $('gpo-f-enf').checked;
    const { done, failed, isCancelled } = await changeEach(missing, ({ gpo, place }) => {
      return change('/api/gpo/link', { gpo, target: place.dn, add: true, enforced }, dialog);
    });
    const problems = failed.map(({ row, problem }) => `${nameOf(row.gpo)}: ${problem}`);

    if (!done.length && problems.length) {
      throw new Error(problems[0]);
    }
    if (isCancelled) {
      // the window stays, Link again does the rest
      if (done.length) {
        await policy.load();
      }
      throw Object.assign(new Error('Cancelled.'), { cancelled: true });
    }
    if (problems.length) {
      await policy.changed(`Could not create ${problems.length} of ${missing.length} links.`, problems.join('; '));
    } else {
      await policy.changed(linkedWords(done));
    }
  }

  function link(chosen) {
    ask({
      title: linkTitle(chosen),
      lead: 'The GPO applies to users and computers in this location and its child OUs at the next Group Policy refresh. '
        + 'New links are added last, so existing links there take precedence.',
      form: linkForm(chosen),
      button: 'Link',
      busy: 'Linking',
      go: () => createLinks(
        chosen.gpos ? chosen.gpos.map((gpo) => gpo.id) : [$('gpo-f-gpo').value],
        (chosen.places || [{ dn: $('gpo-f-ou').value }]).map((place) => placeOf(place.dn)),
      ),
    });
  }

  // --- WMI filters ---
  function chooseFilter(gpo) {
    ask({
      title: 'WMI filter',
      lead: `${gpo.name} applies only where the filter query returns results.`,
      form: selectField('gpo-f-wmi', 'Filter', `<option value="">None</option>${optionsOf(policy.data.filters, gpo.wmi)}`),
      button: 'Save',
      busy: 'Saving',
      go: async () => {
        const id = $('gpo-f-wmi').value;
        await change(pathOf(gpo, 'wmi'), { filter: id }, dialog);
        const said = id
          ? `${gpo.name} now uses the ${filterOf(id).name} WMI filter.`
          : `WMI filter removed from ${gpo.name}.`;
        await policy.changed(said);
      },
    });
  }

  function editFilter(filter = null) {
    const query = 'SELECT * FROM Win32_OperatingSystem WHERE Version LIKE \'10.0.2%\' AND ProductType = 1';
    ask({
      title: filter ? `Edit ${filter.name}` : 'New WMI filter',
      lead: 'A GPO that uses this filter applies only on computers where the query returns results. '
        + 'Test the query first under Devices > WMI query.',
      form: nameField(filter?.name, 'Windows 11 only')
        + textField('gpo-f-desc', 'Description', { value: filter?.description || '', longest: 400, isSentence: true })
        + textField('gpo-f-space', 'Namespace', { value: filter?.space || 'root\\CIMv2' })
        + `
          <label for="gpo-f-query">Query</label>
          <textarea id="gpo-f-query" rows="4" spellcheck="false" placeholder="${esc(query)}">${esc(filter?.query)}</textarea>`,
      button: filter ? 'Save' : 'Create',
      busy: filter ? 'Saving' : 'Creating',
      go: async () => {
        const name = typed('gpo-f-name');
        const body = {
          id: filter?.id || '',
          name,
          description: typed('gpo-f-desc'),
          space: typed('gpo-f-space'),
          query: typed('gpo-f-query'),
        };
        await change('/api/gpo/wmi-filters', body, dialog);
        await policy.changed(filter ? `${name} saved.` : `${name} created.`);
      },
    });
  }

  policy.windows = { newGpo, rename, copy, backup, backupAll, restore, link, chooseFilter, editFilter };
})();
