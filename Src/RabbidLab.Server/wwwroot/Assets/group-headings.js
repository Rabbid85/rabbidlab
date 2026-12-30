// The headings over a list with groups (Links and Sensors): rename in place, sort, delete and new, with the drag handle.
(() => {
  const R = window.RabbidLab;
  const { $, count, esc, say, send, sure, svg } = R;

  let makeGroup = null;

  function iconButton(attribute, name, icon, hint, label) {
    return `
      <button type="button" class="icon" ${attribute}="${esc(name)}" data-tip="${hint}" aria-label="${label}">${svg(icon)}</button>`;
  }

  function renameHtml(text) {
    return `
      <div class="lhead">
        <input class="lrename" maxlength="40" value="${esc(text)}" aria-label="Group name">
        <button type="button" class="small primary" data-rename-save>Save</button>
        <button type="button" class="link" data-rename-cancel>Cancel</button>
      </div>`;
  }

  // the page says what its groups are and what can be done with them, places, move, sort and sorted only if it has them
  function groupTools(list, options) {
    let renaming = null; // { name, text }
    let pointedAt = null;

    async function change(path, body) {
      try {
        options.take(await send(path, body));
        say(options.problem, '');
        return true;
      } catch (error) {
        say(options.problem, error.message);
        return false;
      } finally {
        options.draw();
      }
    }

    // shown in the new order straight away, the server answers with the same one
    function order(names) {
      options.order(names);
      change(`${options.api}/order`, { names });
    }

    const drag = R.groupDrag(list, options, order);

    // the icon shows which way the next click goes
    function sortButton(name) {
      const isSorted = options.sorted(name) === 'az';
      const words = isSorted ? 'Z to A' : 'A to Z';
      const attribute = `data-dir="${isSorted ? 'za' : 'az'}" data-gsort`;
      return iconButton(attribute, name, isSorted ? 'sort-za' : 'sort', `Sort ${words}`, `Sort ${esc(name)} ${words}`);
    }

    function toolsHtml(name, number) {
      if (!name || !options.can()) {
        return '';
      }
      return `
        <span class="ltools">
          <span class="lgrip" draggable="true" data-tip="Drag to reorder">${svg('grip')}</span>
          ${options.sort && number > 1 ? sortButton(name) : ''}
          ${iconButton('data-rename', name, 'edit', 'Rename', `Rename ${esc(name)}`)}
          ${iconButton('data-gdelete', name, 'trash', 'Delete', `Delete ${esc(name)}`)}
        </span>`;
    }

    function heading(name, number) {
      if (renaming?.name === name) {
        return renameHtml(renaming.text);
      }
      return `
        <div class="lhead">
          <h2>${esc(name || 'No group')}<small>${number}</small></h2>
          ${options.also?.(name, number) || ''}
          ${toolsHtml(name, number)}
        </div>`;
    }

    // while a tile is dragged, a place to take it out of its group when the page shows none
    function out(isShown) {
      if (isShown || !options.can() || !options.names().length) {
        return '';
      }
      return `
        <section class="lgroup lout" data-name="">
          <div class="lhead"><h2>No group</h2></div>
          <p class="hint lnone">Drop here to remove it from its group.</p>
        </section>`;
    }

    function startRename(name) {
      renaming = { name, text: name };
      options.draw();
    }

    function stopRename() {
      renaming = null;
      options.draw();
    }

    async function saveName() {
      // a second Enter while it's saved
      if (!renaming) {
        return;
      }

      const { name } = renaming;
      const to = renaming.text.trim();
      renaming = null;
      if (!to || to === name) {
        options.draw();
      } else if (await change(`${options.api}/rename`, { name, to })) {
        options.renamed(name, to);
      }
    }

    function askDelete(name) {
      const number = options.count(name);
      const { thing } = options;
      const kept = number === 1 ? `The ${thing} in this group is` : `The ${count(number, thing)} in this group are`;
      const lead = number ? `${kept} kept without a group.` : `This group has no ${thing}s.`;
      sure(`Delete group ${name}?`, lead, 'Delete group', () => change(`${options.api}/delete`, { name }));
    }

    list.addEventListener('click', (event) => {
      const button = event.target.closest('button');
      if (!button) {
        return;
      }

      const { gsort, dir, rename, renameSave, renameCancel, gdelete } = button.dataset;
      if (gsort) {
        options.sort(gsort, dir);
      } else if (rename) {
        startRename(rename);
      } else if (renameSave !== undefined) {
        saveName();
      } else if (renameCancel !== undefined) {
        stopRename();
      } else if (gdelete) {
        askDelete(gdelete);
      }
    });
    list.addEventListener('input', (event) => {
      if (event.target.classList.contains('lrename')) {
        renaming.text = event.target.value;
      }
    });
    list.addEventListener('keydown', (event) => {
      if (!event.target.classList.contains('lrename')) {
        return;
      }
      if (event.key === 'Enter') {
        saveName();
      } else if (event.key === 'Escape') {
        stopRename();
      }
    });

    // drawn again under a still pointer, the group there keeps its buttons
    list.addEventListener('mouseover', (event) => {
      pointedAt = event.target.closest('.lgroup')?.dataset.name ?? null;
    });
    list.addEventListener('mouseleave', () => {
      pointedAt = null;
    });
    list.addEventListener('mousemove', () => {
      for (const group of list.querySelectorAll('.lgroup.hot')) {
        group.classList.remove('hot');
      }
    }, { passive: true });

    // after the page drew the list
    function settle() {
      if (pointedAt !== null) {
        for (const group of list.querySelectorAll('.lgroup')) {
          group.classList.toggle('hot', group.dataset.name === pointedAt);
        }
      }

      const box = renaming && list.querySelector('.lrename');
      if (box) {
        box.focus();
        box.setSelectionRange(box.value.length, box.value.length);
      }
    }

    function create() {
      makeGroup = async (name) => {
        options.take(await send(options.api, { name }));
        options.draw();
      };
      $('lg-name').value = '';
      say('lg-problem', '');
      $('lgroup-dialog').showModal();
      $('lg-name').focus();
    }

    return {
      heading,
      out,
      busy: () => !!renaming || drag.isDragging(),
      settle,
      create,
    };
  }

  async function saveNew() {
    try {
      await makeGroup($('lg-name').value);
      $('lgroup-dialog').close();
    } catch (error) {
      say('lg-problem', error.message);
    }
  }

  $('lg-save').addEventListener('click', saveNew);
  $('lg-cancel').addEventListener('click', () => $('lgroup-dialog').close());
  $('lg-name').addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      saveNew();
    }
  });

  R.groupTools = groupTools;
})();
