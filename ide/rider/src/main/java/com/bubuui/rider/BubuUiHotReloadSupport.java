package com.bubuui.rider;

import com.intellij.openapi.Disposable;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.diagnostic.Logger;
import com.intellij.openapi.extensions.ExtensionPoint;
import com.intellij.openapi.fileTypes.FileType;

import java.lang.reflect.Proxy;

/** Opt .bui and .bss into Rider's native changed-file collector and Apply Changes widget. */
public final class BubuUiHotReloadSupport implements Disposable {
    static final String EXTENSION_POINT = "com.intellij.dotNetHotReloadFileTypeProvider";
    private static final String PROVIDER = "com.jetbrains.rider.debugger.dialogs.DotNetHotReloadFileTypeProvider";
    private boolean registered;

    public synchronized void register() {
        if (registered) return;
        ExtensionPoint<Object> point = ApplicationManager.getApplication().getExtensionArea()
                .getExtensionPointIfRegistered(EXTENSION_POINT);
        // Rider 2024.2 has no such extension point. Keep language services usable there.
        if (point == null) return;
        try {
            Class<?> providerType = Class.forName(PROVIDER, true, point.getPluginDescriptor().getPluginClassLoader());
            point.registerExtension(createProvider(providerType, BubuUiFileType.INSTANCE), this);
            point.registerExtension(createProvider(providerType, BssFileType.INSTANCE), this);
            registered = true;
        } catch (ReflectiveOperationException | LinkageError error) {
            Logger.getInstance(BubuUiHotReloadSupport.class).warn("Cannot register BubuUI Hot Reload support", error);
        }
    }

    // This public Rider interface was introduced after our minimum SDK. A runtime
    // adapter avoids shipping Rider classes or raising the minimum IDE version for
    // all language features. Only its getFileType contract is needed.
    static Object createProvider(Class<?> providerType, FileType fileType) throws NoSuchMethodException {
        if (!providerType.isInterface() || providerType.getMethod("getFileType").getReturnType() != FileType.class)
            throw new NoSuchMethodException("Expected a Rider file-type provider interface");
        return Proxy.newProxyInstance(providerType.getClassLoader(), new Class<?>[]{providerType},
                (proxy, method, args) -> switch (method.getName()) {
                    case "getFileType" -> fileType;
                    case "equals" -> proxy == args[0];
                    case "hashCode" -> System.identityHashCode(proxy);
                    case "toString" -> "BubuUI Hot Reload file-type provider";
                    default -> throw new UnsupportedOperationException(method.toString());
                });
    }

    @Override
    public void dispose() {
        // The platform unregisters the extension with this service's lifetime.
    }
}
