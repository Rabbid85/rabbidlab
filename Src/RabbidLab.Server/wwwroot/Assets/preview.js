// Preview as: the list of roles, and of the people who have them. The bar at the top is start.js's
(() => {
  const R = window.RabbidLab;

  // page is where the preview starts, without one it stays on this page
  async function choose(button, page = '') {
    let found;
    try {
      found = await R.get('/api/preview');
    } catch (error) {
      R.toast('The list could not be loaded.', error.message, { tone: 'warn' });
      return;
    }

    const roleNames = Object.fromEntries(found.roles.map((role) => [role.id, role.name]));
    R.picker.sides(button, {
      key: 'preview',
      hint: 'Find a person',
      itself: 'The role itself',
      none: 'Nobody else with this role has signed in yet.',
      groups: found.roles.map(({ id, name }) => ({
        key: id,
        name,
        on: id === R.previewing,
      })),
      items: found.people.map(({ id, name, username, roles }) => ({
        key: id,
        name,
        sub: username === name ? '' : username,
        found: roles.map((role) => roleNames[role]).join(', '),
        also: username,
        in: roles,
        on: id === R.previewing,
      })),
      pick(id) {
        if (id !== R.previewing) {
          R.previewAs(id, page);
        }
      },
    });
  }

  R.preview = { choose };
})();
