// the menu on one attribute: copy, edit and clear. The Attribute browser and the side panel's Attributes tab share it
(() => {
  const R = window.RabbidLab;
  const { $, say } = R;
  const { parentOf } = R.directory;

  const HELP = {
    'Date and time': 'A UTC time in the format 20261231170000.0Z.',
    'Large integer': 'A 64-bit integer. Times such as accountExpires are 100-nanosecond intervals since 1601; 0 or 9223372036854775807 means never.',
    Integer: 'An integer.',
    'Numeric string': 'Digits and spaces.',
    'Distinguished name': 'A full distinguished name, such as CN=Name,OU=Users,DC=contoso,DC=com.',
    'Object identifier': 'An OID, such as 1.2.840.113556.1.4.1.',
  };
  const BOXES = ['attr-one', 'attr-many', 'attr-bool'];

  // { attribute, object, shown }. shown is whoever opened the menu: get, set and draw its object
  let picked = null;
  let editing = null;

  // --- the menu ---
  function whyNotEdit({ editable, why }) {
    if (!R.has('ad.attributes')) {
      return 'Your role does not include the Edit attributes permission.';
    }
    return editable ? '' : why || 'This attribute is read-only.';
  }

  // greyed out with the reason on it, it never just goes away
  function allow(button, reason) {
    if (reason) {
      button.setAttribute('aria-disabled', 'true');
      button.dataset.tip = reason;
    } else {
      button.removeAttribute('aria-disabled');
      delete button.dataset.tip;
    }
  }

  function openMenu(name, x, y, shown) {
    const object = shown.get();
    const attribute = object?.attributes.find((one) => one.name === name);
    if (!attribute) {
      return;
    }

    picked = { attribute, object, shown };
    const menu = $('at-menu');
    const button = (what) => menu.querySelector(`[data-at="${what}"]`);
    const reason = whyNotEdit(attribute);
    const isUnreadable = !attribute.set || attribute.hidden;
    allow(button('edit'), reason);
    allow(button('clear'), reason || (attribute.set ? '' : 'This attribute has no value.'));
    button('value').hidden = isUnreadable;
    button('line').hidden = isUnreadable;
    menu.style.setProperty('left', `${Math.max(8, Math.min(x, window.innerWidth - 230))}px`);
    menu.style.setProperty('top', `${Math.max(8, Math.min(y, window.innerHeight - 230))}px`);
    menu.showPopover();
  }

  function askToClear(change) {
    const { attribute, object } = change;
    const lead = `The value is removed from ${object.name} in Active Directory.`;
    R.sure(`Clear ${attribute.name}?`, lead, 'Clear', () => save(change, []));
  }

  const COMMANDS = {
    value: ({ attribute }) => R.copyText(attribute.values.join('\n'), 'the value'),
    name: ({ attribute }) => R.copyText(attribute.name, 'the name'),
    line: ({ attribute: { name, values } }) => R.copyText(`${name}: ${values.join('; ')}`, `${name} and its value`),
    edit: openEdit,
    clear: askToClear,
  };

  $('at-menu').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-at]');
    if (button && button.getAttribute('aria-disabled') !== 'true') {
      $('at-menu').hidePopover();
      COMMANDS[button.dataset.at](picked);
    }
  });

  // --- the Edit window ---
  function boxFor({ type, single }) {
    if (type === 'Boolean') {
      return 'attr-bool';
    }
    return single ? 'attr-one' : 'attr-many';
  }

  function openEdit(change) {
    const { attribute, object } = change;
    const { name, type, single } = attribute;
    const raw = attribute.raw || [];
    const box = boxFor(attribute);
    const isList = box === 'attr-many';
    editing = change;

    $('attr-title').textContent = `Edit ${name}`;
    $('attr-lead').textContent = `${type || 'Value'}, ${single ? 'single value' : 'one value per line'}. On ${object.name}.`;
    for (const id of BOXES) {
      $(id).hidden = id !== box;
    }
    $(box).value = isList ? raw.join('\n') : raw[0] || '';
    $('attr-label').htmlFor = box;
    $('attr-label').textContent = isList ? 'Values, one per line' : 'Value';
    $('attr-help').textContent = [HELP[type], 'Leave empty to clear the value.'].filter(Boolean).join(' ');
    say('attr-problem', '');
    $('attr-dialog').showModal();
    $(box).focus();
  }

  // no values clears it
  async function save(change, values) {
    const { attribute: { name }, object: { dn }, shown } = change;
    const isShown = () => shown.get()?.dn === dn;
    function show(object) {
      // another one can be open by now
      if (isShown()) {
        shown.set(object);
        shown.draw();
      }
    }

    async function undo(id) {
      if (await R.undo(id) && isShown()) {
        try {
          show(await R.get(`/api/ad/object?dn=${encodeURIComponent(dn)}`));
        } catch {
          // it's undone, the page just still shows the old value
        }
      }
    }

    try {
      const saved = await R.send('/api/ad/object/attribute', { dn, name, values });
      show(saved);
      if (editing === change) {
        $('attr-dialog').close();
      }
      const id = saved.change?.undo && saved.change.id;
      const action = id ? { action: { label: 'Undo', run: () => undo(id), changes: [id] } } : {};
      R.toast(values.some((value) => value.trim()) ? `${name} saved.` : `${name} cleared.`, '', action);
    } catch (error) {
      if (editing === change) {
        say('attr-problem', error.message);
      } else {
        R.toast(`Could not change ${name}.`, error.message, { tone: 'warn' });
      }
    }
  }

  $('attr-save').addEventListener('click', async () => {
    const box = boxFor(editing.attribute);
    const text = $(box).value;
    R.doing($('attr-save'), 'Saving');
    await save(editing, box === 'attr-many' ? text.split('\n') : [text]);
    R.doing($('attr-save'));
  });
  $('attr-cancel').addEventListener('click', () => $('attr-dialog').close());
  $('attr-dialog').addEventListener('close', () => {
    editing = null;
  });

  // --- the whole object ---
  function exportAll({ name, attributes }) {
    const lines = attributes
      .filter((attribute) => attribute.set && !attribute.hidden)
      .flatMap((attribute) => attribute.values.map((value) => [attribute.name, value, attribute.type]));
    R.saveCsv(`${name.replace(/[\\/:*?"<>|]/g, '_')} attributes`, [['Attribute', 'Value', 'Type'], ...lines]);
  }

  // why none of it can be edited, when it's the same reason for all: scope, role or the service account's rights
  function locked({ attributes }) {
    if (!R.has('ad.attributes') || attributes.some((attribute) => attribute.editable)) {
      return '';
    }
    return attributes.map(({ why }) => why).find((why) => /scope|roles|service account/i.test(why || '')) || '';
  }

  const href = (dn) => `#attrs/${encodeURIComponent(parentOf(dn))}/${encodeURIComponent(dn)}`;

  R.attrs = { menu: openMenu, export: exportAll, locked, href };
})();
