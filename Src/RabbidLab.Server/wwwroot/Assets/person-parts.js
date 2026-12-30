// Jobs for people: the words and small parts their pages, panels and the run window share
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, badge } = R;

  const FIELDS = {
    text: 'Text',
    choice: 'Choice',
    user: 'User',
    ou: 'OU',
    date: 'Date',
  };

  const ICONS = {
    create: 'user-plus',
    enable: 'user-check',
    disable: 'user-off',
    password: 'key',
    expire: 'calendar',
    delete: 'trash',
    props: 'edit',
    manager: 'users',
    reports: 'users',
    contact: 'phone',
    hide: 'eye-off',
    note: 'book',
    move: 'move',
    groups: 'users',
    ungroup: 'user-minus',
    home: 'folder',
    archive: 'box',
    purge: 'trash',
    signout: 'logout',
    computers: 'monitor',
    email: 'mail',
  };

  // what starts a workflow, who it runs on, and the day its jobs count from
  const STARTS = {
    first: { text: 'A new user starts', on: 'A new user', day: 'On the start date' },
    last: { text: 'A user is offboarded', on: 'A user', day: 'On the last day' },
    hand: { text: 'Someone runs it on a user', on: 'A user', day: 'The day it runs' },
  };

  const DAYS = [0, 1, 7, 14, 30, 60, 90, 180];
  const dayWords = (days, start) => (days ? `${count(days, 'day')} later` : STARTS[start].day);

  const PROPERTIES = [
    ['title', 'Job title'],
    ['department', 'Department'],
    ['company', 'Company'],
    ['office', 'Office'],
  ];

  // --- names and {fields} ---
  const isDn = (text) => /=.*,/.test(text || '');

  function nameOfDn(dn) {
    const first = /^(?:CN|OU|DC)=((?:\\.|[^,\\])+)/i.exec(dn || '');
    return first ? first[1].replace(/\\(.)/g, '$1') : dn || '';
  }

  const shown = (text) => (isDn(text) ? nameOfDn(text) : text);
  const lines = (text) => (text || '').split('\n').map((line) => line.trim()).filter(Boolean);
  const token = (label) => `{${label}}`;

  function fill(text, values) {
    const filled = (text || '').replace(/\{([^{}]+)\}/g, (braces, name) => {
      const key = Object.keys(values).find((label) => R.sameText(label, name));
      return key === undefined ? braces : values[key];
    });
    return filled.trim();
  }

  // --- small parts ---
  function chip(name, removeAttribute) {
    return `
      <span class="uchip pj-chip">
        ${esc(name)}
        <button type="button" class="icon" ${removeAttribute} aria-label="Remove ${esc(name)}">${svg('x')}</button>
      </span>`;
  }

  function ouPicker({ id, lead, attributes, choices, isOff = false }) {
    return `
      <span class="ou-row">
        <select id="${id}" data-ou-lead="${esc(lead)}" ${attributes}>${choices}</select>
        <button type="button" data-browse-ou="${id}"${isOff ? ' disabled' : ''}>${svg('folder')}Browse…</button>
      </span>`;
  }

  // --- a run, day by day ---
  const RUN_STATES = {
    scheduled: ['Scheduled', 'grey'],
    running: ['Running', 'amber'],
    done: ['Completed', 'green'],
    failed: ['Failed', 'red'],
    cancelled: ['Cancelled', 'grey'],
  };
  const STEP_ICONS = { done: 'check', skipped: 'dots', failed: 'alert' };

  const isWaiting = (stage) => ['scheduled', 'running'].includes(stage.state) || (stage.state === 'failed' && !stage.resolved);
  const nextStage = (plan) => plan.stages.find(isWaiting);

  function stageBadge(stage) {
    const [word, tone] = stage.state === 'failed' && stage.resolved ? ['Resolved', 'grey'] : RUN_STATES[stage.state];
    return badge(word, tone);
  }

  function stageTime(stage) {
    if (!stage.ranShown) {
      return stage.shown;
    }
    return stage.ranBy ? `${stage.ranShown}, by ${R.personName(stage.ranBy)}` : stage.ranShown;
  }

  function timelineStep(step) {
    const icon = STEP_ICONS[step.state];
    return `
      <li class="${step.state}">
        ${icon ? svg(icon) : '<i></i>'}
        <span>
          <b>${esc(step.line)}</b>
          ${step.detail ? `<small>${esc(step.detail)}</small>` : ''}
        </span>
      </li>`;
  }

  // buttonsFor draws what can be done with the next job, only the Offboarding tab has any
  function timeline(plan, buttonsFor = () => '') {
    const next = nextStage(plan);
    const stages = plan.stages.map((stage) => `
      <li class="${stage.state}${stage === next ? ' next' : ''}">
        <p><b>${esc(stage.name)}</b>${stageBadge(stage)}</p>
        <small>${esc(stageTime(stage))}</small>
        ${stage.problem ? `<small class="bad">${esc(stage.problem)}</small>` : ''}
        <ul>${stage.steps.filter((step) => !step.off).map(timelineStep).join('')}</ul>
        ${stage === next ? buttonsFor(stage) : ''}
      </li>`);
    return `<ol class="prun-tl">${stages.join('')}</ol>`;
  }

  R.person = {
    FIELDS,
    ICONS,
    STARTS,
    DAYS,
    PROPERTIES,
    RUN_STATES,
    dayWords,
    isDn,
    nameOfDn,
    shown,
    lines,
    token,
    fill,
    chip,
    ouPicker,
    nextStage,
    timeline,
  };
})();
