// the Sync side panel: a DC, Microsoft 365, a copy we made, or a change
(() => {
  const R = window.RabbidLab;
  const { esc, svg, head, none, panel, qa, section } = R;
  const { sync } = R;
  const { at, eventWord, iconOf, isThere, kindWord, m365Label, stateCell } = sync.parts;

  const MOST_EVENTS = 8;
  const DC_PLACES = {
    origin: 'Originating DC',
    ok: 'Replicated',
    pending: 'Pending',
    unknown: 'Unreachable',
  };
  const M365_PLACES = {
    ok: 'Exported',
    pending: 'Not exported yet',
    notyet: 'Not on every DC at sync time',
    na: 'Not synced to Microsoft 365',
  };
  const M365_ICONS = { ok: 'check', na: 'minus' };

  let openKey = '';

  const canRun = () => sync.canSync() && !sync.data.running;
  const canRunDcs = () => canRun() && sync.data.windows;
  const strip = (pairs) => R.strip(pairs.map(([label, text]) => [label, esc(text)]));
  const runBar = (what, label) => `<div class="dw-bar">${qa(`data-sy-run="${what}"`, 'refresh', label)}</div>`;
  const listHtml = (rows) => `<div class="dw-list">${rows.join('')}</div>`;

  function rowHtml(icon, name, note, state = '') {
    return `
      <div class="mrow">
        <span class="pic small">${svg(icon)}</span>
        <div class="two"><b>${esc(name)}</b><small>${esc(note)}</small></div>
        ${state}
      </div>`;
  }

  function missingRow(change, place) {
    const state = change.places[place];
    const cell = state === 'notyet'
      ? stateCell(state, 'alert', 'Not replicated at sync time')
      : stateCell(state, 'history', 'Pending');
    return rowHtml(iconOf(change.kind), change.name, `${change.what} on ${change.on || 'an unknown DC'} at ${at(change.at)}`, cell);
  }

  function eventsHtml(title, events, wordOf) {
    if (!events.length) {
      return '';
    }
    const rows = events.slice(0, MOST_EVENTS).map((event) => {
      const note = `${event.what}, ${wordOf(event)} ${at(event.at)}`;
      return rowHtml(iconOf(event.kind), event.name, note);
    });
    return section(title, listHtml(rows));
  }

  function errorHtml(error, advice) {
    if (!error) {
      return '';
    }
    return section('Error', `
      <div class="sy-err">
        <b>${esc(error)}</b>
        ${advice ? `<p>${esc(advice)}</p>` : ''}
      </div>`);
  }

  // "Title: Manager" reads as a label and its value
  function detailHtml(detail) {
    const colon = detail.indexOf(': ');
    const label = colon > 0 ? detail.slice(0, colon) : detail;
    const value = colon > 0 ? detail.slice(colon + 2) : '';
    return `<li><b>${esc(label)}</b><span>${esc(value)}</span></li>`;
  }

  function whatChanged({ details, what }) {
    const body = details?.length ? `<ul class="does">${details.map(detailHtml).join('')}</ul>` : none(what);
    return section('What changed', body);
  }

  // --- one panel each ---
  function dcHtml(dc) {
    const { changes, feed } = sync.data;
    const missing = changes.filter((change) => change.places[dc.name] === 'pending');
    const copied = feed.filter((event) => event.to === dc.name && event.s === 'ok');
    const pending = missing.length
      ? listHtml(missing.map((change) => missingRow(change, dc.name)))
      : none('None. This domain controller is in sync.');
    return `
      ${head('server', dc.name, [dc.host, dc.site, dc.readOnly && 'Read-only'].filter(Boolean).join(' · '))}
      ${dc.s === 'bad' && canRunDcs() ? runBar('dcs', 'Retry') : ''}
      ${strip([['State', dc.label], ['Site', dc.site || 'Unknown'], ['Missing', String(missing.length)]])}
      ${errorHtml(dc.error, dc.advice)}
      ${section(`Pending on this DC <small>${missing.length}</small>`, pending)}
      ${eventsHtml('Recently replicated to this DC', copied, (event) => `from ${event.from} at`)}`;
  }

  function m365Html(m365) {
    const { changes, feed } = sync.data;
    const waiting = changes.filter((change) => ['pending', 'notyet'].includes(change.places.M365));
    const exported = feed.filter((event) => event.m && event.s === 'ok');
    const list = waiting.length
      ? listHtml(waiting.map((change) => missingRow(change, 'M365')))
      : none('None. All synced changes have been exported.');
    return `
      ${head('cloud', 'Microsoft 365', `Entra Connect on ${m365.server}`)}
      ${canRun() && m365.client && m365.online ? runBar('m365', m365.s === 'bad' ? 'Retry' : 'Sync Microsoft 365') : ''}
      ${strip([
        ['State', m365Label(m365)],
        ['Last sync', m365.at ? at(m365.at) : 'Never'],
        ['Next scheduled sync', m365.next ? at(m365.next) : 'Every 30 minutes'],
      ])}
      ${errorHtml(m365.error, m365.advice)}
      ${section(`Not exported yet <small>${waiting.length}</small>`, `
        ${list}
        <p class="dw-how">Entra Connect also runs a delta sync every 30 minutes, so some of these may already be in Microsoft 365. Computers and OUs are not synced to Microsoft 365.</p>`)}
      ${eventsHtml('Recently exported', exported, () => 'exported')}`;
  }

  function eventBar(event) {
    if (event.s === 'bad' && canRunDcs()) {
      return runBar('dcs', 'Retry');
    }
    return event.s === 'notyet' && canRun() ? runBar('all', 'Sync all') : '';
  }

  function eventAdvice(event) {
    if (event.s === 'bad') {
      return sync.data.dcs.find((dc) => dc.name === event.to)?.advice || '';
    }
    return 'Sync all replicates it to every domain controller first, then exports it to Microsoft 365.';
  }

  function eventHtml(event) {
    return `
      ${head(iconOf(event.kind), `${event.from} → ${event.to}`, `${at(event.at)} · ${event.name}, ${event.what.toLowerCase()}`)}
      ${eventBar(event)}
      ${strip([['Result', eventWord(event)], ['Change', event.name], ['Kind', kindWord(event.kind)]])}
      ${event.s === 'ok' ? '' : errorHtml(event.why, eventAdvice(event))}
      ${whatChanged(event)}`;
  }

  function placeIcon(place) {
    if (isThere(place)) {
      return 'check';
    }
    return place === 'pending' ? 'history' : 'alert';
  }

  function placeRows(change) {
    const { dcs, m365 } = sync.data;
    const rows = dcs.map((dc) => {
      const place = change.places[dc.name];
      return rowHtml('server', dc.name, dc.site || dc.host, stateCell(place, placeIcon(place), DC_PLACES[place] || 'Unknown'));
    });
    if (m365) {
      const place = change.places.M365;
      const cell = stateCell(place, M365_ICONS[place] || 'history', M365_PLACES[place] || 'Unknown');
      rows.push(rowHtml('cloud', 'Microsoft 365', `Entra Connect on ${m365.server}`, cell));
    }
    return rows;
  }

  function changeHtml(change) {
    const isMissing = sync.waiting().includes(change);
    return `
      ${head(iconOf(change.kind), change.name, [change.what, change.sub].filter(Boolean).join(' · '))}
      ${isMissing && canRunDcs() ? runBar('dcs', 'Sync DCs') : ''}
      ${strip([['Originating DC', change.on || 'Unknown'], ['When', at(change.at)], ['Kind', kindWord(change.kind)]])}
      ${section('Replication status', listHtml(placeRows(change)))}
      ${whatChanged(change)}
      <p class="dw-how">Active Directory stores only current values, so previous values are not shown.</p>`;
  }

  // --- opening ---
  // empty when it's gone from the lists
  function htmlOf(key) {
    const { dcs, m365, feed, changes } = sync.data;
    if (key === 'm365') {
      return m365 ? m365Html(m365) : '';
    }
    const kind = key.slice(0, key.indexOf(':'));
    const id = key.slice(kind.length + 1);
    const [from, html] = {
      dc: [dcs.find((dc) => dc.name === id), dcHtml],
      feed: [feed.find((event) => event.id === id), eventHtml],
      chg: [changes.find((change) => change.id === id), changeHtml],
    }[kind];
    return from ? html(from) : '';
  }

  function mark(key) {
    for (const row of document.querySelectorAll('#page-sync [data-sy-open]')) {
      row.classList.toggle('on', row.dataset.syOpen === key);
    }
  }

  // the same row again closes it
  function open(key) {
    if (panel.shows('sync', key)) {
      panel.close();
      mark('');
      return;
    }
    const html = htmlOf(key);
    if (html) {
      openKey = key;
      panel.body.innerHTML = html;
      panel.open('sync', key);
      mark(key);
    }
  }

  function draw() {
    if (!panel.is('sync') || !openKey) {
      mark('');
      return;
    }
    const html = htmlOf(openKey);
    if (!html) {
      panel.close();
      return;
    }
    panel.body.innerHTML = html;
    mark(openKey);
  }

  panel.body.addEventListener('click', (event) => {
    const button = event.target.closest('[data-sy-run]');
    if (button && panel.is('sync')) {
      sync.run(button.dataset.syRun);
    }
  });

  sync.panel = { open, draw };
})();
