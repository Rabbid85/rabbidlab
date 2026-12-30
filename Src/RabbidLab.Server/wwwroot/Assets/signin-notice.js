// the risk notice: when the page opens, or after the password for an account that hasn't accepted it
(() => {
  const {
    $, tryStorage, acceptNoticeHere, send, unreachable, enter, element, icon,
  } = window.RabbidLabSignIn;

  // { wording, prints }, before that it was the wording alone
  const ACCEPTED = 'rabbidlab.notice';

  let shown = null;
  // only there after the password
  let ticket = '';
  let reason = { note: '', changed: [], isUpdate: false };

  function acceptedBefore() {
    const kept = tryStorage(() => localStorage.getItem(ACCEPTED)) || '';
    if (!kept.startsWith('{')) {
      return { wording: kept, prints: [] };
    }

    try {
      const { wording, prints } = JSON.parse(kept);
      return {
        wording: String(wording || ''),
        prints: Array.isArray(prints) ? prints : [],
      };
    } catch {
      return { wording: '', prints: [] };
    }
  }

  function keepAccepted() {
    const { wording, sections } = shown;
    const prints = sections.map((section) => section.print);
    tryStorage(() => localStorage.setItem(ACCEPTED, JSON.stringify({ wording, prints })));
    acceptNoticeHere(wording);
  }

  function changedSections(notice, prints) {
    // nothing to compare with from an old version of this page
    if (!prints.length) {
      return [];
    }
    return notice.sections.flatMap((section, index) => (prints.includes(section.print) ? [] : [index]));
  }

  function updateNote(changed) {
    const marked = changed.length ? 'The changed sections are marked. ' : '';
    return `This notice has changed. ${marked}Read it to the end and accept it again to keep using Rabbid Lab.`;
  }

  // the page only knows this browser, after the password the server knows the account
  function reasonFor(notice) {
    if (ticket) {
      const isUpdate = !!notice.before;
      const changed = notice.changed || [];
      const first = 'This account hasn\'t accepted this notice yet. Every account accepts it once, before its first sign-in.';
      return { note: isUpdate ? updateNote(changed) : first, changed, isUpdate };
    }

    const { wording, prints } = acceptedBefore();
    const isUpdate = !!wording;
    const changed = changedSections(notice, prints);
    return { note: isUpdate ? updateNote(changed) : '', changed, isUpdate };
  }

  // the same place and size as the card it covers
  function place() {
    const card = document.querySelector('.signin-card').getBoundingClientRect();
    const height = Math.max(card.height, Math.min(440, innerHeight - 24));
    const box = {
      x: card.left,
      y: Math.max(12, Math.min(card.top, innerHeight - height - 12)),
      w: card.width,
      h: height,
    };
    for (const [side, size] of Object.entries(box)) {
      $('rn').style.setProperty(`--rn-${side}`, `${Math.round(size)}px`);
    }
  }

  function wakeTick() {
    $('rn-accept').disabled = false;
    $('rn-tick').classList.remove('off');
    $('rn-tick-text').textContent = 'I understand and accept the risk';
  }

  // the line they read at goes down while they scroll, or the last short sections would never count
  function drawProgress() {
    const page = $('rn-doc');
    const furthest = page.scrollHeight - page.clientHeight;
    const share = furthest > 2 ? Math.min(1, page.scrollTop / furthest) : 1;
    const box = page.getBoundingClientRect();
    const line = box.top + share * box.height;

    const tops = [...page.querySelectorAll('.rn-sec')].map((section) => section.getBoundingClientRect().top);
    const current = Math.max(0, tops.findLastIndex((top) => top <= line));
    const isAtEnd = share > 0.98;
    const read = isAtEnd ? tops.length : current;

    [...$('rn-list').children].forEach((item, index) => {
      item.classList.toggle('read', index < read);
      item.classList.toggle('at', index === current);
    });
    $('rn-count').textContent = `${read} of ${tops.length} read`;

    if (isAtEnd && $('rn-accept').disabled) {
      wakeTick();
    }
  }

  function sectionText(section, index) {
    const isChanged = reason.changed.includes(index);
    const heading = element('h3', `${index + 1}. ${section.heading}`);
    if (isChanged) {
      heading.append(element('em', 'Changed', 'rn-tag'));
    }

    const made = element('section', '', isChanged ? 'rn-sec changed' : 'rn-sec');
    made.append(heading, element('p', section.text));
    return made;
  }

  function sectionLink(section, index) {
    const button = element('button', '');
    button.type = 'button';
    button.dataset.section = String(index);
    button.insertAdjacentHTML('beforeend', `<i>${icon('check')}</i>`);
    button.append(element('span', section.heading));

    const item = document.createElement('li');
    item.append(button);
    return item;
  }

  function noteLine() {
    const line = element('p', '', 'rn-note');
    line.insertAdjacentHTML('beforeend', icon('info'));
    line.append(element('span', reason.note));
    return line;
  }

  function endLine() {
    const line = element('p', '', 'rn-end');
    line.insertAdjacentHTML('beforeend', `${icon('check')}You reached the end.`);
    return line;
  }

  function draw() {
    const { title, version, minutes, sections } = shown;
    $('rn-title').textContent = title;
    $('rn-meta').textContent = `Notice version ${version}${reason.isUpdate ? ' · Updated' : ''} · About a ${minutes} minute read`;

    const page = $('rn-doc');
    page.replaceChildren(...sections.map(sectionText), endLine());
    if (reason.note) {
      page.prepend(noteLine());
    }
    $('rn-list').replaceChildren(...sections.map(sectionLink));
  }

  // always unticked again, so the tick and Continue agree
  function resetButtons() {
    $('rn-error').hidden = true;
    $('rn-go').disabled = true;
    $('rn-decline').disabled = false;
    $('rn-accept').checked = false;
    $('rn-accept').disabled = true;
    $('rn-tick').classList.add('off');
    $('rn-tick-text').textContent = 'Scroll to the end to accept';
  }

  function show() {
    draw();
    place();
    resetButtons();
    $('rn').showModal();
    $('rn-doc').scrollTop = 0;
    drawProgress();
    $('rn-doc').focus();
  }

  function openNotice(notice, signInTicket = '') {
    shown = notice;
    ticket = signInTicket;
    reason = reasonFor(notice);
    show();
  }

  function showDeclined(isDeclined) {
    document.body.classList.toggle('declined', isDeclined);
    $('declined-note').hidden = !isDeclined;
  }

  function acceptForThisBrowser() {
    keepAccepted();
    $('rn').close();
    showDeclined(false);
    document.querySelector('form:not([hidden]) input:not([readonly])')?.focus();
  }

  async function acceptForAccount() {
    $('rn-error').hidden = true;
    $('rn-decline').disabled = true;
    const result = await send('/api/signin/notice', { ticket, accept: true }, $('rn-go'));
    if (result?.ok) {
      keepAccepted();
      enter();
      return;
    }

    // the ticket ran out, back to the password
    if (result?.answer?.again) {
      location.reload();
      return;
    }

    $('rn-error').textContent = result ? result.problem : unreachable('select Continue again');
    $('rn-error').hidden = false;
    $('rn-go').disabled = false;
    $('rn-decline').disabled = false;
  }

  function accept() {
    if (ticket) {
      acceptForAccount();
    } else {
      acceptForThisBrowser();
    }
  }

  async function decline() {
    if (!ticket) {
      $('rn').close();
      showDeclined(true);
      return;
    }

    $('rn-go').disabled = true;
    await send('/api/signin/notice', { ticket, accept: false }, $('rn-decline'));
    location.replace('signin.html?declined=1');
  }

  function goToSection(event) {
    const link = event.target.closest('button');
    if (!link) {
      return;
    }

    const page = $('rn-doc');
    const section = page.querySelectorAll('.rn-sec')[Number(link.dataset.section)];
    page.scrollTo({ top: section.offsetTop - page.offsetTop - 6, behavior: 'smooth' });
  }

  // when the page opens, unless this browser accepted these words before
  function offerNotice(notice, wasDeclined) {
    shown = notice;
    if (wasDeclined) {
      showDeclined(true);
    } else if (acceptedBefore().wording !== notice.wording) {
      openNotice(notice);
    }
  }

  function startNotice() {
    $('rn-doc').addEventListener('scroll', drawProgress, { passive: true });
    $('rn-list').addEventListener('click', goToSection);
    $('rn-go').addEventListener('click', accept);
    $('rn-decline').addEventListener('click', decline);
    $('declined-read').addEventListener('click', show);
    $('rn-accept').addEventListener('change', () => {
      $('rn-go').disabled = !$('rn-accept').checked;
    });

    // Esc is no answer
    $('rn').addEventListener('cancel', (event) => event.preventDefault());
    window.addEventListener('resize', () => {
      if ($('rn').open) {
        place();
        drawProgress();
      }
    });
  }

  Object.assign(window.RabbidLabSignIn, { startNotice, openNotice, offerNotice });
})();
