// moving around the org chart: drag, scroll to zoom, Fit
(() => {
  const R = window.RabbidLab;
  const { $ } = R;
  const { boundsOf } = R.orgLayout;

  const READABLE = 0.6; // names get too small under this

  const stage = $('org-stage');
  let view = null; // scale, and where the chart's 0,0 is on the stage
  let drag = null;

  const between = (least, value, most) => Math.min(most, Math.max(least, value));

  function apply() {
    const move = `translate(${view.x.toFixed(1)} ${view.y.toFixed(1)}) scale(${view.scale.toFixed(4)})`;
    $('org-world').setAttribute('transform', move);
  }

  // puts one spot of the chart on one spot of the stage
  function put({ x, y }, scale, stageX, stageY) {
    view = { scale, x: stageX - x * scale, y: stageY - y * scale };
    apply();
  }

  function fit(scene) {
    const area = stage.getBoundingClientRect();
    const { x, y, width, height } = boundsOf(scene);
    const scale = between(0.1, Math.min((area.width - 40) / width, (area.height - 40) / height), 1);
    put({ x: x + width / 2, y: y + height / 2 }, scale, area.width / 2, area.height / 2);
  }

  // all of it when that can be read, else where it starts
  function fitReadable(scene, isByDepartment) {
    fit(scene);
    if (view.scale >= READABLE) {
      return;
    }
    if (isByDepartment) {
      put(boundsOf(scene), 0.75, 20, 20);
      return;
    }
    const top = scene.nodes.reduce((highest, node) => (node.y < highest.y ? node : highest));
    put(top, 0.75, stage.getBoundingClientRect().width / 2, 150);
  }

  function centerOn(node, leastScale) {
    const area = stage.getBoundingClientRect();
    put(node, Math.max(view.scale, leastScale), area.width / 2, area.height / 2);
  }

  // one long reporting line: all of it, or the person in the middle
  function fitAround(scene, node) {
    fit(scene);
    if (view.scale < READABLE) {
      centerOn(node, READABLE);
    }
  }

  // stays on the spot under the pointer, or in the middle
  function zoom(factor, pointer) {
    const area = stage.getBoundingClientRect();
    const x = pointer ? pointer.clientX - area.left : area.width / 2;
    const y = pointer ? pointer.clientY - area.top : area.height / 2;
    const spot = { x: (x - view.x) / view.scale, y: (y - view.y) / view.scale };
    put(spot, between(0.1, view.scale * factor, 2.5), x, y);
  }

  // --- the mouse ---
  function stopDragging() {
    drag = null;
    stage.classList.remove('is-dragging');
  }

  // the stage holds the pointer, so what's under it has to be looked up
  function clickAt(x, y) {
    const target = document.elementFromPoint(x, y);
    const toggle = target?.closest('[data-org-toggle]');
    const person = target?.closest('[data-org-node]');
    if (toggle) {
      R.orgChart.toggleTeam(toggle.dataset.orgToggle);
    } else {
      R.orgChart.select(person ? person.dataset.orgNode : '');
    }
  }

  stage.addEventListener('pointerdown', (event) => {
    if (event.button === 0 && view) {
      drag = {
        fromX: event.clientX - view.x,
        fromY: event.clientY - view.y,
        startX: event.clientX,
        startY: event.clientY,
        isMoved: false,
      };
      stage.setPointerCapture(event.pointerId);
    }
  });
  stage.addEventListener('pointermove', ({ clientX, clientY }) => {
    if (!drag) {
      return;
    }
    // a hand is never quite still on a click
    drag.isMoved ||= Math.hypot(clientX - drag.startX, clientY - drag.startY) >= 4;
    if (drag.isMoved) {
      stage.classList.add('is-dragging');
      view.x = clientX - drag.fromX;
      view.y = clientY - drag.fromY;
      apply();
    }
  });
  stage.addEventListener('pointerup', ({ clientX, clientY }) => {
    const isClick = drag && !drag.isMoved;
    stopDragging();
    if (isClick) {
      clickAt(clientX, clientY);
    }
  });
  stage.addEventListener('pointercancel', stopDragging);
  stage.addEventListener('wheel', (event) => {
    event.preventDefault();
    if (view) {
      zoom(Math.exp(-event.deltaY * 0.0015), event);
    }
  }, { passive: false });
  stage.addEventListener('keydown', (event) => {
    const person = event.target.closest('[data-org-node]');
    if (person && (event.key === 'Enter' || event.key === ' ')) {
      event.preventDefault();
      R.orgChart.select(person.dataset.orgNode);
    }
  });

  R.orgStage = { apply, fit, fitReadable, fitAround, centerOn, zoom };
})();
