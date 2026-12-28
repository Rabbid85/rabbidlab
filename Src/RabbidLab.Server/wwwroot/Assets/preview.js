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
    R.picker.find(anchor, { key: 'preview', what: 'roles or people',
      items: [...got.roles.map((r) => ({ key: r.id, name: r.name, sub: r.about, of: 'Roles', on: on(r) })), ...got.people.map((p) => ({ key: p.id, name: p.name, sub: p.role, of: 'People', on: on(p) }))],
      pick: (id) => { if (id !== R.previewing) R.previewAs(id, hash); } });
  };
  R.preview = { choose };
})();
