// Settings, Company templates: what the list, the edit page, the export and the import all use
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, get } = R;

  // everything a template can hold, in the order it's listed
  const KINDS = {
    job: { one: 'Job', many: 'Jobs', icon: 'history' },
    flow: { one: 'Workflow', many: 'Workflows', icon: 'org' },
    script: { one: 'Script', many: 'Scripts', icon: 'code' },
    app: { one: 'Software package', many: 'Software packages', icon: 'box' },
    swgroup: { one: 'Software group', many: 'Software groups', icon: 'folder' },
    setup: { one: 'Setup', many: 'Setups', icon: 'devices' },
    group: { one: 'Device group', many: 'Device groups', icon: 'devices' },
    policy: { one: 'Device policy', many: 'Device policies', icon: 'policy' },
    role: { one: 'Role', many: 'Roles', icon: 'shield' },
    alert: { one: 'Alert type', many: 'Alert types', icon: 'bell' },
  };

  // the answer of /api/templates, null until it's read
  let data = null;

  async function load() {
    data = await get('/api/templates');
    $('ct-import').hidden = !data.canImport;
    R.say('ct-problem', '');
  }

  function take(answer) {
    data = answer;
  }

  const find = (id) => data?.templates.find((template) => template.id === id);

  // --- where we are ---
  // the parts behind #settings/templates: an id, new or import, and what of it
  const route = () => R.where()[2];
  const isOpen = () => R.where()[0] === 'settings' && R.where()[1] === 'templates' && has('templates.manage');

  function go(rest = '') {
    location.hash = `#settings/templates${rest}`;
  }

  const urlOf = (template, action = '') => `/api/templates/${encodeURIComponent(template.id)}${action}`;

  // --- what's in one ---
  // the keys that were ticked, with everything those need. the server does the same for the file
  function withNeeds(picks) {
    const things = new Map(data.things.map((thing) => [thing.key, thing]));
    const found = new Set();
    const left = [...picks];
    while (left.length) {
      const thing = things.get(left.pop());
      if (thing && !found.has(thing.key)) {
        found.add(thing.key);
        left.push(...thing.uses);
      }
    }
    return found;
  }

  const listHtml = (names) => `<ul class="ct-ul">${names.map((name) => `<li>${esc(name)}</li>`).join('')}</ul>`;

  // what the next company fills in
  function questionsHtml(keys) {
    const things = data.things.filter((thing) => keys.has(thing.key));
    const questions = data.asks.filter((question) => things.some((thing) => thing.asks.includes(question.key)));
    return questions.length ? listHtml(questions.map((question) => question.label)) : '<p class="jb-more">Nothing.</p>';
  }

  // --- pieces of its pages ---
  function headHtml({ title, backTo, backAttribute, buttons, problemId }) {
    return `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${R.backLink(backTo, backAttribute)}
          <h1>${esc(title)}</h1>
        </div>
        <div class="jb-ebtns">${buttons}</div>
      </header>
      <p class="hint problem" id="${problemId}" role="alert" hidden></p>`;
  }

  function sayProblem(id, text) {
    R.say(id, text);
    if (text) {
      $(id).scrollIntoView({ block: 'center', behavior: 'smooth' });
    }
  }

  const cardHtml = (title, body) => `
    <div class="jb-card">
      <p class="jb-ch">${title}</p>
      ${body}
    </div>`;

  function sideHtml(questions) {
    const never = '<p class="jb-more">Passwords, users, computers and your domain.</p>';
    const asTyped = `
      <p class="jb-more">
        Scripts, messages and command lines are saved exactly as they were typed. Check them for names and passwords.
      </p>`;
    return `
      <aside class="jb-eside">
        ${cardHtml('Filled in at each company', `<div id="ct-asks">${questions}</div>`)}
        ${cardHtml('Never in the file', never)}
        ${cardHtml('Saved as typed', asTyped)}
      </aside>`;
  }

  R.companyTemplates = {
    KINDS,
    data: () => data,
    load,
    take,
    find,
    route,
    isOpen,
    go,
    urlOf,
    withNeeds,
    listHtml,
    questionsHtml,
    headHtml,
    sayProblem,
    sideHtml,
  };
})();
