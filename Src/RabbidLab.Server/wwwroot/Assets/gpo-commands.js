// what the Group Policy menus do that needs no window of its own: links, status, inheritance, deleting, restoring and gpupdate
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, panel, sure, toast, oops, count, stamp } = R;
  const policy = R.groupPolicy;
  const { change, changeEach, linksOf, nameOf } = policy;

  const DEFAULT_GPOS = ['{31B2F340-016D-11D2-945F-00C04FB984F9}', '{6AC1786C-016F-11D2-945F-00C04FB984F9}'];
  const MOST_NAMED = 6;
  const NEXT_REFRESH = 'Takes effect at the next Group Policy refresh, within 90 minutes, or run gpupdate now.';

  const pathOf = (gpo, action) => `/api/gpo/${encodeURIComponent(gpo.id)}/${action}`;
  const namesOf = (rows) => rows.map((row) => row.name).join(', ');
  const nameOrCount = (rows, noun) => (rows.length === 1 ? rows[0].name : count(rows.length, noun));

  // the question first. What goes wrong after it is a toast
  function ask(title, lead, button, work) {
    sure(title, lead, button, async () => {
      try {
        await work();
      } catch (error) {
        oops(error);
      }
    });
  }

  // doneWords gets the rows that worked, more is the line under them
  async function changeMany({ rows, changeOne, noun, verb, doneWords, more = '' }) {
    const { done, failed } = await changeEach(rows, changeOne);

    // they closed the login before anything was changed
    if (!done.length && !failed.length) {
      return false;
    }

    if (failed.length) {
      const what = `Could not ${verb} ${failed.length} of ${rows.length} ${noun}s.`;
      await policy.changed(what, failed.map(({ row }) => row.name).join(', '));
    } else {
      await policy.changed(doneWords(done), more);
    }
    return true;
  }

  // --- GPOs ---
  // half is computer or user
  function toggleHalf(gpo, half) {
    const status = { computer: policy.isComputerOn(gpo), user: policy.isUserOn(gpo) };
    const word = status[half] ? 'Disable' : 'Enable';
    status[half] = !status[half];

    ask(`${word} ${half} configuration settings for ${gpo.name}?`, NEXT_REFRESH, 'Change', async () => {
      await change(pathOf(gpo, 'status'), status, panel.body);
      await policy.changed(`GPO status saved for ${gpo.name}.`);
    });
  }

  function deleteGpo(gpo) {
    const { length } = linksOf(gpo.id);
    const links = length ? `It is linked to ${policy.locations(length)}. These links are also deleted.` : 'It is not linked.';

    ask(`Delete ${gpo.name}?`, `${links} A backup is made first, so it can be restored from Backups.`, 'Delete', async () => {
      await change(pathOf(gpo, 'delete'), {}, panel.body);
      panel.close();
      await policy.changed(`${gpo.name} deleted.`, 'A backup was saved under Backups.');
    });
  }

  function deleteMany(ticked) {
    const gpos = ticked.filter((gpo) => !DEFAULT_GPOS.includes(gpo.id));
    if (!gpos.length) {
      const why = 'Windows requires the Default Domain Policy and the Default Domain Controllers Policy.';
      toast('These GPOs cannot be deleted.', why, { tone: 'warn' });
      return;
    }

    const others = gpos.length - MOST_NAMED;
    const names = namesOf(gpos.slice(0, MOST_NAMED)) + (others > 0 ? ` and ${others} more` : '');
    const skipped = gpos.length < ticked.length ? ' The two default GPOs are skipped because Windows requires them.' : '';
    const lead = `${names}. Their links are also deleted. Each GPO is backed up first.${skipped}`;

    ask(`Delete ${count(gpos.length, 'GPO')}?`, lead, 'Delete', async () => {
      const isDone = await changeMany({
        rows: gpos,
        changeOne: (gpo) => change(pathOf(gpo, 'delete')),
        noun: 'GPO',
        verb: 'delete',
        doneWords: (done) => `${count(done.length, 'GPO')} deleted.`,
        more: 'Backups were saved under Backups.',
      });
      if (isDone) {
        policy.clearTicks();
      }
    });
  }

  function backupMany(gpos) {
    return changeMany({
      rows: gpos,
      changeOne: (gpo) => change(pathOf(gpo, 'backup'), { comment: '' }, $('gpo-lib'), 'Backing up GPOs'),
      noun: 'GPO',
      verb: 'back up',
      doneWords: (done) => `${count(done.length, 'GPO')} backed up.`,
    });
  }

  function saveReport(gpo) {
    location.href = pathOf(gpo, 'report');
  }

  function restore(backup) {
    const from = `${stamp(backup.at)}${backup.comment ? ` (${backup.comment})` : ''}`;
    const after = policy.gpoOf(backup.gpo)
      ? 'Links are not changed. The current settings are backed up first.'
      : 'The GPO was deleted. It is restored with its original ID and is not linked.';

    ask(`Restore ${backup.name}?`, `Restores the settings from the backup of ${from}. ${after}`, 'Restore', async () => {
      await change('/api/gpo/restore', { backup: backup.id }, policy.panel.cover());
      await policy.changed(`${backup.name} restored.`, 'Computers apply it at the next Group Policy refresh, within 90 minutes.');
    });
  }

  // --- links and OUs ---
  // more is what changes: enabled, enforced or order
  async function changeLink(link, more, said) {
    await change('/api/gpo/link', { gpo: link.gpo, target: link.place.dn, ...more }, panel.body);
    await policy.changed(said);
  }

  function unlink(link) {
    const name = nameOf(link.gpo);
    const lead = 'The GPO stops applying there at the next Group Policy refresh. The GPO itself is not deleted.';
    const said = `${name} unlinked from ${link.place.name}.`;
    ask(`Unlink ${name} from ${link.place.name}?`, lead, 'Unlink', () => changeLink(link, { remove: true }, said));
  }

  async function setBlocked(places, isBlocked) {
    const units = places.filter((place) => !place.domain);
    if (!units.length) {
      toast('No OU selected.', 'Inheritance can only be blocked on an OU.', { tone: 'warn' });
      return;
    }

    await changeMany({
      rows: units,
      changeOne: (place) => change('/api/gpo/block', { target: place.dn, blocked: isBlocked }, policy.panel.cover()),
      noun: 'OU',
      verb: 'change',
      doneWords: (done) => `Inheritance ${isBlocked ? 'blocked' : 'unblocked'} on ${nameOrCount(done, 'OU')}.`,
    });
  }

  // --- WMI filters ---
  function sayInUse(filters) {
    const [first, ...others] = filters;
    const what = others.length ? 'These filters are in use.' : `${first.name} is in use.`;
    toast(what, 'Remove them from their GPOs first.', { tone: 'warn' });
  }

  function deleteFilters(ticked) {
    const isUsed = (filter) => policy.usedBy(filter).length > 0;
    const used = ticked.filter(isUsed);
    const filters = ticked.filter((filter) => !isUsed(filter));
    if (!filters.length) {
      sayInUse(used);
      return;
    }

    const why = used.length === 1 ? 'is skipped because it is' : 'are skipped because they are';
    const lead = `This cannot be undone.${used.length ? ` ${namesOf(used)} ${why} in use.` : ''}`;

    ask(`Delete ${nameOrCount(filters, 'WMI filter')}?`, lead, 'Delete', async () => {
      const isDone = await changeMany({
        rows: filters,
        changeOne: (filter) => change(
          `/api/gpo/wmi-filters/${encodeURIComponent(filter.id)}/delete`,
          { name: filter.name },
          policy.panel.cover(),
        ),
        noun: 'WMI filter',
        verb: 'delete',
        doneWords: (done) => `${nameOrCount(done, 'WMI filter')} deleted.`,
      });
      if (isDone) {
        policy.clearTicks();
      }
    });
  }

  // --- gpupdate ---
  // in its results, or in a place it's linked to
  function isReached(computer, ids, paths) {
    const results = computer.inventory?.gp;
    if (!computer.approved || computer.server || !results) {
      return false;
    }
    const place = `${(results.som || '').toLowerCase()}/`;
    return (results.gpos || []).some((id) => ids.includes(id)) || paths.some((path) => place.startsWith(path));
  }

  async function runGpupdate(gpos) {
    if (!D.computers().length) {
      await D.reload();
    }

    const ids = gpos.map((gpo) => gpo.id);
    const paths = ids.flatMap(linksOf)
      .filter((link) => link.enabled)
      .map((link) => `${link.place.path.toLowerCase()}/`);
    const computers = D.computers().filter((computer) => isReached(computer, ids, paths));

    if (computers.length) {
      D.run('gpupdate', computers);
    } else {
      const why = 'Computers report Group Policy results once a day (client 1.1.211 or later).';
      toast('No computers in Devices have this GPO applied.', why, { tone: 'warn' });
    }
  }

  policy.commands = {
    toggleHalf,
    deleteGpo,
    deleteMany,
    backupMany,
    saveReport,
    restore,
    changeLink,
    unlink,
    setBlocked,
    deleteFilters,
    runGpupdate,
  };
})();
