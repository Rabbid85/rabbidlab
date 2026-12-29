// the OUs as a list down the left, for Pick an OU and Select the service account
(() => {
  const R = window.RabbidLab;
  const { esc, svg, sameText } = R;

  const FLASK = `<svg class="all-flask" viewBox="0 0 24 24" aria-hidden="true">
    <path class="liquid" d="M6.6 15.2h10.8l2 3.2A1.7 1.7 0 0 1 17.9 21H6.1a1.7 1.7 0 0 1-1.5-2.6z"/>
    <path d="M9 3h6M10 3v6.2L4.6 18.4A1.7 1.7 0 0 0 6.1 21h11.8a1.7 1.7 0 0 0 1.5-2.6L14 9.2V3"/>
  </svg>`;

  const childrenOf = (ous, dn) => ous.filter((ou) => sameText(ou.parent, dn));

  function isUnder(dn, parent) {
    return sameText(dn, parent) || dn.toLowerCase().endsWith(`,${parent.toLowerCase()}`);
  }

  function row(ou, selected, icon, name = ou.name, note = '') {
    const fixed = ou.fixed ? ' class="fixed"' : '';
    const current = sameText(selected, ou.dn) ? ' aria-current="true"' : '';
    return `
      <a role="button" tabindex="0" data-ou="${esc(ou.dn)}" title="${esc(ou.dn)}"${fixed}${current}>
        ${icon}
        <span class="nm">${esc(name)}</span>
        ${note ? `<small>${esc(note)}</small>` : ''}
      </a>`;
  }

  function branch(ous, ou, selected, isTop) {
    const children = childrenOf(ous, ou.dn);
    if (!children.length) {
      return row(ou, selected, isTop ? svg('folder') : '');
    }

    const open = isUnder(selected, ou.dn) ? ' open' : '';
    return `
      ${row(ou, selected, isTop ? FLASK : '', ou.name, children.length)}
      <div class="dkids${open}">${children.map((child) => branch(ous, child, selected, false)).join('')}</div>`;
  }

  // ous: { dn, name, parent, fixed }
  function html(ous, selected) {
    const top = ous.filter((ou) => !ous.some((other) => sameText(other.dn, ou.parent)));
    return top.map((ou) => branch(ous, ou, selected, true)).join('');
  }

  R.ouTree = { FLASK, row, html };
})();
