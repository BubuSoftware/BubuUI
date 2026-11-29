package com.bubuui.rider;

import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.startup.StartupActivity;
import org.jetbrains.annotations.NotNull;

/** Register before the first debug session creates Rider's cached file-type filter. */
public final class BubuUiHotReloadStartupActivity implements StartupActivity.DumbAware {
    @Override
    public void runActivity(@NotNull Project project) {
        ApplicationManager.getApplication().getService(BubuUiHotReloadSupport.class).register();
    }
}
