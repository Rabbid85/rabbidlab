// The theme, picked in this browser or the lab's. Dark is the style sheets as they are, the others come from themes.css.
(() => {
  const KEY = 'rabbidlab.theme';
  // name and label, then what its tile in Settings is drawn in: the page, the side and a card
  const THEMES = [
    ['system', 'System'],
    ['dark', 'Dark', '#0B0C14', '#0D0E17', '#1A1C28'],
    ['light', 'Light', '#EFEFF3', '#E4E6EC', '#FFFFFF'],
    ['carbon', 'Carbon', '#1B1B1B', '#1E1E1E', '#333333'],
    ['mocha', 'Mocha', '#201B17', '#231D19', '#3D342D'],
    ['slate', 'Slate', '#171B20', '#191E24', '#2C333D'],
  ];
  const windowsLight = matchMedia('(prefers-color-scheme: light)');

  let mine = readMine(); // null follows the lab's
  let picked = mine || labTheme();

  function isTheme(name) {
    return THEMES.some(([each]) => each === name);
  }

  function readMine() {
    try {
      const name = localStorage.getItem(KEY);
      return isTheme(name) ? name : null;
    } catch {
      return null;
    }
  }

  function storeMine() {
    try {
      if (mine) {
        localStorage.setItem(KEY, mine);
      } else {
        localStorage.removeItem(KEY);
      }
    } catch {
      // this visit only
    }
  }

  function labTheme() {
    const name = window.RabbidLabBrand.now.look?.theme;
    return isTheme(name) ? name : 'dark';
  }

  // System is what Windows is set to
  function shownTheme() {
    if (picked !== 'system') {
      return picked;
    }
    return windowsLight.matches ? 'light' : 'dark';
  }

  function show() {
    const name = shownTheme();
    if (name === 'dark') {
      delete document.documentElement.dataset.theme;
    } else {
      document.documentElement.dataset.theme = name;
    }

    // a phone's browser bars take the page's color
    const [, , pageColor] = THEMES.find(([each]) => each === name);
    document.querySelector('meta[name="theme-color"]').content = pageColor;
    window.dispatchEvent(new Event('rabbidlab:theme'));
  }

  function set(name) {
    mine = isTheme(name) ? name : 'dark';
    picked = mine;
    storeMine();
    show();
  }

  function follow() {
    mine = null;
    picked = labTheme();
    storeMine();
    show();
  }

  windowsLight.addEventListener('change', () => {
    if (picked === 'system') {
      show();
    }
  });
  window.addEventListener('rabbidlab:brand', () => {
    if (!mine && picked !== labTheme()) {
      picked = labTheme();
      show();
    }
  });

  show();

  window.RabbidLabTheme = {
    THEMES,
    set,
    follow,
    get picked() {
      return picked;
    },
    get shown() {
      return shownTheme();
    },
    get mine() {
      return !!mine;
    },
  };
})();
