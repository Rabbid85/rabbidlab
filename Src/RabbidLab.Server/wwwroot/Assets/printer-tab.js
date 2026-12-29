// Devices, a computer's Printers tab
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, panel, toast, sure, chip, section, none, below, oops } = R;
  const P = D.printers;

  const FIRST_CLIENT = '1.1.190'; // older ones don't report printers

  const isVirtual = (printer) => printer.kind === 'virtual';

  function printerHtml(printer) {
    const about = [P.kindName(printer.kind), printer.address, printer.driver].filter(Boolean).join(' · ');
    const name = esc(printer.name);
    const canTest = P.canChange() && !isVirtual(printer);
    const canRemove = canTest && printer.kind !== 'universal';

    const chips = [
      printer.kind === 'universal' && chip('Universal Print', 'muted'),
      printer.offline && chip('Offline', 'off', 'power'),
      printer.shared && chip('Shared', 'muted'),
    ].filter(Boolean);
    const testButton = `<button type="button" class="linkish pr-test" data-pr-test="${name}">Test page</button>`;
    const removeButton = `
      <button type="button" class="at-more dw-x" data-pr-remove="${name}" data-tip="Remove" aria-label="Remove ${name}">
        ${svg('x')}
      </button>`;

    return `
      <div class="mrow">
        <span class="pic small">${svg('printer')}</span>
        <div class="two">
          <b>${name}</b>
          <small>${esc(about)}</small>
        </div>
        <span class="acc-chips">${chips.join('')}</span>
        ${canTest ? testButton : ''}
        ${canRemove ? removeButton : ''}
      </div>`;
  }

  function listHtml(printers) {
    return `<div class="dw-list">${printers.map(printerHtml).join('')}</div>`;
  }

  function emptyText(computer, read) {
    if (read.error) {
      return read.error;
    }
    if (!read.inventory) {
      return 'This computer has not reported its inventory yet.';
    }
    return below(computer.version, FIRST_CLIENT)
      ? `Printers appear with client ${FIRST_CLIENT} or later. The client updates automatically within a few minutes.`
      : 'Windows did not report any printers.';
  }

  function draw(computer, read) {
    if (!read) {
      return '<div data-seat-skel></div>';
    }

    const addButton = P.canChange() ? `<button type="button" class="small" data-pr-add>${svg('plus')}Add printer</button>` : '';
    const printers = read.inventory?.printers;
    if (!printers) {
      return section('Printers', none(emptyText(computer, read)), addButton);
    }

    const real = printers.filter((printer) => !isVirtual(printer));
    const virtual = printers.filter(isVirtual);
    const note = 'Printers are added for all users of this computer. Changes run as jobs, and this list updates after each job.';

    return section(
      `Printers <small>${real.length}</small>`,
      `${real.length ? listHtml(real) : none('No printers.')}<p class="dw-how pr-note">${note}</p>`,
      addButton,
    ) + (virtual.length ? section(`Virtual printers <small>${virtual.length}</small>`, listHtml(virtual)) : '');
  }

  D.addTab({
    key: 'printers',
    label: 'Printers',
    can: (computer) => !computer.server && computer.approved,
    count: (computer, read) => {
      if (!read) {
        return null;
      }
      const printers = read.inventory?.printers;
      return printers ? printers.filter((printer) => !isVirtual(printer)).length : '–';
    },
    draw,
  });

  async function printTestPage(computer, name) {
    try {
      await P.sendJob([computer], { action: 'testpage', name });
      toast('Test page sent.', `To ${name} on ${computer.computer}.`);
    } catch (error) {
      oops(error);
    }
  }

  function askRemove(computer, name) {
    sure(`Remove ${name}?`, `The printer is removed from ${computer.computer} for all users.`, 'Remove', async () => {
      try {
        await P.sendJob([computer], { action: 'remove', name });
        toast('Printer removal requested.', `${name} on ${computer.computer}.`);
      } catch (error) {
        oops(error);
      }
    });
  }

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-pr-add], [data-pr-test], [data-pr-remove]');
    const computer = button && panel.is('seats') && D.rows().find((c) => c.id === panel.key);
    if (!computer) {
      return;
    }

    if ('prAdd' in button.dataset) {
      P.openWindow([computer]);
    } else if ('prTest' in button.dataset) {
      printTestPage(computer, button.dataset.prTest);
    } else {
      askRemove(computer, button.dataset.prRemove);
    }
  });
})();
