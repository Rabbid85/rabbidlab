// what the Group Policy scripts share: what was read from AD, finding things in it, and the words and cells for it
(() => {
  const R = window.RabbidLab;
  const { esc, get, badge, muted, sameText } = R;

  const LOCAL_POLICY = 'LOCALGPO';
  // status is how AD has it: 1 is the user half off, 2 the computer half, 3 both
  const STATUS = [
    ['Enabled', 'green'],
    ['User configuration settings disabled', 'grey'],
    ['Computer configuration settings disabled', 'grey'],
    ['All settings disabled', 'amber'],
  ];

  const settings = new Map(); // by GPO id: { data }, { problem }, or neither while it's being read
  let reading = null;

  async function readAll() {
    try {
      policy.directory = await R.directory.readInfo();
      if (policy.directory.state) {
        policy.data = await get('/api/gpo');
        policy.problem = '';
      }
    } catch (error) {
      policy.problem = error.message;
    }
  }

  function read() {
    reading ||= readAll().finally(() => {
      reading = null;
    });
    return reading;
  }

  function forget() {
    policy.directory = null;
    policy.data = null;
    policy.problem = '';
    settings.clear();
  }

  // --- finding things ---
  const gpoOf = (id) => policy.data?.gpos.find((gpo) => gpo.id === id);
  const placeOf = (dn) => policy.data?.places.find((place) => sameText(place.dn, dn));
  const filterOf = (id) => policy.data?.filters.find((filter) => filter.id === id);
  const backupOf = (id) => policy.data?.backups.find((backup) => backup.id === id);
  const usedBy = (filter) => (policy.data?.gpos || []).filter((gpo) => gpo.wmi === filter.id);

  function linksOf(id) {
    return (policy.data?.places || []).flatMap((place) => place.links
      .filter((link) => link.gpo === id)
      .map((link) => ({ ...link, place })));
  }

  function nameOf(id) {
    return gpoOf(id)?.name || (id === LOCAL_POLICY ? 'Local Group Policy' : id);
  }

  // --- what a GPO sets and who it's for, from its report ---
  async function readSettings(id) {
    const answer = {};
    settings.set(id, answer);
    try {
      answer.data = await get(`/api/gpo/${encodeURIComponent(id)}`);
    } catch (error) {
      answer.problem = error.message;
    }
    // it was forgotten while this was out
    if (settings.get(id) === answer) {
      policy.panel.redrawGpo(id);
    }
  }

  function settingsOf(id) {
    if (!settings.has(id) && policy.data.gpmc) {
      readSettings(id);
    }
    return settings.get(id) || {};
  }

  // one that failed is worth another try when its panel is opened again
  function retrySettings(id) {
    if (settings.get(id)?.problem) {
      settings.delete(id);
    }
  }

  const versionOf = (gpo) => `${gpo.changed}|${gpo.computerVersion}|${gpo.userVersion}`;

  function replaceData(data) {
    const before = new Map((policy.data?.gpos || []).map((gpo) => [gpo.id, versionOf(gpo)]));
    policy.data = data;
    policy.problem = '';
    for (const id of settings.keys()) {
      const gpo = gpoOf(id);
      if (!gpo || versionOf(gpo) !== before.get(id)) {
        settings.delete(id);
      }
    }
  }

  // --- words and cells ---
  const statusOf = (gpo) => STATUS[gpo.status] || STATUS[0];
  const statusBadge = (gpo) => badge(...statusOf(gpo));
  const isUserOn = (gpo) => (gpo.status & 1) === 0;
  const isComputerOn = (gpo) => (gpo.status & 2) === 0;

  const locations = (number) => R.count(number, 'location');
  const linkedCell = (gpo) => {
    const { length } = linksOf(gpo.id);
    return length ? esc(locations(length)) : badge('Not linked', 'amber');
  };
  const filterCell = (gpo) => (gpo.wmi ? esc(filterOf(gpo.wmi)?.name || 'Filter not found') : muted('None'));

  function lineHtml({ name, detail, right = '', attr = '' }) {
    return `
      <div class="mrow${attr ? ' acc-row' : ''}" ${attr}>
        <div class="two">
          <b>${esc(name)}</b>
          <small>${esc(detail)}</small>
        </div>
        ${right}
      </div>`;
  }

  const linesHtml = (lines) => `<div class="dw-list seat-list">${lines.map(lineHtml).join('')}</div>`;

  const policy = {
    directory: null, // /api/ad, without a state there's no account to read with
    data: null, // /api/gpo: domain, gpmc, gpos, places, filters and backups
    problem: '',
    read,
    isReading: () => Boolean(reading),
    forget,
    gpoOf,
    placeOf,
    filterOf,
    backupOf,
    usedBy,
    linksOf,
    nameOf,
    settingsOf,
    forgetSettings: (id) => settings.delete(id),
    forgetAllSettings: () => settings.clear(),
    retrySettings,
    replaceData,
    statusOf,
    statusBadge,
    isUserOn,
    isComputerOn,
    locations,
    linkedCell,
    filterCell,
    linesHtml,
  };
  R.groupPolicy = policy;
})();
