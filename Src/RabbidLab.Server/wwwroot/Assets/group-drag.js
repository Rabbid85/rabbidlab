// Dragging in a list with groups (Links and Sensors): a group by its handle, and a tile into another group or to another place.
(() => {
  const R = window.RabbidLab;
  const TILE_MARKS = ['drop-into', 'drop-before', 'drop-after'];
  const GROUP_MARKS = ['drop-above', 'drop-below'];

  // options are groupTools's, order(names) is what happens with the groups in their new order
  function groupDrag(list, options, order) {
    let group = null; // the name of the one being dragged
    let tile = null; // { id, from }
    let pressedOn = null;

    function unmark(marks) {
      for (const element of list.querySelectorAll(marks.map((mark) => `.${mark}`).join())) {
        element.classList.remove(...marks);
      }
    }

    function startTile(event, element) {
      tile = { id: element.dataset.drag, from: element.closest('.lgroup')?.dataset.name || '' };
      event.dataTransfer.effectAllowed = 'move';
      // chrome offers its split view for an address dragged to the edge of the window
      event.dataTransfer.clearData();
      event.dataTransfer.setData('application/x-rabbidlab-tile', tile.id);
      event.dataTransfer.setDragImage(element, 24, 24);
      element.classList.add('dragged');
      list.classList.add('moving');
    }

    function startGroup(event, element) {
      group = element.dataset.name;
      event.dataTransfer.effectAllowed = 'move';
      event.dataTransfer.setData('text/plain', group);
      event.dataTransfer.setDragImage(element.querySelector('.lhead'), 0, 12);
      element.classList.add('dragged');
    }

    function start(event) {
      // selected text can be dragged too, that has no element
      if (!event.target.closest) {
        return;
      }
      // a press on a tile's button stays a click however far the pointer moves
      if (pressedOn.closest('button:not(.lgo)')) {
        event.preventDefault();
        return;
      }

      const element = options.move && event.target.closest('[data-drag]');
      const handle = event.target.closest('.lgrip');
      if (element) {
        startTile(event, element);
      } else if (handle) {
        startGroup(event, handle.closest('.lgroup'));
      }
    }

    // the tile it would land next to, where the page keeps an order
    function neighbor(event) {
      const other = options.places && event.target.closest('[data-drag]');
      return other && other.dataset.drag !== tile.id ? other : null;
    }

    function markTile(event, into) {
      unmark(TILE_MARKS);
      const other = neighbor(event);
      if (!other) {
        into.classList.toggle('drop-into', into.dataset.name !== tile.from);
        return;
      }

      const { left, top, width, height } = other.getBoundingClientRect();
      // tiles stand side by side, rows one over the other
      const isRow = getComputedStyle(other).display === 'flex';
      const isBefore = isRow ? event.clientY < top + height / 2 : event.clientX < left + width / 2;
      other.classList.add(isBefore ? 'drop-before' : 'drop-after');
    }

    function markGroup(event, over) {
      unmark(GROUP_MARKS);
      if (over.dataset.name !== group) {
        const { top, height } = over.getBoundingClientRect();
        over.classList.add(event.clientY < top + height / 2 ? 'drop-above' : 'drop-below');
      }
    }

    function dragOver(event) {
      const over = event.target.closest('.lgroup');
      if (over && tile) {
        event.preventDefault();
        markTile(event, over);
      } else if (over?.dataset.name && group) {
        event.preventDefault();
        markGroup(event, over);
      }
    }

    function dropTile(event, into) {
      const { id, from } = tile;
      const other = neighbor(event);
      tile = null;
      list.classList.remove('moving');
      if (!other && into.dataset.name === from) {
        options.draw();
        return;
      }

      const ids = [...into.querySelectorAll('[data-drag]')].map((each) => each.dataset.drag).filter((each) => each !== id);
      const place = other ? ids.indexOf(other.dataset.drag) + (other.classList.contains('drop-after') ? 1 : 0) : ids.length;
      ids.splice(place, 0, id);
      options.move(id, into.dataset.name, ids);
    }

    function dropGroup(over) {
      const names = options.names().filter((name) => name !== group);
      const place = names.indexOf(over.dataset.name) + (over.classList.contains('drop-below') ? 1 : 0);
      names.splice(place, 0, group);
      group = null;
      order(names);
    }

    function drop(event) {
      const over = event.target.closest('.lgroup');
      if (over && tile) {
        event.preventDefault();
        dropTile(event, over);
      } else if (over?.dataset.name && group && over.dataset.name !== group) {
        event.preventDefault();
        dropGroup(over);
      }
    }

    // also after a drop, then there's nothing left to put back
    function end() {
      if (tile || group) {
        tile = null;
        group = null;
        list.classList.remove('moving');
        options.draw();
      }
    }

    list.addEventListener('pointerdown', (event) => {
      pressedOn = event.target;
    }, true);
    list.addEventListener('dragstart', start);
    list.addEventListener('dragover', dragOver);
    list.addEventListener('drop', drop);
    list.addEventListener('dragend', end);

    return { isDragging: () => !!(group || tile) };
  }

  R.groupDrag = groupDrag;
})();
