// Settings, Company templates, Import: the file that's open, what is ticked in it, and running the import
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const { get, send, panel, toast } = R;

  const STATE_ORDER = ['failed', 'diff', 'new', 'busy', 'done', 'same'];
  const ARRIVES_OFF = 'Jobs and workflows are off until you enable them.';

  // as the server has it, its rows and the questions. null when none is open
  let file = null;
  // where each row goes, that stays the same while they're imported
  let order = new Map();
  const picks = new Set();
  // lists of answers, by question
  let answers = {};
  // what's being imported, those say so before the server gets to them
  let started = new Set();

  const isOpen = () => T.isOpen() && T.route()[0] === 'import';
  const findRow = (key) => file.rows.find((row) => row.key === key);
  const canPick = (row) => !file.running && ['new', 'diff', 'failed'].includes(row.state);
  const isFile = (id) => file?.id === id;
  const urlOf = (id, action = '') => `/api/templates/import/${encodeURIComponent(id)}${action}`;

  // --- what goes in ---
  // everything that's imported for what is ticked, with the key that needs it, or null when it's ticked itself
  function keysToImport() {
    const found = new Map();
    const left = [...picks].map((key) => [key, null]);
    while (left.length) {
      const [key, neededBy] = left.shift();
      if (!found.has(key)) {
        found.set(key, neededBy);
        const missing = findRow(key).needs.filter((need) => findRow(need) && !findRow(need).here);
        left.push(...missing.map((need) => [need, key]));
      }
    }
    return found;
  }

  // only what those need an answer for
  function questions() {
    const keys = keysToImport();
    const used = (list) => list.filter((key) => keys.has(key));
    return file.asks
      .map((question) => ({ ...question, for: used(question.for), must: used(question.must) }))
      .filter((question) => question.for.length);
  }

  // --- the file ---
  function take(answer) {
    file = answer;
    if (!file.running) {
      return;
    }
    for (const row of file.rows) {
      if (started.has(row.key) && ['new', 'diff'].includes(row.state)) {
        row.state = 'busy';
      }
    }
  }

  function sortRows() {
    order = new Map(file.rows.map((row) => [row.key, STATE_ORDER.indexOf(row.state)]));
  }

  // what is here may have changed
  function refresh(answer) {
    take(answer);
    for (const key of [...picks]) {
      const row = findRow(key);
      if (!row || !canPick(row)) {
        picks.delete(key);
      }
    }
    sortRows();
  }

  // false when it can't be opened, and then it said so
  async function open(id) {
    if (isFile(id)) {
      return true;
    }
    try {
      take(await get(urlOf(id)));
    } catch (error) {
      failed(error);
      return false;
    }
    answers = {};
    picks.clear();
    file.rows.filter((row) => row.state === 'new').forEach((row) => picks.add(row.key));
    sortRows();
    return true;
  }

  function closePanel() {
    if (panel.is('template-import')) {
      panel.close();
    }
  }

  // the server keeps a file that is still being imported
  function close() {
    if (file && !file.running) {
      send(urlOf(file.id, '/close')).catch(() => {});
    }
    file = null;
  }

  // the server forgets a file after a while, and when it restarts
  function failed(error) {
    if (!error.answer?.closed) {
      R.oops(error);
      return;
    }
    file = null;
    closePanel();
    toast('The file is no longer open.', 'Choose it again to import it.', { tone: 'warn' });
    if (isOpen()) {
      T.go('/import');
    }
  }

  // --- running it ---
  async function run(button) {
    const { id } = file;
    const given = questions()
      .map(({ key }) => [key, answers[key] || []])
      .filter(([, answer]) => answer.length);
    R.say('ti-problem', '');
    R.doing(button, 'Importing');
    try {
      await send(urlOf(id, '/run'), { picks: [...picks], answers: Object.fromEntries(given) });
    } catch (error) {
      R.doing(button);
      if (error.answer?.closed) {
        failed(error);
      } else if (!error.cancelled && isFile(id) && isOpen()) {
        T.sayProblem('ti-problem', error.message);
      }
      return;
    }
    if (!isFile(id)) {
      return;
    }

    started = new Set(keysToImport().keys());
    picks.clear();
    closePanel();
    sortRows();
    take({ ...file, running: true });
    follow(id);
    if (T.route()[2]) {
      T.go(`/import/${id}`);
    } else {
      I.drawRows();
    }
  }

  // reads how far it is until it's done, also when they're on another page
  let followed = '';
  async function follow(id) {
    if (followed === id) {
      return;
    }
    followed = id;
    let misses = 0;
    while (isFile(id) && file.running) {
      // the server may be restarting
      const pause = misses > 20 ? 5000 : 500;
      await new Promise((resolve) => {
        setTimeout(resolve, pause);
      });
      try {
        const answer = await get(urlOf(id));
        misses = 0;
        // they can close it in the meantime
        if (isFile(id)) {
          take(answer);
          I.drawRows();
        }
      } catch (error) {
        misses += 1;
        if (error.answer?.closed && isFile(id)) {
          failed(error);
        }
      }
    }
    followed = '';
    if (isFile(id)) {
      sayDone();
    }
  }

  function sayDone() {
    const problem = file.rows.find((row) => row.state === 'failed');
    if (problem) {
      toast(`Not everything in ${file.name} was imported.`, `${problem.name}: ${problem.what}`, { tone: 'warn' });
    } else if (file.problems.length) {
      toast(`Not everything in ${file.name} was imported.`, file.problems[0], { tone: 'warn' });
    } else {
      toast(`${file.name} was imported.`, `${ARRIVES_OFF} What you did not select is as it was.`);
    }
  }

  const I = {
    ARRIVES_OFF,
    picks,
    file: () => file,
    answersTo: (key) => answers[key] || [],
    setAnswer: (key, answer) => {
      answers[key] = answer;
    },
    orderOf: (row) => order.get(row.key),
    isOpen,
    isFile,
    urlOf,
    findRow,
    canPick,
    keysToImport,
    questions,
    refresh,
    open,
    close,
    closePanel,
    failed,
    run,
    follow,
  };
  R.templateImport = I;
})();
