// Undoing changes in Active Directory, with the flask over the part they're shown in. Pages with changes listen for rabbidlab:undone.
(() => {
  const R = window.RabbidLab;
  const { busy, send, toast } = R;

  async function askServer(ids) {
    if (ids.length === 1) {
      const { said } = await send(`/api/changes/${encodeURIComponent(ids[0])}/undo`);
      return { said, done: ids, problem: '' };
    }

    const { said, results } = await send('/api/changes/undo', { ids });
    return {
      said,
      done: results.filter((result) => result.ok).map((result) => result.id),
      problem: results.find((result) => !result.ok)?.error || '',
    };
  }

  function sayResult({ said, done, problem }, count, tell) {
    if (!problem) {
      tell('Undo completed.', said || '');
      return;
    }
    const title = done.length ? `Undid ${done.length} of ${count} changes.` : 'Could not undo the changes.';
    tell(title, problem, { tone: 'warn' });
  }

  function sayProblem(error, count, { tell, clear }) {
    if (error.cancelled) {
      clear();
      return;
    }
    tell(count === 1 ? 'Could not undo the change.' : 'Could not undo the changes.', error.message, { tone: 'warn' });
  }

  // one id or several, null when nothing was undone. tell and clear are for a window that says it itself
  async function undo(changes, { host = null, tell = toast, clear = R.toasts.closeWorking } = {}) {
    const ids = [...new Set([changes].flat().filter(Boolean))];
    if (!ids.length) {
      return null;
    }

    const { panel } = R;
    const cover = host || (panel.el.open && !panel.tucked ? panel.body : null);
    const words = ids.length === 1 ? 'Undoing the change.' : `Undoing ${ids.length} changes.`;
    tell(words, '', { stay: true });
    if (cover) {
      busy(cover, words);
    }

    let result = null;
    try {
      result = await askServer(ids);
      sayResult(result, ids.length, tell);
    } catch (error) {
      sayProblem(error, ids.length, { tell, clear });
    } finally {
      if (cover) {
        busy(cover, '');
      }
    }

    if (result?.done.length) {
      document.dispatchEvent(new CustomEvent('rabbidlab:undone', { detail: { ids: result.done } }));
    }
    return result;
  }

  R.undo = undo;
})();
