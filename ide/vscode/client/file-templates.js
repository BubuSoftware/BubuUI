const fs = require('fs');
const path = require('path');
const catalog = require('../templates/catalog.json');
const keywords = new Set(catalog.keywords.split(' '));

function validIdentifier(value) {
  return /^[A-Za-z_][A-Za-z0-9_]*$/.test(value) && !keywords.has(value);
}
function validateName(value) {
  return validIdentifier(value) ? undefined : 'Enter a C# type name without an extension (letters, digits, underscore; no keyword).';
}
function validateNamespace(value) {
  return value.split('.').every(validIdentifier) ? undefined : 'Enter a namespace such as MyApp.Views (no empty segments or keywords).';
}
function render(template, name, namespace) {
  if (validateName(name) || validateNamespace(namespace)) throw new Error('Invalid type name or namespace.');
  return template.files.map(file => ({
    name: name + file.suffix,
    text: fs.readFileSync(path.join(__dirname, '../templates', file.source), 'utf8')
      .replaceAll('__NAME__', name).replaceAll('__NAMESPACE__', namespace),
  }));
}

function activateFileTemplates(vscode, context) {
  context.subscriptions.push(vscode.commands.registerCommand('bubuui.newFile', async (directory) => {
    try {
      if (directory) {
        const info = await vscode.workspace.fs.stat(directory);
        if (!(info.type & vscode.FileType.Directory)) directory = vscode.Uri.joinPath(directory, '..');
      } else {
        const selected = await vscode.window.showOpenDialog({ canSelectFiles: false, canSelectFolders: true,
          canSelectMany: false, openLabel: 'Create BubuUI file here',
          defaultUri: vscode.workspace.workspaceFolders?.[0]?.uri });
        if (!selected?.length) return;
        directory = selected[0];
      }
      const template = await vscode.window.showQuickPick(catalog.templates, { title: 'New BubuUI File', matchOnDescription: true });
      if (!template) return;
      const name = await vscode.window.showInputBox({ title: template.label, prompt: 'Type name (without extension)',
        value: template.defaultName, validateInput: validateName });
      if (name === undefined) return;
      const namespace = await vscode.window.showInputBox({ title: 'Namespace', prompt: 'Namespace for all generated files',
        value: context.workspaceState?.get('bubuui.templateNamespace', 'MyApp') || 'MyApp', validateInput: validateNamespace });
      if (namespace === undefined) return;
      const files = render(template, name, namespace);
      // Check every destination before the edit, including the companion .cs file.
      for (const file of files) {
        try {
          await vscode.workspace.fs.stat(vscode.Uri.joinPath(directory, file.name));
        } catch (error) {
          if (error.code === 'FileNotFound') continue;
          throw error;
        }
        throw new Error(`${file.name} already exists. Choose another name.`);
      }
      const edit = new vscode.WorkspaceEdit();
      for (const file of files) {
        const uri = vscode.Uri.joinPath(directory, file.name);
        edit.createFile(uri, { overwrite: false, ignoreIfExists: false });
        edit.insert(uri, new vscode.Position(0, 0), file.text);
      }
      if (!await vscode.workspace.applyEdit(edit)) throw new Error('Could not create the template files.');
      for (const file of files) {
        const document = await vscode.workspace.openTextDocument(vscode.Uri.joinPath(directory, file.name));
        if (!await document.save()) throw new Error(`Could not save ${file.name}.`);
      }
      await context.workspaceState?.update('bubuui.templateNamespace', namespace);
      await vscode.window.showTextDocument(await vscode.workspace.openTextDocument(vscode.Uri.joinPath(directory, files[0].name)));
    } catch (error) {
      vscode.window.showErrorMessage(`BubuUI: ${error.message}`);
    }
  }));
}
module.exports = { activateFileTemplates, render, validateName, validateNamespace, templates: catalog.templates };
