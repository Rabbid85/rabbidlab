// What a script asks for before it runs: services, one of a few, any of a few, a number or a text
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, send, lowerFirst, options } = R;

  // the display names of the picked services are saved under this
  const SHOWN = 'services.shown';
  const SERVICES_KEPT_MS = 60000;

  // --- a script and the values picked for it ---
  const findOption = (script, key) => script.options.find((option) => option.key === key);

  function startValue({ key, value, before }, saved) {
    if (saved === undefined) {
      return value;
    }
    // a step saved before the script had options keeps doing what it did
    return saved ? saved[key] ?? value : before;
  }

  function start(script, saved) {
    if (!script?.options?.length) {
      return null;
    }
    const values = script.options.map((option) => [option.key, [...startValue(option, saved)]]);
    if (saved?.[SHOWN]) {
      values.push([SHOWN, [...saved[SHOWN]]]);
    }
    return Object.fromEntries(values);
  }

  // "Restart {services}" with the names filled in, the server words it the same way
  function title(script, values) {
    if (!script?.says || !values) {
      return script?.name || '';
    }

    let text = script.says;
    for (const { key, kind } of script.options) {
      const mark = `{${key}}`;
      if (!text.includes(mark)) {
        continue;
      }
      const picked = (kind === 'services' && values[SHOWN]) || values[key] || [];
      const names = picked.map((name) => String(name).trim()).filter(Boolean);
      if (!names.length) {
        return script.name;
      }
      const words = names.length > 2 ? `${names[0]} and ${names.length - 1} more services` : names.join(' and ');
      // a name can have a $ in it, so no plain string here
      text = text.replace(mark, () => words);
    }
    return text;
  }

  function textProblem({ label, pattern, hint }, value) {
    if (!value) {
      return `Enter the ${lowerFirst(label)}.`;
    }
    if (!pattern || new RegExp(pattern).test(value)) {
      return '';
    }
    return `The ${lowerFirst(label)} is not valid.${hint ? ` Example: ${hint}` : ''}`;
  }

  function numberProblem({ label, least, most }, value) {
    const isInRange = /^\d+$/.test(value) && Number(value) >= least && Number(value) <= most;
    return isInRange ? '' : `Enter a number from ${least} to ${most} under ${label}.`;
  }

  function optionProblem(option, picked) {
    const value = String(picked[0] ?? '').trim();
    switch (option.kind) {
      case 'services':
        return picked.length ? '' : 'Select at least one service.';
      case 'ticks':
        return picked.length ? '' : `Select at least one under ${option.label}.`;
      case 'text':
        return textProblem(option, value);
      case 'number':
        return numberProblem(option, value);
      default:
        return '';
    }
  }

  function missing(script, values) {
    const problems = (script?.options || []).map((option) => optionProblem(option, values?.[option.key] || []));
    return problems.find(Boolean) || '';
  }

  // some choices take longer than others
  function minutes(script, values) {
    const option = script?.options?.find((one) => one.minutes.length);
    const picked = option && option.choices.indexOf(values?.[option.key]?.[0]);
    return option?.minutes[picked] || script?.minutes || null;
  }

  const asks = (script) => (script?.options || []).map((option) => option.label).join(', ');

  // --- the services on the computers it runs on ---
  const answers = new Map();
  const listeners = new Set();

  function servicesOn(where) {
    const key = JSON.stringify(where);
    const known = answers.get(key);
    if (known && (known.isReading || Date.now() - known.readAt < SERVICES_KEPT_MS)) {
      return known;
    }

    const answer = { isReading: true, readAt: 0, data: known?.data || null, problem: '' };
    answers.set(key, answer);
    readServices(where, answer);
    return answer;
  }

  async function readServices(where, answer) {
    try {
      answer.data = await send('/api/devices/services', where);
    } catch (error) {
      answer.problem = error.message;
    }
    answer.isReading = false;
    answer.readAt = Date.now();
    listeners.forEach((redraw) => redraw());
  }

  function unheardText(where) {
    const data = answers.get(JSON.stringify(where))?.data;
    if (!data || data.heard >= data.of) {
      return '';
    }
    if (!data.heard) {
      return 'None of these computers could be asked, so these are services Windows usually has. Type a name to use another one.';
    }
    return `${count(data.of - data.heard, 'computer')} could not be asked, so services only found there are missing. Type a name to use one.`;
  }

  function stateText({ on, stopped, computer }) {
    if (!on) {
      return '';
    }
    if (on === 1) {
      return `${stopped ? 'Stopped' : 'Running'} on ${computer}`;
    }
    if (!stopped) {
      return `Running on all ${on}`;
    }
    return stopped === 1 ? `Stopped on ${computer}` : `Stopped on ${stopped} of ${on}`;
  }

  function serviceRow(key, service, isPicked, note = '') {
    const isBad = !note && service.stopped > 0 && service.down;
    return `
      <label class="so-sv">
        <input type="checkbox" data-so-sv="${esc(key)}" value="${esc(service.name)}" data-shown="${esc(service.display)}"${isPicked ? ' checked' : ''}>
        <b>${esc(service.display)}</b>
        <span class="so-sn">${esc(service.name)}</span>
        <span class="so-run${isBad ? ' bad' : ''}">${esc(note || stateText(service))}</span>
      </label>`;
  }

  // what's typed in Find a service, and what was picked when the list was first drawn
  const searches = new WeakMap();

  function searchOf(values) {
    if (!searches.has(values)) {
      searches.set(values, { text: '', pickedFirst: [...(values.services || [])] });
    }
    return searches.get(values);
  }

  function serviceRows(key, values, where) {
    const { data, isReading, problem } = servicesOn(where);
    if (!data) {
      return isReading
        ? `<div class="so-none" aria-label="Reading the services">${R.skeleton.html('rows', 3)}</div>`
        : `<p class="so-none">${esc(problem || 'Could not read the services.')}</p>`;
    }

    const { text, pickedFirst } = searchOf(values);
    const name = text.trim();
    const typed = name.toLowerCase();
    const names = new Set(data.services.map((service) => service.name.toLowerCase()));
    const matches = (service) => `${service.display} ${service.name}`.toLowerCase().includes(typed);

    // picked ones these computers don't have stay, or nobody could clear them
    const gone = values.services
      .map((service, index) => ({ name: service, display: values[SHOWN]?.[index] || service }))
      .filter((service) => !names.has(service.name.toLowerCase()) && matches(service));
    const found = data.services
      .filter(matches)
      .sort((a, b) => pickedFirst.includes(b.name) - pickedFirst.includes(a.name));
    const isNew = typed && !names.has(typed) && !gone.some((service) => service.name.toLowerCase() === typed) && !/[\\/*?]/.test(name);

    return [
      ...gone.map((service) => serviceRow(key, service, true, data.heard ? 'Not on these computers' : '')),
      ...found.map((service) => serviceRow(key, service, values.services.includes(service.name))),
      isNew ? serviceRow(key, { name, display: name }, false, 'Use this service name') : '',
    ].join('');
  }

  // --- drawing the options ---
  function servicesOption(key, values, option, where) {
    const note = unheardText(where);
    return `
      <div class="so-o wide">
        <span>${esc(option.label)}</span>
        <div class="so-svcs">
          <label class="so-find">
            ${svg('search')}
            <input data-so-find="${esc(key)}" value="${esc(searchOf(values).text)}" placeholder="Find a service" autocomplete="off" spellcheck="false" aria-label="Find a service">
          </label>
          <div class="so-list" data-so-list="${esc(key)}">${serviceRows(key, values, where)}</div>
        </div>
        <p class="so-note" data-so-note${note ? '' : ' hidden'}>${esc(note)}</p>
      </div>`;
  }

  function ticksOption(key, values, option) {
    const boxes = option.choices.map((choice) => `
      <label class="so-tick">
        <input type="checkbox" data-so-tick="${esc(key)}" data-opt="${esc(option.key)}" value="${esc(choice)}"${values[option.key].includes(choice) ? ' checked' : ''}>
        ${esc(choice)}
      </label>`);
    return `
      <div class="so-o wide">
        <span>${esc(option.label)}</span>
        <div class="so-ticks">${boxes.join('')}</div>
      </div>`;
  }

  function boxOption(key, values, option) {
    const attributes = `data-so="${esc(key)}" data-opt="${esc(option.key)}" aria-label="${esc(option.label)}"`;
    const value = values[option.key]?.[0] ?? '';
    let box;
    if (option.kind === 'pick') {
      box = `<select ${attributes}>${options(option.choices.map((choice) => [choice, choice]), value)}</select>`;
    } else if (option.kind === 'number') {
      box = `
        <span class="so-num">
          <input type="number" ${attributes} min="${option.least}" max="${option.most}" value="${esc(value)}">
          ${esc(option.unit || '')}
        </span>`;
    } else {
      box = `<input ${attributes} value="${esc(value)}" maxlength="200" placeholder="${esc(option.hint || '')}" autocomplete="off" spellcheck="false">`;
    }
    return `
      <div class="so-o">
        <span>${esc(option.label)}</span>
        ${box}
      </div>`;
  }

  // --- changing them ---
  function tickService(values, box) {
    const names = values.services;
    // steps saved before the display names were kept
    const shown = values[SHOWN]?.length === names.length ? values[SHOWN] : [...names];
    const index = names.indexOf(box.value);
    if (box.checked && index < 0) {
      names.push(box.value);
      shown.push(box.dataset.shown);
    }
    if (!box.checked && index >= 0) {
      names.splice(index, 1);
      shown.splice(index, 1);
    }
    values[SHOWN] = shown;
  }

  function tickChoice({ script, set: values }, box) {
    const { key, choices } = findOption(script, box.dataset.opt);
    values[key] = choices.filter((choice) => (choice === box.value ? box.checked : values[key].includes(choice)));
  }

  // root is a page or a window. of(key) gives a step's { script, set }, where() its computers, changed(key) runs after a change
  function on(root, { of, where, changed }) {
    const listsIn = () => root.querySelectorAll('[data-so-list]');

    function optionHtml(key, values, option) {
      switch (option.kind) {
        case 'services':
          return servicesOption(key, values, option, where());
        case 'ticks':
          return ticksOption(key, values, option);
        default:
          return boxOption(key, values, option);
      }
    }

    function html(key) {
      const { script, set: values } = of(key) || {};
      if (!script?.options?.length || !values) {
        return '';
      }
      return `<div class="so-opts">${script.options.map((option) => optionHtml(key, values, option)).join('')}</div>`;
    }

    // keeps the scroll and the box they're on
    function redrawList(list) {
      const key = list.dataset.soList;
      const step = of(key);
      if (!step?.set) {
        return;
      }

      const scroll = list.scrollTop;
      const focused = list.contains(document.activeElement) ? document.activeElement.value : null;
      list.innerHTML = serviceRows(key, step.set, where());
      list.scrollTop = scroll;
      if (focused !== null) {
        const box = [...list.querySelectorAll('input')].find((input) => input.value === focused);
        box?.focus({ preventScroll: true });
      }

      const note = list.closest('.so-o').querySelector('[data-so-note]');
      note.textContent = unheardText(where());
      note.hidden = !note.textContent;
    }

    const again = () => listsIn().forEach(redrawList);
    listeners.add(again);

    // a redraw of the whole page would scroll every list back up
    function keep(draw) {
      const scrolls = [...listsIn()].map((list) => [list.dataset.soList, list.scrollTop]);
      draw();
      for (const [key, scroll] of scrolls) {
        const list = root.querySelector(`[data-so-list="${CSS.escape(key)}"]`);
        if (list) {
          list.scrollTop = scroll;
        }
      }
    }

    root.addEventListener('change', ({ target }) => {
      const { soSv, soTick, so, opt } = target.dataset;
      const key = soSv ?? soTick ?? so;
      const step = key === undefined ? null : of(key);
      if (!step) {
        return;
      }

      if (soSv !== undefined) {
        tickService(step.set, target);
      } else if (soTick !== undefined) {
        tickChoice(step, target);
      } else {
        step.set[opt] = [target.value.trim()];
      }
      changed(key);
    });

    root.addEventListener('input', ({ target }) => {
      const { soFind, so, opt } = target.dataset;
      if (soFind !== undefined) {
        const { set: values } = of(soFind);
        searchOf(values).text = target.value;
        target.closest('.so-svcs').querySelector('[data-so-list]').innerHTML = serviceRows(soFind, values, where());
        return;
      }

      const step = so !== undefined && target.tagName === 'INPUT' ? of(so) : null;
      if (step) {
        step.set[opt] = [target.value.trim()];
        changed(so);
      }
    });

    return { html, keep, again };
  }

  R.scriptOpts = { start, title, missing, minutes, asks, on };
})();
