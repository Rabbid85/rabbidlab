// Devices, the tabs other scripts add to a computer's panel
(() => {
  const D = window.RabbidLab.devices;

  const ORDER = ['activity', 'jobs', 'accounts', 'printers', 'gp', 'notes', 'tools'];
  const tabs = [];

  // key, label, can and draw. count, opened, inventory and left if it needs them
  D.addTab = (tab) => {
    tabs.push(tab);
    tabs.sort((a, b) => ORDER.indexOf(a.key) - ORDER.indexOf(b.key));
  };

  D.hooks.seatTabs = (computer) => tabs
    .filter((tab) => tab.can(computer))
    .map((tab) => [tab.key, tab.label, tab.count ? tab.count(computer) : '']);

  D.hooks.seatPane = (computer, key) => {
    for (const tab of tabs) {
      if (tab.key !== key) {
        tab.left?.();
      }
    }

    const open = tabs.find((tab) => tab.key === key && tab.can(computer));
    return open ? open.draw(computer) : null;
  };

  D.hooks.seatOpened = (computer) => {
    for (const tab of tabs) {
      tab.opened?.(computer);
    }
  };

  // the panel reads the inventory anyway, so a tab gets its count from it before it's opened
  D.hooks.seatInventory = (computer, answer) => {
    for (const tab of tabs) {
      tab.inventory?.(computer, answer?.inventory);
    }
  };
})();
