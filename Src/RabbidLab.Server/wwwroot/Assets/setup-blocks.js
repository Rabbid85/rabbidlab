// Imaging, a setup's own page: its blocks with their steps, and the menus that add them
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { esc, svg, count, options } = R;
  const { KINDS, kindOf, packageName, stepsOf, minutesText } = I.steps;

  const GROUPS = ['Windows', 'Software', 'Run something'];
  const ACTIONS = ['updates', 'restart', 'apps', 'bitlocker', 'power', 'gpupdate', 'message'];
  const NEW_BLOCK = { icon: 'plus', name: 'New block', about: 'Steps of its own, that other setups can use later.' };

  // what a click does and where, setup-page.js has the actions
  const act = (action, place = '', value = '') => `data-im-do="${action}" data-im-at="${place}" data-im-value="${esc(value)}"`;

  // --- the menus ---
  const menu = (lines) => `
    <div class="jb-menu">
      <div class="jb-clist">${lines}</div>
    </div>`;

  function addButton(page, name, label, lines) {
    return `
      <span class="jb-addw">
        <button type="button" class="jb-add" ${act('openMenu', name)}>${svg('plus')}${label}</button>
        ${page.adding === name ? menu(lines()) : ''}
      </span>`;
  }

  function stepLines(blockIndex) {
    const { actions, apps, scripts } = I.catalog;
    const allowed = [
      ...(actions ? ACTIONS : []),
      ...(apps.length ? ['install'] : []),
      ...(scripts.length ? ['script'] : []),
    ];

    const groups = GROUPS.map((group) => {
      const kinds = allowed.filter((kind) => KINDS[kind].group === group);
      const lines = kinds.map((kind) => R.jobs.offerLine({ ...KINDS[kind], attribute: act('addStep', blockIndex, kind) }));
      return lines.length ? R.jobs.offerHeading(group, lines.length) + lines.join('') : '';
    });
    return groups.join('') || R.jobs.noOffers('Your roles do not allow any step a setup can do.');
  }

  function packageLines(row, place) {
    return packagesLeft(row).map((item) => R.jobs.offerLine({
      icon: 'box',
      name: item.name,
      about: `up to ${minutesText(item.minutes)}`,
      attribute: act('addPackage', place, item.id),
    })).join('');
  }

  function blockLines(page) {
    const left = I.data.blocks.filter((block) => !page.blocks.some((used) => used.id === block.id));
    const lines = left.map((block) => R.jobs.offerLine({
      icon: 'list',
      name: block.name,
      about: `${count(block.steps.length, 'step')}${block.used.length ? ` · in ${block.used.join(', ')}` : ''}`,
      attribute: act('useBlock', '', block.id),
    }));
    return lines.join('') + R.jobs.offerLine({ ...NEW_BLOCK, attribute: act('newBlock') });
  }

  // --- a step ---
  const packagesLeft = (row) => I.catalog.apps.filter((item) => !row.packages.includes(item.id));

  function packageChips(page, row, place) {
    const chips = row.packages.map((id, index) => {
      const name = esc(packageName(id));
      return `
        <span class="im-chip">
          ${name}
          <button type="button" ${act('removePackage', `${place}.${index}`)} aria-label="Remove ${name}" data-tip="Remove">
            ${svg('x')}
          </button>
        </span>`;
    });
    const add = packagesLeft(row).length
      ? addButton(page, `software:${place}`, 'Software…', () => packageLines(row, place))
      : '';
    return `
      <div class="im-chips">
        ${chips.join('')}
        ${add}
      </div>`;
  }

  function stepControl(page, row, place) {
    const { name, about, choices } = kindOf(row);
    const dropdown = (list) => `<select data-im-pick="${place}" aria-label="${esc(name)}">${options(list, row.pick)}</select>`;

    switch (row.kind) {
      case 'install':
        return packageChips(page, row, place);
      case 'script':
        return dropdown(I.catalog.scripts.map((script) => [script.id, script.name])) + page.scriptOptions.html(place);
      case 'message':
        return `
          <input data-im-pick="${place}" value="${esc(row.pick || '')}" maxlength="250"
            placeholder="What everyone signed in sees" aria-label="Message">`;
      case 'bitlocker':
        return '<span class="muted">Recovery key kept in Active Directory</span>';
      default:
        return choices ? dropdown(choices) : `<span class="muted">${esc(about)}</span>`;
    }
  }

  // up and down, what is only for the reader: the block's buttons say which block
  function moveButtons(action, place, index, number, what = '') {
    const button = (direction, step, isOff) => `
      <button type="button" ${act(action, `${place}.${step}`)} aria-label="Move ${what}${direction}"
        data-tip="Move ${direction}"${isOff ? ' disabled' : ''}>
        ${svg(`arrow-${direction}`)}
      </button>`;
    return `
      <span class="jb-mv">
        ${button('up', -1, index === 0)}
        ${button('down', 1, index === number - 1)}
      </span>`;
  }

  function stepRow(page, blockIndex) {
    return (row, index, rows) => {
      const place = `${blockIndex}.${index}`;
      const { icon, name } = kindOf(row);
      return `
        <li class="jb-step im-step">
          <span class="jb-n">${index + 1}</span>
          <span class="jb-sic">${svg(icon)}</span>
          <div class="im-sb">
            <b>${esc(name)}</b>
            ${stepControl(page, row, place)}
          </div>
          ${moveButtons('moveStep', place, index, rows.length)}
          <button type="button" class="icon" ${act('removeStep', place)} aria-label="Remove the step" data-tip="Remove">${svg('x')}</button>
        </li>`;
    };
  }

  // --- a block ---
  function whereUsed(page, block) {
    if (!block.id) {
      return 'new';
    }
    const others = (I.findBlock(block.id)?.used || []).filter((name) => name !== page.savedName);
    return others.length ? `also in ${others.join(', ')}` : 'only in this setup';
  }

  function blockCard(page) {
    return (block, index, blocks) => {
      const about = `${count(stepsOf(block.rows).length, 'step')} · ${whereUsed(page, block)}`;
      const steps = block.rows.length
        ? `<ol class="jb-steps">${block.rows.map(stepRow(page, index)).join('')}</ol>`
        : '<p class="jb-none">No steps yet. Add a step, at the top right of the block.</p>';
      return `
        <div class="im-block">
          <div class="im-bh">
            <span class="jb-n">${index + 1}</span>
            <input class="im-bname" data-im-block="${index}" value="${esc(block.name)}" maxlength="80"
              placeholder="Block name" aria-label="Block name">
            <small>${esc(about)}</small>
            <span class="grow"></span>
            ${addButton(page, `step:${index}`, 'Add a step', () => stepLines(index))}
            ${moveButtons('moveBlock', index, index, blocks.length, 'the block ')}
            <button type="button" class="icon" ${act('removeBlock', index)}
              aria-label="Remove the block from this setup" data-tip="Remove">${svg('x')}</button>
          </div>
          ${steps}
        </div>`;
    };
  }

  I.blocks = {
    act,
    cards: (page) => page.blocks.map(blockCard(page)).join(''),
    addButton: (page) => addButton(page, 'block', 'Add a block', () => blockLines(page)),
  };
})();
