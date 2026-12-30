// Connected apps: an access rule in the side panel, what members of the group get and what still waits
(() => {
  const R = window.RabbidLab;
  const A = R.connectedApps;
  const { esc, send, toast, count, listed, none, panel, section } = R;

  function givesRow({ app, names }) {
    return `
      <div class="mrow">
        ${A.appPicture(app, 'small')}
        <div class="two">
          <b>${esc(listed(names))}</b>
          <small>${esc(`${app.name} · ${A.groupCount(app, names.length)}`)}</small>
        </div>
      </div>`;
  }

  const rowsHtml = (rows) => `<div class="dw-list">${rows.join('')}</div>`;

  function keepButton(change) {
    return A.canManage() ? `<button type="button" class="dw-link" data-ap-keep="${esc(change.key)}">Keep</button>` : '';
  }

  function draw(rule) {
    const waiting = A.changesOf(rule, 'add', 'create');
    const byHand = A.changesOf(rule, 'drift');
    const blocked = A.changesOf(rule, 'blocked');
    const canManage = A.canManage();
    const review = canManage ? A.smallButton('data-ap-rreview', 'list', 'Review changes') : '';
    const given = rule.mode === 'auto' ? 'automatically' : 'after approval';
    const about = `Access rule · ${count(rule.people, 'person', 'people')} · given ${given}`;
    const buttons = `<div class="dw-bar">${R.editButton('data-ap-redit')}${R.qa('data-ap-rdel', 'trash', 'Delete')}</div>`;

    const get = `
      ${rowsHtml(A.gives(rule).map(givesRow))}
      <p class="hint">Someone who leaves the Active Directory group keeps these until you review and apply the change.</p>`;
    const waitingRows = waiting.length
      ? rowsHtml(waiting.map((change) => A.changeRow(change)))
      : none('Everyone in the group has what the rule gives.');
    const byHandRows = rowsHtml(byHand.map((change) => A.changeRow(change, keepButton(change))));
    const blockedRows = rowsHtml(blocked.map((change) => A.changeRow(change)));

    const scroll = panel.body.scrollTop;
    panel.body.innerHTML = `
      ${R.head('link', `Members of ${rule.adName}`, about)}
      ${canManage ? buttons : ''}
      ${section(`What they get <small>${rule.to.length}</small>`, get)}
      ${A.sectionWith(waiting.length ? review : '', `Waiting to be given <small>${waiting.length}</small>`, waitingRows)}
      ${byHand.length ? A.sectionWith(review, `Given by hand <small>${byHand.length}</small>`, byHandRows) : ''}
      ${blocked.length ? section(`Blocked <small>${blocked.length}</small>`, blockedRows) : ''}`;
    panel.body.scrollTop = scroll;
  }

  A.openRule = (rule) => {
    draw(rule);
    panel.body.scrollTop = 0;
    panel.open('aprule', rule.id);
  };

  A.onRead(() => {
    if (!panel.is('aprule')) {
      return;
    }
    const rule = A.findRule(panel.key);
    if (rule) {
      draw(rule);
    } else {
      panel.close();
    }
  });

  // somebody gave it by hand and that's fine
  function keep(key) {
    const { rule, app, group, account, userName, groupName, appName } = A.data().plan.find((change) => change.key === key);
    return A.change(async () => {
      await send('/api/apps/keep', { rule, app, group, account });
      toast('Kept.', `${userName} keeps ${groupName} in ${appName}.`);
    });
  }

  panel.el.addEventListener('click', ({ target }) => {
    const rule = panel.is('aprule') && A.findRule(panel.key);
    if (!rule) {
      return;
    }

    const keepKey = target.closest('[data-ap-keep]')?.dataset.apKeep;
    if (keepKey) {
      keep(keepKey);
    } else if (target.closest('[data-ap-redit]')) {
      A.openGive({ rule });
    } else if (target.closest('[data-ap-rdel]')) {
      A.deleteRules([rule]);
    } else if (target.closest('[data-ap-rreview]')) {
      A.openReview((change) => change.rule === rule.id, rule.adName);
    }
  });
})();
