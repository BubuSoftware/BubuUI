package com.bubuui.rider;

import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.extensions.ExtensionPoint;
import com.intellij.openapi.fileTypes.FileType;
import com.intellij.openapi.fileTypes.PlainTextFileType;
import com.intellij.openapi.util.Disposer;
import com.intellij.mock.MockVirtualFile;
import com.intellij.testFramework.ParsingTestCase;
import com.jetbrains.rider.debugger.access.RiderDebugWritingAccessProvider;
import com.jetbrains.rider.debugger.access.RiderWritingAccessUtilKt;

public final class BubuUiHotReloadSupportTest extends ParsingTestCase {
    public BubuUiHotReloadSupportTest() { super("", "bui", new BubuUiParserDefinition()); }
    @Override protected String getTestDataPath() { return ""; }

    public interface FileTypeProvider {
        FileType getFileType();
    }

    public void testTemplatesPassRidersActualEncFilterOnlyWithSessionProvider() {
        var area = getProject().getExtensionArea();
        String name = "com.intellij.rider.writingAccessProvider";
        area.registerExtensionPoint(name, RiderDebugWritingAccessProvider.class.getName(), ExtensionPoint.Kind.INTERFACE);
        var lifetime = Disposer.newDisposable();
        try {
            var template = file("MainWindow.bui", BubuUiFileType.INSTANCE);
            // Registering only the widget's file type does not pass this independent gate.
            assertFalse(RiderWritingAccessUtilKt.isSupportedForEncFile(template, getProject()));
            ExtensionPoint<RiderDebugWritingAccessProvider> point = area.getExtensionPoint(name);
            point.registerExtension(new BubuUiEncWritingAccessProvider(getProject()), lifetime);
            assertTrue(RiderWritingAccessUtilKt.isSupportedForEncFile(template, getProject()));
            assertTrue(RiderWritingAccessUtilKt.isSupportedForEncFile(file("Theme.bss", BssFileType.INSTANCE), getProject()));
            assertFalse(RiderWritingAccessUtilKt.isSupportedForEncFile(file("Notes.txt", PlainTextFileType.INSTANCE), getProject()));
            assertFalse(RiderWritingAccessUtilKt.isSupportedForEncFile(file("MainWindow.bui", PlainTextFileType.INSTANCE), getProject()));
            Disposer.dispose(lifetime);
            assertFalse(RiderWritingAccessUtilKt.isSupportedForEncFile(template, getProject()));
        } finally {
            Disposer.dispose(lifetime);
            area.unregisterExtensionPoint(name);
        }
    }

    private static MockVirtualFile file(String name, FileType type) {
        return new MockVirtualFile(name) {
            @Override public FileType getFileType() { return type; }
        };
    }

    public void testProvidersSupportTemplatesAndStylesheets() throws Exception {
        var provider = (FileTypeProvider) BubuUiHotReloadSupport.createProvider(FileTypeProvider.class, BubuUiFileType.INSTANCE);
        assertSame(BubuUiFileType.INSTANCE, provider.getFileType());
        var styles = (FileTypeProvider) BubuUiHotReloadSupport.createProvider(FileTypeProvider.class, BssFileType.INSTANCE);
        assertSame(BssFileType.INSTANCE, styles.getFileType());
    }

    public void testProviderCanBeRegisteredEnumeratedAndDisposed() throws Exception {
        var area = ApplicationManager.getApplication().getExtensionArea();
        String name = "com.bubuui.test.hotReloadFileTypeProvider";
        area.registerExtensionPoint(name, FileTypeProvider.class.getName(), ExtensionPoint.Kind.INTERFACE);
        var lifetime = Disposer.newDisposable();
        try {
            ExtensionPoint<FileTypeProvider> point = area.getExtensionPoint(name);
            var provider = (FileTypeProvider) BubuUiHotReloadSupport.createProvider(FileTypeProvider.class, BubuUiFileType.INSTANCE);
            point.registerExtension(provider, lifetime);
            assertSame(BubuUiFileType.INSTANCE, point.getExtensionList().getFirst().getFileType());
            assertEquals(provider, provider);
            assertFalse(provider.equals(new Object()));
            Disposer.dispose(lifetime);
            assertTrue(point.getExtensionList().isEmpty());
        } finally {
            Disposer.dispose(lifetime);
            area.unregisterExtensionPoint(name);
        }
    }

    public void testOlderRiderWithoutExtensionPointStillStarts() {
        var area = ApplicationManager.getApplication().getExtensionArea();
        if (area.hasExtensionPoint(BubuUiHotReloadSupport.EXTENSION_POINT)) return;
        var support = new BubuUiHotReloadSupport();
        support.register();
        support.register();
        Disposer.dispose(support);
    }
}
