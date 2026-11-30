const assert = require('node:assert/strict');
const { activateFileTemplates, templates, render, validateName, validateNamespace } = require('../client/file-templates');

assert.equal(templates.length, 7);
assert.equal(validateName('MyView'), undefined);
for (const name of ['', '../View', 'View.bui', 'class', 'A/B', '1View']) assert.ok(validateName(name));
assert.equal(validateNamespace('MyApp.Views'), undefined);
for (const name of ['', 'MyApp.', 'MyApp..Views', 'namespace.Views']) assert.ok(validateNamespace(name));
for (const template of templates) {
  const files = render(template, 'Example', 'MyApp.Views');
  assert.equal(files.length, template.id.endsWith('-code') || template.id === 'themes' ? 2 : 1);
  for (const file of files) {
    assert.ok(!file.text.includes('__NAME__') && !file.text.includes('__NAMESPACE__'));
    assert.ok(file.text.includes('MyApp.Views'));
  }
}

async function scenario({ collision, cancel, templateIndex = 2 } = {}) {
  let command, applied = false, opened = false, saved = 0;
  const errors = [], operations = [];
  let input = 0;
  const vscode = {
    commands: { registerCommand: (_, handler) => { command = handler; return { dispose() {} }; } },
    FileType: { Directory: 2 },
    Uri: { joinPath: (base, name) => base + '/' + name },
    Position: class {},
    WorkspaceEdit: class {
      createFile(uri, options) { operations.push({ uri, options }); }
      insert(uri, _, text) { operations.push({ uri, text }); }
    },
    workspace: {
      fs: { stat: async uri => {
        if (uri === '/target') return { type: 2 };
        if (uri.endsWith(collision || 'never')) return { type: 1 };
        throw Object.assign(new Error('missing'), { code: 'FileNotFound' });
      } },
      applyEdit: async () => { applied = true; return true; },
      openTextDocument: async () => ({ save: async () => { saved++; return true; } }),
    },
    window: {
      showQuickPick: async () => cancel === 'kind' ? undefined : templates[templateIndex],
      showInputBox: async () => { input++; return cancel === (input === 1 ? 'name' : 'namespace') ? undefined : input === 1 ? 'Demo' : 'App.Views'; },
      showTextDocument: async () => { opened = true; },
      showErrorMessage: message => errors.push(message),
    },
  };
  activateFileTemplates(vscode, { subscriptions: [] });
  await command('/target');
  return { applied, opened, saved, errors, operations };
}
(async () => {
  const success = await scenario();
  assert.ok(success.applied && success.opened);
  assert.equal(success.saved, 2);
  assert.equal(success.errors.length, 0);
  assert.deepEqual(success.operations.filter(x => x.options).map(x => x.uri), ['/target/Demo.bui', '/target/Demo.bui.cs']);
  assert.ok(success.operations.filter(x => x.options).every(x => x.options.overwrite === false));
  for (const collision of ['Demo.bui', 'Demo.bui.cs']) {
    const result = await scenario({ collision });
    assert.equal(result.applied, false);
    assert.match(result.errors[0], /already exists/);
  }
  const theme = await scenario({ templateIndex: 6 });
  assert.deepEqual(theme.operations.filter(x => x.options).map(x => x.uri), ['/target/Demo.bss', '/target/DemoTemplate.bui']);
  const themeCollision = await scenario({ templateIndex: 6, collision: 'DemoTemplate.bui' });
  assert.equal(themeCollision.applied, false);
  assert.match(themeCollision.errors[0], /already exists/);
  for (const cancel of ['kind', 'name', 'namespace']) {
    const result = await scenario({ cancel });
    assert.equal(result.applied, false);
    assert.equal(result.errors.length, 0);
  }
  console.log('File templates: seven kinds, rendering, paired creation, collisions and cancellation passed.');
})().catch(error => { console.error(error); process.exitCode = 1; });
