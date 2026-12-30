// Number boxes: the browser's own arrows are off, a minus and a plus stand beside the box and step within its min and max.
(() => {
  const R = window.RabbidLab;
  const { svg } = R;

  function stepper(attributes) {
    return `
      <span class="stepper">
        <button type="button" data-step="down" aria-label="Decrease">${svg('minus')}</button>
        <input type="number" ${attributes}>
        <button type="button" data-step="up" aria-label="Increase">${svg('plus')}</button>
      </span>`;
  }

  document.addEventListener('click', (event) => {
    const button = event.target.closest('.stepper [data-step]');
    const box = button?.parentElement.querySelector('input[type="number"]');
    if (!box || box.disabled) {
      return;
    }

    if (button.dataset.step === 'up') {
      box.stepUp();
    } else {
      box.stepDown();
    }
    // like typing, so whoever listens hears of it
    box.dispatchEvent(new Event('input', { bubbles: true }));
    box.dispatchEvent(new Event('change', { bubbles: true }));
  });

  R.stepper = stepper;
})();
