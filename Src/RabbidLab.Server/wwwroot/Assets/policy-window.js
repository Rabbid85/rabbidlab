// Devices, the window for a new device policy and for renaming one
(() => {
  const R = window.RabbidLab;
  const { $, esc, send, toast, say, options, policies } = R;

  const dialog = $('pol-dialog');
  let renaming = null;

  function update() {
    const name = $('pol-name').value.trim();
    const isTaken = policies.list().some((policy) => policy.id !== renaming?.id && R.sameText(policy.name, name));
    const source = renaming ? null : policies.find($('pol-from').value);

    $('pol-save').disabled = !name || isTaken || !(renaming || source);
    say('pol-problem', isTaken ? `A policy named ${name} already exists.` : '');

    const facts = source ? policies.summary(source) : [];
    $('pol-facts').innerHTML = facts.map(([label, value]) => `
      <li>
        <b>${esc(label)}</b>
        <span>${esc(value)}</span>
      </li>`).join('');
  }

  function open(policy, copyOf = '') {
    renaming = policy;

    $('pol-title').textContent = policy ? `Rename ${policy.name}` : 'New policy';
    $('pol-lead').textContent = policy
      ? 'Only its name changes. What it sets and the groups that use it stay as they are.'
      : 'It starts as a copy. No group uses it until you give it to one.';
    $('pol-save').textContent = policy ? 'Save' : 'Create policy';
    $('pol-name').value = policy?.name || '';
    $('pol-from').innerHTML = options(policies.visible().map(({ id, name }) => [id, name]), copyOf);
    $('pol-from').hidden = !!policy;
    $('pol-from-label').hidden = !!policy;

    update();
    dialog.showModal();
    $('pol-name').focus();
  }

  async function add(copyOf) {
    if (!policies.isRead()) {
      await policies.reload();
    }
    if (!policies.canMake()) {
      const why = 'That takes View and edit for new policies, set on the role in Roles and people.';
      toast('Your roles cannot make device policies.', why, { tone: 'warn' });
      return;
    }
    open(null, copyOf);
  }

  async function save() {
    const name = $('pol-name').value.trim();

    R.doing($('pol-save'), 'Saving');
    try {
      if (renaming) {
        await send(`/api/devices/policies/${encodeURIComponent(renaming.id)}`, { name });
        dialog.close();
        toast(`${renaming.name} is now ${name}.`);
        await policies.reload();
      } else {
        const made = await send('/api/devices/policies', { name, from: $('pol-from').value });
        dialog.close();
        toast(`${name} was made.`, 'No computer uses it yet. Give it to a group under The policy each group uses.');
        await policies.reload();
        policies.show(made.id);
      }
    } catch (error) {
      say('pol-problem', error.message);
    }
    R.doing($('pol-save'));
  }

  dialog.addEventListener('input', update);
  $('pol-cancel').addEventListener('click', () => dialog.close());
  $('pol-save').addEventListener('click', save);
  $('pol-name').addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && !$('pol-save').disabled) {
      save();
    }
  });

  R.policies.add = add;
  R.policies.rename = (policy) => open(policy);
  // New at the top copies the policy that's open
  R.devices.hooks.addPolicy = () => add(policies.openId());
})();
