package com.bubuui.rider;

import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.jetbrains.rider.debugger.access.RiderEncWritingAccessProvider;
import org.jetbrains.annotations.NotNull;

/** Admit templates to the actual EnC session, independently of the Hot Reload widget. */
public final class BubuUiEncWritingAccessProvider extends RiderEncWritingAccessProvider {
    public BubuUiEncWritingAccessProvider(@NotNull Project project) {
        super(project);
    }

    @Override
    public boolean isSupportedFile(@NotNull VirtualFile file) {
        // Stylesheets still need a runtime style-registry refresh; do not advertise them.
        return file.getFileType() == BubuUiFileType.INSTANCE;
    }
}
