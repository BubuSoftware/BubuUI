package com.bubuui.rider;

import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.ActionUpdateThread;
import com.intellij.openapi.actionSystem.CommonDataKeys;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.fileEditor.FileEditorManager;
import com.intellij.openapi.project.DumbAwareAction;
import com.intellij.openapi.ui.InputValidator;
import com.intellij.openapi.ui.Messages;
import com.intellij.openapi.vfs.VirtualFile;
import org.jetbrains.annotations.NotNull;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.function.Predicate;

/** Works in Rider's solution tree as well as the ordinary project view. */
public final class BubuUiNewFileAction extends DumbAwareAction {
    @Override public @NotNull ActionUpdateThread getActionUpdateThread() { return ActionUpdateThread.BGT; }
    @Override public void actionPerformed(@NotNull AnActionEvent event) {
        var project = event.getProject();
        VirtualFile selected = event.getData(CommonDataKeys.VIRTUAL_FILE);
        if (project == null || selected == null) return;
        VirtualFile directory = selected.isDirectory() ? selected : selected.getParent();
        if (directory == null || !directory.isWritable()) return;
        try {
            var catalog = BubuUiFileTemplates.catalog();
            var labels = catalog.templates().stream().map(BubuUiFileTemplates.Template::label).toArray(String[]::new);
            int index = Messages.showChooseDialog(project, "Choose a file template", "New BubuUI File",
                    Messages.getQuestionIcon(), labels, labels[0]);
            if (index < 0) return;
            var template = catalog.templates().get(index);
            String name = Messages.showInputDialog(project, "Type name (without extension)", template.label(),
                    Messages.getQuestionIcon(), template.defaultName(), validator(value -> BubuUiFileTemplates.validIdentifier(value, catalog)));
            if (name == null) return;
            String namespace = Messages.showInputDialog(project, "Namespace for all generated files", "Namespace",
                    Messages.getQuestionIcon(), "MyApp", validator(value -> BubuUiFileTemplates.validNamespace(value, catalog)));
            if (namespace == null) return;
            var outputs = BubuUiFileTemplates.render(template, name, namespace);
            var created = new ArrayList<VirtualFile>();
            WriteCommandAction.writeCommandAction(project).withName("Create " + template.label()).run(() -> {
                // Validate every destination before writing either half of a paired template.
                for (var output : outputs)
                    if (directory.findChild(output.name()) != null)
                        throw new java.io.IOException(output.name() + " already exists. Choose another name.");
                try {
                    for (var output : outputs) {
                        var file = directory.createChildData(this, output.name());
                        created.add(file);
                        file.setBinaryContent(output.text().getBytes(StandardCharsets.UTF_8));
                    }
                } catch (java.io.IOException error) {
                    for (var file : created) {
                        try { file.delete(this); } catch (java.io.IOException cleanup) { error.addSuppressed(cleanup); }
                    }
                    throw error;
                }
            });
            FileEditorManager.getInstance(project).openFile(created.getFirst(), true);
        } catch (Exception error) {
            Messages.showErrorDialog(project, error.getMessage() == null ? error.toString() : error.getMessage(), "BubuUI");
        }
    }
    private static InputValidator validator(Predicate<String> predicate) {
        return new InputValidator() {
            @Override public boolean checkInput(String text) { return predicate.test(text); }
            @Override public boolean canClose(String text) { return predicate.test(text); }
        };
    }
    @Override public void update(@NotNull AnActionEvent event) {
        var file = event.getData(CommonDataKeys.VIRTUAL_FILE);
        event.getPresentation().setEnabledAndVisible(event.getProject() != null && file != null && file.isInLocalFileSystem());
    }
}
