// the window for a pasted list of names: what was pasted at the left, and who that is at the right
(() => {
  const R = window.RabbidLab;
  const { $, count, esc, svg } = R;
  const { KINDS } = R.placePicker;
  const { keyOf } = R.members;

  const ICONS = Object.fromEntries(KINDS.map(({ key, icon }) => [key, icon]));
  const dialog = $('pastem-dialog');
  const box = $('pastem-text');

  let options = null; // what it was opened with
  let found = []; // the ones that get a tick

  // somebody can be written as a name, a logon name or an email address
  function namesOf({ name, row }) {
    return [name, row.username, row.upn, row.email, row.host].filter(Boolean).map((text) => text.toLowerCase());
  }

  function makeFinder(items) {
    const byName = new Map(items.flatMap((item) => namesOf(item).map((name) => [name, item])));
    return (line) => {
      const text = line.toLowerCase();
      // Novak, Kim is Kim Novak, and CONTOSO\kim.novak is kim.novak
      const [last, first] = text.split(/,\s*/);
      return byName.get(text) || byName.get(`${first} ${last}`) || byName.get(text.replace(/^.*\\/, ''));
    };
  }

  const linesOf = (text) => [...new Set(text.split(/[\n\r;\t]+/).map((line) => line.trim()).filter(Boolean))];

  function lineHtml(icon, name, words, look = '') {
    return `
      <div class="place-item ${look}">
        ${svg(icon)}
        <b>${esc(name)}</b>
        <small>${esc(words)}</small>
      </div>`;
  }

  function draw() {
    const { things, there, isMembers } = options;
    const finder = makeFinder([...things, ...there]);
    const lines = linesOf(box.value);
    const missing = lines.filter((line) => !finder(line));
    const known = [...new Set(lines.map(finder).filter(Boolean))];
    const already = new Set(there.map(keyOf));
    found = known.filter((item) => !already.has(keyOf(item)));

    const html = [
      ...missing.map((line) => lineHtml('alert', line, 'Not found', 'missing')),
      ...known.map((item) => {
        const words = already.has(keyOf(item)) ? 'Already in it' : item.about;
        return lineHtml(ICONS[item.kind] || 'user', item.name, words || '');
      }),
    ].join('');
    const noun = isMembers ? 'member' : 'group';
    $('pastem-found').innerHTML = html || '<p>What is found shows here.</p>';
    $('pastem-missing').textContent = missing.length ? `${missing.length.toLocaleString()} not found` : '';
    $('pastem-use').textContent = found.length ? `Select ${count(found.length, noun)}` : `Select ${noun}s`;
    $('pastem-use').disabled = !found.length;
  }

  // things can be picked, there are the ones that are in it already. pick gets what was found
  function open(what) {
    options = what;
    const lead = what.isMembers ? 'One name, logon name or email address on each line.' : 'One group name on each line.';
    $('pastem-lead').textContent = `${lead} You can paste a column from Excel.`;
    box.value = '';
    box.placeholder = what.isMembers ? 'kim.novak\nowen.park@contoso.com\nShah, Priya' : 'Finance\nVPN users';
    draw();
    dialog.showModal();
    box.focus();
  }

  box.addEventListener('input', draw);
  $('pastem-cancel').addEventListener('click', () => dialog.close());
  $('pastem-use').addEventListener('click', () => {
    dialog.close();
    options.pick(found);
  });

  R.members.paste = open;
})();
