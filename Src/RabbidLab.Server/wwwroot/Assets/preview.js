// Preview as: the console as a role or a person has it (Previews.cs). R.preview.choose opens the list under a button; Overview, Roles and people, and Settings use it. The bar at the top is console.js's.
(() => {
  const R = window.RabbidLab;
  // hash: the page a preview starts on. Without it, the one that is open.
  const choose = async (anchor, hash = '') => {
    let got;
    try {
      got = await R.get('/api/preview');
    } catch (e) {
      R.toast('The list could not be loaded.', e.message, { tone: 'warn' });
      return;
    }
    const on = (x) => x.id === R.previewing;
    const called = Object.fromEntries(got.roles.map((r) => [r.id, r.name]));
    R.picker.sides(anchor, { key: 'preview', hint: 'Find a person', itself: 'The role itself', none: 'Nobody else with this role has signed in yet.',
      groups: got.roles.map((r) => ({ key: r.id, name: r.name, on: on(r) })),
      items: got.people.map((p) => ({ key: p.id, name: p.name, sub: p.username === p.name ? '' : p.username, found: p.roles.map((r) => called[r]).join(', '), also: p.username, in: p.roles, on: on(p) })),
      pick: (id) => { if (id !== R.previewing) R.previewAs(id, hash); } });
  };
  R.preview = { choose };
})();
