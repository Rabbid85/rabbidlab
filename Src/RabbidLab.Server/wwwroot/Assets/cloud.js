// Microsoft cloud: the connection and the lists read so far. The pages, the Connect card and the side panel all use these
(() => {
  const R = window.RabbidLab;
  const { get, has } = R;

  const lists = {}; // path -> { rows, at } or { error }
  const reading = {}; // path -> the read under way

  const cloud = {
    lists,
    reading,
    services: {}, // entra, exchange, m365 and azure, each from its own file
    connection: null, // the answer of /api/cloud
    problem: '',
    isConnected: () => Boolean(cloud.connection?.connected),
    isConnecting: () => cloud.connection?.connecting?.finished === false,
    canView: () => has('cloud.view'),
  };

  cloud.rowsOf = (list) => lists[list.path]?.rows || [];
  cloud.keyOf = (row) => row.id || '';
  cloud.findRow = (list, key) => cloud.rowsOf(list).find((row) => cloud.keyOf(row) === key);

  // empty when some other page is open
  cloud.openService = () => (R.where()[0] in cloud.services ? R.where()[0] : '');

  cloud.readConnection = async () => {
    try {
      cloud.connection = await get('/api/cloud');
      cloud.problem = '';
    } catch (error) {
      cloud.problem = error.message;
    }
  };

  cloud.readList = async (path) => {
    try {
      return { rows: await get(path) };
    } catch (error) {
      return { error: error.message };
    }
  };

  async function keepList(path) {
    lists[path] = { ...await cloud.readList(path), at: Date.now() };
    delete reading[path];
    cloud.draw();
  }

  // what the page lists and we don't have yet, again reads all of it and keeps it on screen meanwhile
  cloud.load = (name, again = false) => {
    if (!cloud.isConnected() || !cloud.canView()) {
      return;
    }
    for (const { path } of Object.values(cloud.services[name].lists)) {
      if ((again || !lists[path]) && !reading[path]) {
        reading[path] = keepList(path);
      }
    }
  };

  cloud.forget = () => {
    for (const path of Object.keys(lists)) {
      delete lists[path];
    }
  };

  R.cloud = cloud;
})();
