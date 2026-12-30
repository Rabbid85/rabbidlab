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

  function sayResult({ said, done, problem }, count) {
    if (!problem) {
      toast('Undo completed.', said || '');
      return;
    }
    const title = done.length ? `Undid ${done.length} of ${count} changes.` : 'Could not undo the changes.';
    toast(title, problem, { tone: 'warn' });
  }

  function sayProblem(error, count) {
    if (error.cancelled) {
      R.toasts.closeWorking();
      return;
    }
    toast(count === 1 ? 'Could not undo the change.' : 'Could not undo the changes.', error.message, { tone: 'warn' });
  }

  // one id or several, null when nothing was undone
  async function undo(changes, { host = null } = {}) {
    const ids = [...new Set([changes].flat().filter(Boolean))];
    if (!ids.length) {
      return null;
    }

    const { panel } = R;
    const cover = host || (panel.el.open && !panel.tucked ? panel.body : null);
    const words = ids.length === 1 ? 'Undoing the change.' : `Undoing ${ids.length} changes.`;
    toast(words, '', { stay: true });
    if (cover) {
      busy(cover, words);
    }

    let result = null;
    try {
      result = await askServer(ids);
      sayResult(result, ids.length);
    } catch (error) {
      sayProblem(error, ids.length);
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
