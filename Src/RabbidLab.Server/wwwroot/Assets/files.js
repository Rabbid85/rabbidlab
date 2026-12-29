// Tools, Files: browse, download, upload and change files on the computer
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, toast, sure, panel, muted, when } = R;

  const RECORDED = 'Read as SYSTEM. Every download, upload and change is recorded in the activity log.';
  const FILE_ICON = `
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <path d="M7 3.5h6.5L18 8v12a.5.5 0 0 1-.5.5h-10.5A.5.5 0 0 1 6.5 20V4a.5.5 0 0 1 .5-.5z M13.5 3.5V8H18"
        fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>
    </svg>`;

  // full path to percent, while it's going up or down
  let transfers = new Map();

  const joinPath = (folder, name) => (folder.endsWith('\\') ? folder + name : `${folder}\\${name}`);
  const pathOf = (item) => joinPath(tree.path(), item.name);
  const itemsIn = (folder) => tree.answerFor(folder)?.items || [];
  const itemsHere = () => (tree.path() ? itemsIn(tree.path()).map((item) => ({ ...item, id: item.name })) : []);

  // C:\Users to C:\, and C:\ to the list of drives
  function parentOf(path) {
    const parts = path.split('\\').filter(Boolean);
    parts.pop();
    return parts.length === 1 ? `${parts[0]}\\` : parts.join('\\');
  }

  // --- the list ---
  function nameCell(item) {
    if (!item.dir) {
      return `<span class="files-name">${FILE_ICON}<b class="ell">${esc(item.name)}</b></span>`;
    }
    return `
      <button type="button" class="files-name" data-folder="${esc(item.name)}">
        ${svg('folder')}<b class="ell">${esc(item.name)}</b>
      </button>`;
  }

  function sizeCell(item) {
    const path = pathOf(item);
    if (transfers.has(path)) {
      return `<span class="tools-prog" data-transfer="${esc(path)}"><i><b></b></i><em></em></span>`;
    }
    return `<span class="tools-num">${sizeText(item)}</span>`;
  }

  const sizeText = (item) => (item.dir ? '' : T.size(item.size));

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 220,
      fixed: true,
      // folders first
      get: (item) => `${item.dir ? 0 : 1}${item.name.toLowerCase()}`,
      text: (item) => item.name,
      cell: nameCell,
    },
    {
      key: 'modified',
      label: 'Modified',
      w: 140,
      on: true,
      get: (item) => item.modified,
      cell: (item) => muted(item.modified ? when(item.modified) : ''),
    },
    {
      key: 'size',
      label: 'Size',
      w: 80,
      on: true,
      get: (item) => (item.dir ? -1 : item.size),
      text: sizeText,
      cell: sizeCell,
    },
  ];

  const table = T.rowList({
    key: 'files',
    noun: 'rows',
    sort: { key: 'name', dir: 1 },
    columns: COLUMNS,
    empty: 'This folder is empty.',
    rows: itemsHere,
    redraw: () => tree.draw(),
    openMenu,
    attributes: (item) => (item.hidden || item.system ? ' data-dim' : ''),
  });

  function drawTransfers() {
    for (const cell of panel.body.querySelectorAll('[data-transfer]')) {
      const percent = `${transfers.get(cell.dataset.transfer) || 0}%`;
      cell.querySelector('b').style.setProperty('--p', percent);
      cell.querySelector('em').textContent = percent;
    }
  }

  // --- the tree ---
  function driveLabel(drive) {
    return `${drive.label || (drive.usb ? 'USB drive' : 'Local disk')} (${drive.name})`;
  }

  function branchesOf(path, answer) {
    if (!path) {
      return answer.drives.map((drive) => ({ path: `${drive.name}\\`, label: driveLabel(drive), icon: 'disk' }));
    }
    return answer.items.filter((item) => item.dir).map((folder) => ({
      path: joinPath(path, folder.name),
      label: folder.name,
      icon: 'folder',
      isDim: folder.hidden || folder.system,
    }));
  }

  function driveHtml(drive) {
    return `
      <button type="button" class="files-drive" data-tree-open="${esc(drive.name)}\\">
        ${svg('disk')}
        <span>
          <b>${esc(driveLabel(drive))}</b>
          <small>${T.size(drive.free)} free of ${T.size(drive.size)}</small>
        </span>
      </button>`;
  }

  function draw(path, answer) {
    $('files-new').disabled = !path;
    $('files-upload').disabled = !path;

    if (path) {
      table.draw(itemsHere());
      drawTransfers();
    } else {
      $('tools-list').innerHTML = `<div class="files-drives">${answer.drives.map(driveHtml).join('')}</div>`;
    }
  }

  function foot(answer) {
    if (!answer) {
      return RECORDED;
    }
    const files = answer.items.filter((item) => !item.dir).length;
    const folders = answer.items.length - files;
    const most = answer.more ? ' (the first 5,000)' : '';
    return `${R.count(folders, 'folder')}, ${R.count(files, 'file')}${most}. ${RECORDED}`;
  }

  function pathFrom(typed) {
    if (!typed || typed.toLowerCase() === 'this pc') {
      return '';
    }
    return /^[a-z]:$/i.test(typed) ? `${typed}\\` : typed;
  }

  const tree = T.addTree({
    id: 'files',
    name: 'Files',
    icon: 'folder',
    permission: 'seats.files',
    root: 'This PC',
    upLabel: 'Up one folder',
    pathLabel: 'Path',
    treeLabel: 'Folders',
    buttons: `
      <button type="button" class="small" id="files-new" disabled>${svg('plus')}New folder</button>
      <button type="button" class="small" id="files-upload" disabled>${svg('upload')}Upload</button>
      ${table.button}
      <input type="file" id="files-chosen" multiple hidden>`,
    parentOf,
    branchesOf,
    pathFrom,
    startAt: (answer) => (answer.drives.length ? `${answer.drives[0].name}\\` : ''),
    foot,
    draw,
    opened: () => table.clear(),
    reset: () => {
      transfers = new Map();
    },
    mounted: (pane) => {
      table.mount(pane);
      pane.addEventListener('click', clicked);
      $('files-chosen').addEventListener('change', uploadChosen);
    },
  });

  // --- download ---
  async function download(files) {
    const computer = T.computer();
    const going = transfers;

    for (const { name, path, size } of files) {
      going.set(path, 0);
      tree.draw();
      try {
        const url = computer.url(`files/download?path=${encodeURIComponent(path)}`);
        const parts = await readParts(url, size, (percent) => {
          going.set(path, percent);
          drawTransfers();
        });
        R.saveFile(name, parts);
        toast(`${name} was downloaded from ${computer.name}.`);
      } catch (error) {
        T.failed(`Could not download ${name} from ${computer.name}.`, error);
      }
      going.delete(path);
      tree.draw();
    }
  }

  async function readParts(url, size, progress) {
    const response = await fetch(url, { headers: R.previewHeaders });
    if (!response.ok) {
      const answer = await response.json().catch(() => ({}));
      throw new Error(answer.error || `Server returned HTTP ${response.status}.`);
    }

    const total = Number(response.headers.get('Content-Length') || size);
    const parts = [];
    let received = 0;
    const reader = response.body.getReader();
    for (let part = await reader.read(); !part.done; part = await reader.read()) {
      parts.push(part.value);
      received += part.value.length;
      progress(Math.min(100, Math.floor((received * 100) / total)));
    }

    if (received !== total) {
      throw new Error('The download stopped before the end.');
    }
    return parts;
  }

  // --- upload ---
  // fetch can't say how much has gone up, so it's the old way
  function sendFile(url, file, progress) {
    return new Promise((resolve, reject) => {
      const request = new XMLHttpRequest();
      request.open('POST', url);
      const headers = { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/octet-stream', ...R.previewHeaders };
      for (const [name, value] of Object.entries(headers)) {
        request.setRequestHeader(name, value);
      }

      request.upload.onprogress = ({ loaded, total }) => progress(Math.min(99, Math.floor((loaded * 100) / total)));
      request.onerror = () => reject(new Error('The upload did not reach the server.'));
      request.onload = () => {
        if (request.status < 300) {
          resolve();
          return;
        }
        const answer = readJson(request.responseText);
        const error = new Error(answer.error || `Server returned HTTP ${request.status}.`);
        reject(Object.assign(error, { confirm: answer.confirm }));
      };
      request.send(file);
    });
  }

  function readJson(text) {
    try {
      return JSON.parse(text);
    } catch {
      return {};
    }
  }

  async function sendConfirmed(url, file, progress) {
    try {
      await sendFile(url, file, progress);
    } catch (error) {
      if (!error.confirm) {
        throw error;
      }
      await R.askConfirm(error.confirm);
      await sendFile(url, file, progress);
    }
  }

  async function upload(computer, folder, file) {
    const path = joinPath(folder, file.name);
    const going = transfers;
    const items = computer.isOpen() ? itemsIn(folder) : [];
    const there = items.find((item) => R.sameText(item.name, file.name));
    if (there && !(await askReplace(computer, folder, file.name))) {
      return;
    }

    // in the list right away, with its progress where the size goes
    const shownAs = there ? joinPath(folder, there.name) : path;
    if (!there) {
      items.push({ name: file.name, dir: false, size: file.size, modified: '', hidden: false, system: false });
    }
    going.set(shownAs, 0);
    tree.draw();

    const query = new URLSearchParams({ folder, name: file.name, replace: !!there });
    try {
      await sendConfirmed(computer.url(`files/upload?${query}`), file, (percent) => {
        going.set(shownAs, percent);
        drawTransfers();
      });
      toast(`${file.name} was uploaded to ${folder} on ${computer.name}.`);
    } catch (error) {
      T.failed(`Could not upload ${file.name} to ${computer.name}.`, error);
    }

    going.delete(shownAs);
    await tree.reload(computer, folder);
  }

  function askReplace(computer, folder, name) {
    return new Promise((resolve) => {
      const lead = `It is already in ${folder} on ${computer.name}. The file there is replaced.`;
      sure(`Replace ${name}?`, lead, 'Replace', () => resolve(true));
      $('sure-dialog').addEventListener('close', () => resolve(false), { once: true });
    });
  }

  async function uploadChosen(event) {
    const computer = T.computer();
    const folder = tree.path();
    const files = [...event.target.files];
    event.target.value = '';

    for (const file of files) {
      await upload(computer, folder, file);
    }
  }

  // --- changes ---
  async function change(body, said, name) {
    const computer = T.computer();
    const folder = tree.path();
    try {
      await computer.send('files/do', body);
      toast(said);
    } catch (error) {
      T.failed(`Could not change ${name} on ${computer.name}.`, error);
    }
    tree.reload(computer, folder);
  }

  async function makeFolder() {
    const folder = tree.path();
    const name = await T.askName({
      title: 'New folder',
      lead: `In ${folder} on ${T.computer().name}.`,
      name: 'New folder',
      button: 'Create',
    });
    if (name) {
      change({ what: 'mkdir', path: folder, name }, `${name} was created in ${folder}.`, name);
    }
  }

  async function rename(item) {
    const path = pathOf(item);
    const name = await T.askName({
      title: `Rename ${item.name}`,
      lead: `In ${tree.path()} on ${T.computer().name}.`,
      name: item.name,
      button: 'Rename',
    });
    if (name && name !== item.name) {
      change({ what: 'rename', path, name }, `${item.name} was renamed to ${name}.`, item.name);
    }
  }

  function askDelete(items) {
    const computer = T.computer();
    const folder = tree.path();
    const only = items.length === 1 ? items[0] : null;
    const what = only?.dir ? 'The folder and everything in it are' : 'It is';
    const title = only ? `Delete ${only.name}?` : `Delete ${items.length.toLocaleString()} items?`;
    const lead = `${only ? what : `${T.firstNames(items)}. They are`} deleted from ${computer.name} for good. `
      + 'Nothing goes to the Recycle Bin.';

    sure(title, lead, 'Delete', async () => {
      const { done, problem } = await R.sendEach(items, (item) => (
        computer.send('files/do', { what: 'delete', path: joinPath(folder, item.name) })
      ));
      if (computer.isOpen()) {
        table.clear();
      }
      T.sayDone({ rows: items, done, problem, verb: 'delete', did: 'deleted', noun: 'item', where: `from ${computer.name}` });
      tree.reload(computer, folder);
    });
  }

  // --- menus and clicks ---
  function openMenu(button, items) {
    const only = items.length === 1 ? items[0] : null;
    const files = items.filter((item) => !item.dir);
    const deleteLabel = only ? 'Delete…' : `Delete ${items.length.toLocaleString()} items…`;

    R.actions.open(button, {
      items: [
        ...(only?.dir ? [{ act: 'open', label: 'Open' }] : []),
        { act: 'download', label: 'Download', disabled: !files.length },
        ...(only ? [{ act: 'rename', label: 'Rename…' }] : []),
        { act: 'delete', label: deleteLabel, danger: true },
      ],
      pick: (act) => {
        if (act === 'open') {
          tree.open(pathOf(only));
        } else if (act === 'download') {
          download(files.map((file) => ({ ...file, path: pathOf(file) })));
        } else if (act === 'rename') {
          rename(only);
        } else {
          askDelete(items);
        }
      },
    });
  }

  function clicked(event) {
    const folder = event.target.closest('[data-folder]');
    if (folder) {
      tree.open(joinPath(tree.path(), folder.dataset.folder));
    } else if (event.target.closest('#files-new')) {
      makeFolder();
    } else if (event.target.closest('#files-upload')) {
      $('files-chosen').click();
    }
  }
})();
