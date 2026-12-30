// the Actions menus on the Group Policy page: for the ticked rows, for the row in the side panel and for one link
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has } = R;
  const policy = R.groupPolicy;
  const { commands, windows } = policy;
  const menu = $('gpo-menu');

  const EDGE = 8; // from the window's sides
  const GAP = 6; // under the button
  const WIDE = 500; // two columns

  const runs = new Map(); // what each line in the open menu does

  // hint is quiet text at the right
  function item(act, icon, label, run, { hint = '', isDanger = false } = {}) {
    runs.set(act, run);
    return `
      <button type="button" role="menuitem" class="am-link${isDanger ? ' out' : ''}" data-gpo-act="${act}">
        ${svg(icon)}<span>${esc(label)}</span>${hint ? `<small>${esc(hint)}</small>` : ''}
      </button>`;
  }

  const danger = (act, icon, label, run, hint = '') => item(act, icon, label, run, { hint, isDanger: true });

  function group(name, items) {
    const html = items.filter(Boolean).join('');
    return html ? `<div class="am-group"><p class="am-head">${name}</p>${html}</div>` : '';
  }

  function column(parts) {
    const html = parts.filter(Boolean).join('');
    return html ? `<div class="am-links">${html}</div>` : '';
  }

  // under the button, or over it when there's more room there
  function show(button, width, html) {
    menu.innerHTML = html;
    const box = button.getBoundingClientRect();
    const left = Math.max(EDGE, Math.min(box.left, innerWidth - width - EDGE));
    menu.style.cssText = `position:fixed;inset:auto;width:${width}px;margin:0;left:${left}px;top:${box.bottom + GAP}px`;
    menu.showPopover();

    const height = menu.offsetHeight;
    const isTooLow = box.bottom + GAP + height > innerHeight - EDGE;
    if (isTooLow && box.top > innerHeight - box.bottom) {
      menu.style.top = `${Math.max(EDGE, box.top - GAP - height)}px`;
    }
  }

  menu.addEventListener('click', async ({ target }) => {
    const line = target.closest('[data-gpo-act]');
    if (!line) {
      return;
    }
    menu.hidePopover();
    try {
      await runs.get(line.dataset.gpoAct)();
    } catch (error) {
      R.oops(error);
    }
  });

  // --- the ticked rows ---
  function selection(rows) {
    return group('Selection', [
      item('export', 'csv', 'Export selected', () => policy.exportRows(rows)),
      item('clear', 'x', 'Clear selection', policy.clearTicks),
    ]);
  }

  function tickedGpos(gpos) {
    const { gpmc } = policy.data;
    const hint = String(gpos.length);
    const items = [
      has('gpo.link') && item('link-many', 'link', 'Link to an OU…', () => windows.link({ gpos })),
      has('gpo.change') && gpmc && item('backup-many', 'history', 'Back up', () => commands.backupMany(gpos), { hint }),
      has('seats.actions')
        && item('gpupdate-many', 'refresh', 'Run gpupdate on affected computers…', () => commands.runGpupdate(gpos)),
    ];
    return column([group('GPOs', items), selection(gpos)])
      + column([has('gpo.delete') && gpmc && danger('delete-many', 'trash', 'Delete GPOs…', () => commands.deleteMany(gpos), hint)]);
  }

  function tickedPlaces(places) {
    const items = [
      item('link-here-many', 'link', 'Link an existing GPO…', () => windows.link({ places })),
      item('block-many', 'lock', 'Block inheritance', () => commands.setBlocked(places, true)),
      item('inherit-many', 'unlock', 'Unblock inheritance', () => commands.setBlocked(places, false)),
    ];
    return column([group('Locations', items), selection(places)]);
  }

  function tickedFilters(filters) {
    const remove = () => commands.deleteFilters(filters);
    return column([selection(filters)])
      + column([danger('delete-filters', 'trash', 'Delete filters…', remove, String(filters.length))]);
  }

  const TICKED = {
    gpos: tickedGpos,
    linked: tickedPlaces,
    wmi: tickedFilters,
    backups: (backups) => column([selection(backups)]),
  };

  // --- the row in the side panel ---
  function gpoHtml(gpo) {
    const { gpmc } = policy.data;
    const canChange = has('gpo.change');
    const needsGpmc = canChange && gpmc;
    const toggleWord = (isOn) => (isOn ? 'Disable' : 'Enable');
    const computerWords = `${toggleWord(policy.isComputerOn(gpo))} computer configuration settings…`;
    const userWords = `${toggleWord(policy.isUserOn(gpo))} user configuration settings…`;

    const left = column([
      group('Links', [
        has('gpo.link') && item('link', 'link', 'Link to an OU…', () => windows.link({ gpos: [gpo] })),
      ]),
      group('Settings', canChange ? [
        item('comp', 'monitor', computerWords, () => commands.toggleHalf(gpo, 'computer')),
        item('user', 'user', userWords, () => commands.toggleHalf(gpo, 'user')),
        item('wmi', 'filter', 'WMI filter…', () => windows.chooseFilter(gpo)),
      ] : []),
    ]);
    const right = column([
      group('GPO', [
        canChange && item('rename', 'edit', 'Rename…', () => windows.rename(gpo)),
        needsGpmc && item('copy', 'copy', 'Copy…', () => windows.copy(gpo)),
        needsGpmc && item('backup', 'history', 'Back up…', () => windows.backup(gpo)),
        needsGpmc && item('restore', 'refresh', 'Restore from backup…', () => windows.restore(gpo)),
      ]),
      group('Report', [
        gpmc && item('report', 'download', 'Save settings report', () => commands.saveReport(gpo)),
        has('seats.actions') && item('gpupdate', 'refresh', 'Run gpupdate…', () => commands.runGpupdate([gpo])),
      ]),
    ]);
    const remove = has('gpo.delete') && gpmc && danger('delete', 'trash', 'Delete GPO…', () => commands.deleteGpo(gpo));

    return {
      width: left && right ? WIDE : 260,
      html: (left || right ? `<div class="am-cols">${left}${right}</div>` : '') + column([remove]),
    };
  }

  function placeHtml(place) {
    const block = () => commands.setBlocked([place], !place.blocked);
    return {
      width: 250,
      html: column([
        item('link-here', 'link', 'Link an existing GPO…', () => windows.link({ place })),
        !place.domain && item('block', place.blocked ? 'unlock' : 'lock', `${place.blocked ? 'Unblock' : 'Block'} inheritance`, block),
      ]),
    };
  }

  function filterHtml(filter) {
    return {
      width: 220,
      html: column([item('edit-filter', 'edit', 'Edit…', () => windows.editFilter(filter))])
        + column([danger('delete-filter', 'trash', 'Delete…', () => commands.deleteFilters([filter]))]),
    };
  }

  function backupHtml(backup) {
    return { width: 220, html: column([item('restore-this', 'refresh', 'Restore…', () => commands.restore(backup))]) };
  }

  const ROW = { gpos: gpoHtml, linked: placeHtml, wmi: filterHtml, backups: backupHtml };

  // --- one link ---
  function linkHtml(link) {
    const { order, enabled, enforced, place } = link;
    const change = (more, said) => () => commands.changeLink(link, more, said);
    const move = (act, icon, label, to) => {
      return item(act, icon, label, change({ order: to }, `Link order changed to ${to}.`), { hint: `to ${to}` });
    };
    const enable = change({ enabled: !enabled }, `Link ${enabled ? 'disabled' : 'enabled'}.`);
    const enforce = change({ enforced: !enforced }, enforced ? 'Link no longer enforced.' : 'Link enforced.');

    return column([
      item('link-on', enabled ? 'power' : 'check', `${enabled ? 'Disable' : 'Enable'} link`, enable),
      item('link-enforce', 'lock', enforced ? 'Remove enforcement' : 'Enforce', enforce),
      order > 1 && move('link-up', 'chevron-up', 'Move up', order - 1),
      order < place.links.length && move('link-down', 'chevron-down', 'Move down', order + 1),
    ]) + column([danger('unlink', 'x', 'Remove link…', () => commands.unlink(link))]);
  }

  policy.menu = {
    openTicked(button, rows) {
      runs.clear();
      show(button, 270, TICKED[policy.list](rows));
    },
    openRow(button, kind, row) {
      runs.clear();
      const { width, html } = ROW[kind](row);
      show(button, width, html);
    },
    openLink(button, link) {
      runs.clear();
      show(button, 250, linkHtml(link));
    },
  };
})();
