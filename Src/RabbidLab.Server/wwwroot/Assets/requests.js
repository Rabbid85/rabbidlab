// Reads and changes over the API. A change carries the header the server wants, and a session that ended leads to the sign-in page.
(() => {
  const R = window.RabbidLab;
  const PREVIEW = 'rabbidlab.preview';
  const HEADERS = { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/json', Accept: 'application/json' };
  const READ = { Accept: 'application/json' };

  // whom this tab is previewing as, empty is nobody
  const previewing = sessionStorage.getItem(PREVIEW) || '';
  const previewHeaders = previewing ? { 'X-Rabbid-Lab-Preview': encodeURIComponent(previewing) } : {};

  function previewAs(id, hash = '') {
    if (id) {
      sessionStorage.setItem(PREVIEW, id);
    } else {
      sessionStorage.removeItem(PREVIEW);
    }
    if (hash) {
      history.replaceState(null, '', hash);
    }
    location.reload();
  }

  // in a preview every request of every script says so
  if (previewing) {
    const ask = window.fetch.bind(window);
    window.fetch = async (url, options = {}) => {
      const response = await ask(url, { ...options, headers: { ...options.headers, ...previewHeaders } });
      if (response.headers.get('X-Rabbid-Lab-Preview') !== 'ended') {
        return response;
      }

      previewAs('');
      return new Promise(() => {});
    };
  }

  const fetchQuietly = window.fetch.bind(window);
  let waiting = 0;

  // held: a long poll, the opening page doesn't wait for those
  async function request(url, options = {}) {
    if (!options.held) {
      waiting += 1;
    }

    let response;
    try {
      response = await fetchQuietly(url, options);
    } catch (error) {
      if (error.name !== 'AbortError') {
        R.connection.check();
      }
      throw error;
    } finally {
      if (!options.held) {
        waiting -= 1;
      }
    }

    if (response.status === 401) {
      R.session.end();
      throw new Error('Signed out');
    }
    return response;
  }

  function failure(response, answer) {
    const error = new Error(answer.error || response.statusText || `Server returned HTTP ${response.status}.`);
    return Object.assign(error, { answer });
  }

  async function send(path, body, isConfirmed = false) {
    const response = await request(path, { method: 'POST', headers: HEADERS, body: JSON.stringify(body || {}) });
    const answer = await response.json().catch(() => ({}));

    // some changes want a code first, then it goes once more
    if (response.status === 403 && answer.confirm && !isConfirmed) {
      await R.askConfirm(answer.confirm);
      return send(path, body, true);
    }
    if (!response.ok) {
      throw failure(response, answer);
    }
    return answer;
  }

  async function get(path, { held = false } = {}) {
    const response = await request(path, { headers: READ, held });
    const answer = await response.json().catch(() => ({}));
    if (!response.ok) {
      throw failure(response, answer);
    }
    R.opening.hear(path, answer);

    // a list Active Directory cut short says so in a header
    if (Array.isArray(answer)) {
      answer.more = response.headers.get('X-More') === 'true';
    }
    return answer;
  }

  // a read two pages share, asked again once the last answer is older than maxAge
  const kept = new Map();

  function keep(path, maxAge = 0) {
    const last = kept.get(path);
    if (last && Date.now() - last.at < maxAge) {
      return last.answer;
    }

    const answer = get(path);
    kept.set(path, { at: Date.now(), answer });
    answer.catch(() => {
      if (kept.get(path)?.answer === answer) {
        kept.delete(path);
      }
    });
    return answer;
  }

  function forget() {
    kept.clear();
  }

  // reads for pages nobody opened yet, so they aren't empty when somebody does
  let aheadReads = [];

  function ahead(read) {
    aheadReads.push(read);
  }

  function readAhead() {
    const reads = aheadReads;
    aheadReads = [];
    for (const read of reads) {
      // the page reads it again when it's opened and says what's wrong
      read().catch(() => {});
    }
  }

  Object.assign(R, {
    previewing,
    previewHeaders,
    previewAs,
    send,
    get,
    keep,
    forget,
    ahead,
    requests: {
      HEADERS,
      READ,
      request,
      fetchQuietly,
      readAhead,
      isWaiting: () => waiting > 0,
    },
  });
})();
