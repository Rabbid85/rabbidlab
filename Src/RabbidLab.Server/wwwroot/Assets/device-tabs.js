// Devices, the tabs other scripts add to a computer's panel
(() => {
  const D = window.RabbidLab.devices;

  const ORDER = ['activity', 'jobs', 'accounts', 'printers', 'gp', 'notes', 'tools'];
  const tabs = [];

  // the open computer's inventory, device-inventory.js reads it
  let answer = null;
  const inventoryOf = (computer) => (answer?.id === computer.id ? answer : null);

  // key, label, can and draw. count, opened and left if it needs them
  // draw and count also get { inventory, error }, null while it's being read
  D.addTab = (tab) => {
    tabs.push(tab);
    tabs.sort((a, b) => ORDER.indexOf(a.key) - ORDER.indexOf(b.key));
  };

  // Summary, under Details, in the order the scripts load
  const cards = [];
  D.addCard = (draw) => cards.push(draw);
  D.hooks.seatCards = (computer) => cards.map((draw) => draw(computer)).join('');

  D.hooks.seatTabs = (computer) => tabs
    .filter((tab) => tab.can(computer))
    .map((tab) => [tab.key, tab.label, tab.count ? tab.count(computer, inventoryOf(computer)) : '']);

  D.hooks.seatPane = (computer, key) => {
    for (const tab of tabs) {
      if (tab.key !== key) {
        tab.left?.();
      }
    }

    const open = tabs.find((tab) => tab.key === key && tab.can(computer));
    return open ? open.draw(computer, inventoryOf(computer)) : null;
  };

  D.hooks.seatOpened = (computer) => {
    for (const tab of tabs) {
      tab.opened?.(computer);
    }
  };

  D.hooks.seatInventory = (computer, { inventory, error }) => {
    answer = { id: computer.id, inventory, error };
  };
})();
