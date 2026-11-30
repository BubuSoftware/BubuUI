package com.bubuui.rider;

import org.junit.Test;
import static org.junit.Assert.*;

public class BubuUiFileTemplatesTest {
    @Test public void sharedCatalogRendersAllSevenTemplates() throws Exception {
        var catalog = BubuUiFileTemplates.catalog();
        assertEquals(7, catalog.templates().size());
        for (var template : catalog.templates()) {
            var files = BubuUiFileTemplates.render(template, "Example", "MyApp.Views");
            assertEquals(template.id().endsWith("-code") || template.id().equals("themes") ? 2 : 1, files.size());
            for (var file : files) {
                assertTrue(file.name().startsWith("Example"));
                assertTrue(file.text().contains("MyApp.Views"));
                assertFalse(file.text().contains("__NAME__"));
                assertFalse(file.text().contains("__NAMESPACE__"));
            }
        }
        assertFalse(BubuUiFileTemplates.validIdentifier("../View", catalog));
        assertFalse(BubuUiFileTemplates.validIdentifier("class", catalog));
        assertFalse(BubuUiFileTemplates.validNamespace("App.", catalog));
        assertTrue(BubuUiFileTemplates.validNamespace("App.Views", catalog));
    }
}
