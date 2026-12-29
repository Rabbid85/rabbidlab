// New group, and New computer for one that hasn't joined the domain yet
(() => {
  const R = window.RabbidLab;
  const { $, say, directory } = R;

  // --- New group ---
  async function openGroup() {
    const { state } = directory.info;
    $('grp-name').value = '';
    $('grp-about').value = '';
    $('grp-scope').value = 'global';
    R.press($('grp-type'), 'type', 'security');
    $('group-lead').textContent = `Created in ${state.domain} as ${state.account}.`;
    say('grp-problem', '');

    await directory.fillPlaces($('grp-ou'), state.newGroups || state.newUsers, 'grp-problem');
    $('group-dialog').showModal();
    $('grp-name').focus();
  }

  async function createGroup() {
    R.doing($('grp-go'), 'Creating');
    try {
      const group = await R.send('/api/ad/groups', {
        name: $('grp-name').value,
        description: $('grp-about').value,
        ou: $('grp-ou').value,
        scope: $('grp-scope').value,
        security: $('grp-type').querySelector('[aria-pressed="true"]').dataset.type === 'security',
      });
      $('group-dialog').close();
      say('dir-note', `${group.name} created. Open the group to add members.`);
      directory.created('groups');
    } catch (error) {
      say('grp-problem', error.message);
    } finally {
      R.doing($('grp-go'));
    }
  }

  $('grp-type').addEventListener('click', (event) => {
    const button = event.target.closest('[data-type]');
    if (button) {
      R.press($('grp-type'), 'type', button.dataset.type);
    }
  });
  $('grp-go').addEventListener('click', createGroup);
  $('grp-cancel').addEventListener('click', () => $('group-dialog').close());

  // --- New computer ---
  async function openComputer() {
    const { state } = directory.info;
    $('pcnew-name').value = '';
    $('pcnew-about').value = '';
    $('pcnew-lead').textContent =
      `Created in ${state.domain} as ${state.account}. A computer with this name can then join the domain.`;
    say('pcnew-problem', '');

    await directory.fillPlaces($('pcnew-ou'), state.newComputers, 'pcnew-problem');
    $('pcnew-dialog').showModal();
    $('pcnew-name').focus();
  }

  async function createComputer() {
    R.doing($('pcnew-go'), 'Creating');
    try {
      const computer = await R.send('/api/ad/computers', {
        name: $('pcnew-name').value,
        description: $('pcnew-about').value,
        ou: $('pcnew-ou').value,
      });
      $('pcnew-dialog').close();
      R.toast(
        `Computer account ${computer.name} created.`,
        `A computer named ${computer.name} can now join the domain using this account.`,
      );
      directory.created('computers');
    } catch (error) {
      say('pcnew-problem', error.message);
    } finally {
      R.doing($('pcnew-go'));
    }
  }

  $('pcnew-go').addEventListener('click', createComputer);
  $('pcnew-cancel').addEventListener('click', () => $('pcnew-dialog').close());

  R.newGroup = { openGroup, openComputer };
})();
