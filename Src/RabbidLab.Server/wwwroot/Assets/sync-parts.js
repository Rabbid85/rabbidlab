// words and small pieces the Sync lists and side panel share
(() => {
  const R = window.RabbidLab;
  const { esc, svg, clock, when } = R;

  const ICONS = { user: 'user', group: 'users', computer: 'laptop', contact: 'user', ou: 'folder', other: 'list' };
  const EVENT_ICONS = { ok: 'check', bad: 'x', notyet: 'alert' };

  // only the clock when it was today
  function at(iso) {
    const isToday = iso && new Date(iso).toDateString() === new Date().toDateString();
    return isToday ? clock(iso) : when(iso);
  }

  function eventWord(event) {
    if (event.s === 'bad') {
      return 'Failed';
    }
    if (event.s === 'notyet') {
      return 'Not replicated yet';
    }
    return event.m ? 'Exported' : 'Replicated';
  }

  R.sync.parts = {
    at,
    eventWord,
    eventIcon: (event) => EVENT_ICONS[event.s] || 'check',
    iconOf: (kind) => ICONS[kind] || 'list',
    kindWord: (kind) => (kind === 'ou' ? 'OU' : R.upperFirst(kind)),
    m365Label: (m365) => (m365.label || '').replace('{at}', at(m365.at)),
    isThere: (place) => place === 'origin' || place === 'ok',
    stateCell: (state, icon, word) => `<span class="sy-cell" data-s="${esc(state)}">${svg(icon)}<span>${esc(word)}</span></span>`,
  };
})();
