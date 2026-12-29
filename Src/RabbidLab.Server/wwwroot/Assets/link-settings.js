// Settings, Links: how often they're checked. Also Refresh icons, and importing a file
(() => {
  const R = window.RabbidLab;
  const { $, say, has, count, toast } = R;
  const L = R.links;

  const settings = $('lc-form');
  const EVERY = [[15, '15 seconds'], [30, '30 seconds'], [60, '1 minute'], [300, '5 minutes']];
  const DOWN_AFTER = [[0, 'Immediately'], [15, '15 seconds'], [30, '30 seconds'], [60, '1 minute'], [300, '5 minutes']];

  // --- the checks ---
  function choiceButtons(choices, selected, isOff) {
    return choices.map(([value, label]) => `
      <button type="button" data-value="${value}" aria-pressed="${value === selected}"${isOff ? ' disabled' : ''}>
        ${label}
      </button>`).join('');
  }

  function drawChecks(isReading = false) {
    const { every, downAfter, describe } = L.checks;
    $('lc-every').innerHTML = choiceButtons(EVERY, every, isReading);
    $('lc-after').innerHTML = choiceButtons(DOWN_AFTER, downAfter, isReading);
    $('lc-known').disabled = isReading;
    $('lc-known').checked = describe !== false;
    $('lc-note').textContent = downAfter
      ? `A link that does not respond turns amber and is retried every few seconds. It is marked down (red) after ${L.duration(downAfter)} without a response, so a single slow response does not count as down.`
      : 'A link is marked down (red) the first time it does not respond, even for a single slow response.';
  }

  async function saveChecks(change) {
    try {
      L.take(await R.send('/api/links/checks', change));
      say('lc-checks-problem', '');
    } catch (err) {
      say('lc-checks-problem', err.message);
    }
    drawChecks();
    L.checkStates();
  }

  function saveOnClick(id, key) {
    $(id).addEventListener('click', (e) => {
      const button = e.target.closest('[data-value]');
      if (button) {
        saveChecks({ [key]: Number(button.dataset.value) });
      }
    });
  }
  saveOnClick('lc-every', 'every');
  saveOnClick('lc-after', 'downAfter');

  $('lc-known').addEventListener('change', async (e) => {
    // turning it on fills in the ones already here, that takes a while
    if (e.target.checked) {
      R.busy(settings, 'Adding link descriptions…');
    }
    await saveChecks({ describe: e.target.checked });
    R.busy(settings, '');
  });

  document.addEventListener('rabbidlab:show', async ({ detail: [page, tab] }) => {
    if (page !== 'settings' || tab !== 'links' || !has('links.edit')) {
      return;
    }
    say('lc-checks-problem', '');
    drawChecks(true);
    try {
      L.take(await R.get('/api/links'));
      drawChecks();
    } catch (err) {
      say('lc-checks-problem', err.message);
    }
  });

  // --- Refresh icons ---
  const AT_ONCE = 4;
  L.isRefreshing = false;

  const listArea = $('ln-list');
  const cardOf = (id) => listArea.querySelector(`:is(.ltile, .lv-card)[data-id="${CSS.escape(id)}"]`);

  function coverCard(id, text) {
    const card = cardOf(id);
    if (card) {
      R.busy(card, text);
    }
  }

  function redrawCard(link, isChanged) {
    const card = cardOf(link.id);
    if (!card) {
      return;
    }
    card.outerHTML = L.cardHtml(link);
    const fresh = cardOf(link.id);
    L.paint(fresh);
    fresh.classList.toggle('lfresh', isChanged);
  }

  // top to bottom, as the page shows them
  function inPageOrder(links) {
    const place = ({ group }) => (group ? L.groups.indexOf(group) : L.groups.length);
    return links.toSorted((a, b) => place(a) - place(b));
  }

  async function refreshOne({ id }, results) {
    coverCard(id, 'Refreshing');
    let answer = null;
    try {
      answer = await R.send(`/api/links/${encodeURIComponent(id)}/refresh`, {});
    } catch {
      // deleted, or the server is gone
      results.silent += 1;
      coverCard(id, '');
      return;
    }

    for (const part of answer.changed) {
      results.changed[part] += 1;
    }
    if (answer.changed.length) {
      results.links += 1;
    } else if (answer.problem) {
      results.silent += 1;
    }

    const index = L.all.findIndex((link) => link.id === id);
    if (index >= 0) {
      L.all[index] = answer.link;
      redrawCard(answer.link, answer.changed.length > 0);
    }
  }

  function showResults({ changed, links, silent }, total) {
    const parts = [
      changed.icon && count(changed.icon, 'icon'),
      changed.description && count(changed.description, 'description'),
      changed.IP && count(changed.IP, 'IP'),
    ].filter(Boolean);
    const texts = [
      !links && 'No changes found.',
      silent && `${count(silent, 'link')} did not respond.`,
    ].filter(Boolean);
    const title = links ? `Updated ${R.listed(parts)} on ${count(links, 'link')}.` : `Refreshed ${count(total, 'link')}.`;
    toast(title, texts.join(' '), {
      tone: silent ? 'warn' : '',
      action: links || silent ? { label: 'Details', href: '#settings/activity/lab' } : null,
    });
  }

  async function refreshAll(showProgress) {
    const links = inPageOrder(L.all.filter(L.isChecked));
    const total = links.length;
    if (L.isRefreshing) {
      return;
    }
    if (!total) {
      toast('No links with a web address to refresh.');
      return;
    }

    const results = { changed: { icon: 0, description: 0, IP: 0 }, links: 0, silent: 0 };
    const reading = new Set();
    let done = 0;

    L.isRefreshing = true;
    $('ln-refresh').disabled = true;
    showProgress({ done, total, name: '', updated: 0, slow: [] });
    await L.atOnce(links, AT_ONCE, async (link, left) => {
      reading.add(link.name);
      await refreshOne(link, results);
      reading.delete(link.name);
      done += 1;
      showProgress({ done, total, name: link.name, updated: results.links, slow: left ? [] : [...reading] });
    });
    L.isRefreshing = false;
    $('ln-refresh').disabled = false;
    showResults(results, total);
  }

  $('lc-refresh').addEventListener('click', async () => {
    await refreshAll(({ done, total, name, updated, slow }) => {
      const waitingFor = slow.length ? ` Waiting for ${slow.join(', ')}` : '';
      const detail = name ? `${name} · ${count(updated, 'link')} updated${waitingFor}` : '';
      L.showProgress(settings, `Refreshing ${done} of ${total}`, detail, done / total);
    });
    R.busy(settings, '');
  });

  $('ln-refresh').addEventListener('click', async () => {
    await refreshAll(({ done, total, slow }) => {
      const waitingFor = slow.length ? `Waiting for ${slow.join(', ')}` : '';
      toast(`Refreshing ${done} of ${total}…`, waitingFor, { stay: true });
    });
    L.draw();
  });

  // --- importing ---
  async function readFile(file) {
    try {
      return JSON.parse(await file.text());
    } catch {
      throw new Error('The file is not a Rabbid Lab Links export.');
    }
  }

  function importToast({ links, groups, skipped, refused, checks }) {
    const title = links || groups
      ? `Imported ${count(links, 'link')} and ${count(groups, 'group')}.`
      : 'The file has no new links or groups.';
    const texts = [
      skipped && `Skipped ${count(skipped, 'link')} that already exist.`,
      refused && `Could not read ${count(refused, 'link')} from the file.`,
      checks && 'Check settings were imported from the file.',
    ];
    toast(title, texts.filter(Boolean).join(' '));
  }

  $('ln-import').addEventListener('click', () => $('ln-import-file').click());
  $('ln-import-file').addEventListener('change', async (e) => {
    const [file] = e.target.files;
    if (!file) {
      return;
    }

    const area = listArea.hidden ? $('ln-card') : listArea;
    R.busy(area, `Importing ${file.name}…`);
    try {
      const done = await R.send('/api/links/import', await readFile(file));
      L.take(done.now);
      importToast(done);
    } catch (err) {
      toast('Could not import the file.', err.message, { tone: 'red' });
    }
    // or picking the same file again does nothing
    e.target.value = '';
    R.busy(area, '');
    L.draw();
    L.checkStates();
  });

  $('ln-gear-menu').addEventListener('click', (e) => {
    if (e.target.closest('.am-link')) {
      $('ln-gear-menu').hidePopover();
    }
  });
})();
