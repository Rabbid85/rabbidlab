// Bulk add, in the Add a link window: paste a list, each site is read, then you tick the ones to add
(() => {
  const R = window.RabbidLab;
  const { $, esc, say, count } = R;
  const L = R.links;
  const F = L.form;

  // read is what the site said, how is new, ok, none or dup
  let rows = null;
  let filter = 'all';

  const B = { isOn: false };
  L.bulk = B;

  // --- the pasted list ---
  const withoutScheme = (url) => url.trim().replace(/^[a-z][a-z0-9+.-]*:\/\//i, '').replace(/\/+$/, '').toLowerCase();

  B.addressesIn = (text) => {
    const seen = new Set();
    return text
      .split(/[\r\n,;]+/)
      .map((part) => part.trim().replace(/^["'<]+|["'>]+$/g, '').trim())
      .filter((address) => {
        const key = withoutScheme(address);
        const isNew = Boolean(address) && !seen.has(key);
        seen.add(key);
        return isNew;
      });
  };

  const picked = () => rows.filter((row) => row.isPicked);
  const withResult = (how) => rows.filter((row) => row.how === how);

  B.buttonText = () => {
    const addresses = B.addressesIn($('ln-many').value).length;
    if (rows) {
      return `Add ${count(picked().length, 'link')}`;
    }
    return addresses ? `Check ${count(addresses, 'address', 'addresses')}` : 'Check addresses';
  };

  // --- what they turned out to be ---
  const RESULTS = {
    ok: { word: 'Found', tone: 'ok' },
    none: { word: 'No response', tone: 'warn' },
    dup: { word: 'Already added', tone: 'muted' },
  };

  function filterButtons() {
    const choices = [
      ['all', 'All', rows.length],
      ...Object.entries(RESULTS).map(([how, { word }]) => [how, word, withResult(how).length]),
    ];
    const buttons = choices.filter(([how, , number]) => how === 'all' || number).map(([how, word, number]) => `
      <button type="button" data-show="${how}" aria-pressed="${filter === how}">${word}<small>${number}</small></button>`);
    return `<div class="seg sn-seg ld-chips">${buttons.join('')}</div>`;
  }

  function aboutText({ how, read }) {
    return {
      dup: 'Skipped (duplicate)',
      none: 'Added with the address only',
    }[how] || read.description || '';
  }

  function rowHtml(row) {
    const host = L.typedHost(row.url);
    const name = row.read?.name || host;
    const { word, tone } = RESULTS[row.how];
    return `
      <div class="tr ld-lr">
        <span><input type="checkbox" data-row="${rows.indexOf(row)}"${row.isPicked ? ' checked' : ''} aria-label="Add ${esc(name)}"></span>
        ${L.face({ name, icon: row.read?.icon }, 'lic')}
        <span>
          <b>${esc(name)}</b>
          <small>${esc(aboutText(row))}</small>
        </span>
        <span><code>${esc(L.addressAndHost(row.read?.address, host))}</code></span>
        <span class="ld-how ${tone}">${word}</span>
      </div>`;
  }

  const shownRows = () => (filter === 'all' ? rows : withResult(filter));

  B.draw = () => {
    $('ln-found-head').hidden = !rows;
    $('ln-found').hidden = !rows;
    const addresses = B.addressesIn($('ln-many').value).length;
    $('ln-many-count').textContent = addresses ? count(addresses, 'address', 'addresses') : '';
    if (!rows) {
      return;
    }

    if (!shownRows().length) {
      filter = 'all';
    }
    const shown = shownRows();
    const allPicked = shown.every((row) => row.isPicked);
    $('ln-found').innerHTML = `
      ${filterButtons()}
      <div class="table ld-scroll">
        <div class="tr ld-lr th">
          <span><input type="checkbox" data-all aria-label="Select all"${allPicked ? ' checked' : ''}></span>
          <span></span>
          <span>Link</span>
          <span>Address</span>
          <span>Result</span>
        </div>
        ${shown.map(rowHtml).join('')}
      </div>
      <p class="hint">${picked().length} of ${rows.length} selected. Clear any you do not want to add.</p>`;
    R.paint($('ln-found'));
  };

  B.clear = () => {
    rows = null;
    filter = 'all';
    F.stopReading();
  };

  // --- reading them ---
  const AT_ONCE = 6;

  function showProgress(text, detail, part) {
    L.showProgress(F.window.area(), text, detail, part);
    $('ln-save').disabled = true;
  }

  function resultsText() {
    const [found, silent, added] = ['ok', 'none', 'dup'].map((how) => withResult(how).length);
    return `${found} found · ${silent} no response · ${added} already added`;
  }

  async function readRow(row) {
    try {
      row.read = await R.send('/api/links/look', { url: row.url });
    } catch {
      // added with only its address
    }
    row.how = row.read && !row.read.problem ? 'ok' : 'none';
  }

  async function readAll() {
    const addresses = B.addressesIn($('ln-many').value);
    say('ln-dproblem', '');
    if (!addresses.length) {
      say('ln-dproblem', 'Paste at least one address.');
      return;
    }

    const known = new Set(L.all.map(({ url }) => withoutScheme(url)));
    const isLatest = F.startReading();
    rows = addresses.map((url) => {
      const isKnown = known.has(withoutScheme(url));
      return { url, read: null, how: isKnown ? 'dup' : 'new', isPicked: !isKnown };
    });

    const unread = withResult('new');
    let done = 0;
    const progress = () => showProgress(`Checking ${done} of ${unread.length}`, resultsText(), done / unread.length);
    if (unread.length) {
      progress();
    }
    await L.atOnce(unread, AT_ONCE, async (row) => {
      // window closed or the list changed
      if (!isLatest()) {
        return;
      }
      await readRow(row);
      done += 1;
      if (isLatest()) {
        progress();
      }
    });
    if (!isLatest()) {
      return;
    }
    F.cover('');
    filter = 'all';
    F.window.draw();
  }

  // --- adding them ---
  function addRow({ url, read }, group) {
    return R.send('/api/links', {
      url,
      group,
      // some sites have a whole sentence in there
      name: (read?.name || '').slice(0, 60),
      description: (read?.description || '').slice(0, 200),
      address: read?.address,
      icon: read?.icon,
      iconFrom: read?.iconFrom,
      ...F.whoBody(),
    });
  }

  async function addPicked() {
    const adding = picked();
    say('ln-dproblem', '');
    if (!adding.length) {
      say('ln-dproblem', 'Select at least one link to add.');
      return;
    }

    const group = F.window.group();
    const isLatest = F.startReading();
    const failed = [];
    for (const [index, row] of adding.entries()) {
      if (!isLatest()) {
        break;
      }
      showProgress(`Adding ${index + 1} of ${adding.length}`, '', (index + 1) / adding.length);
      try {
        await addRow(row, group);
        row.isPicked = false;
        row.how = 'dup';
      } catch (err) {
        failed.push({ host: L.typedHost(row.url), problem: err.message });
      }
    }

    L.refresh();
    if (!isLatest()) {
      return;
    }
    F.cover('');
    if (!failed.length) {
      $('link-dialog').close();
      return;
    }
    const added = adding.length - failed.length;
    const what = failed.length === 1 ? failed[0].host : `${failed.length} links`;
    say('ln-dproblem', `${added ? `Added ${added}. ` : ''}Could not add ${what}: ${failed[0].problem}`);
    F.window.draw();
  }

  B.save = () => (rows ? addPicked() : readAll());

  // --- clicks ---
  $('ln-many').addEventListener('input', () => {
    B.clear();
    F.window.draw();
  });

  $('ln-found').addEventListener('click', (e) => {
    const how = e.target.closest('[data-show]')?.dataset.show;
    if (how) {
      filter = filter === how ? 'all' : how;
      B.draw();
    }
  });

  $('ln-found').addEventListener('change', ({ target }) => {
    const changed = target.dataset.row === undefined ? shownRows() : [rows[target.dataset.row]];
    for (const row of changed) {
      row.isPicked = target.checked;
    }
    F.window.draw();
  });
})();
