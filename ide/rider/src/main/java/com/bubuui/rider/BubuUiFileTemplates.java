package com.bubuui.rider;

import com.google.gson.Gson;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.List;

/** The same catalog and bodies are shipped by all three IDE extensions. */
public final class BubuUiFileTemplates {
    public record FileSpec(String source, String suffix) {}
    public record Template(String id, String label, String description, String defaultName, List<FileSpec> files) {}
    public record Catalog(String keywords, List<Template> templates) {}
    public record Output(String name, String text) {}

    static String resource(String name) throws IOException {
        try (var stream = BubuUiFileTemplates.class.getResourceAsStream("/fileTemplates/bubuui/" + name)) {
            if (stream == null) throw new IOException("Missing BubuUI template: " + name);
            return new String(stream.readAllBytes(), StandardCharsets.UTF_8);
        }
    }
    public static Catalog catalog() throws IOException {
        return new Gson().fromJson(resource("catalog.json"), Catalog.class);
    }
    public static boolean validIdentifier(String name, Catalog catalog) {
        return name != null && name.matches("[A-Za-z_][A-Za-z0-9_]*")
                && !Arrays.asList(catalog.keywords().split(" ")).contains(name);
    }
    public static boolean validNamespace(String name, Catalog catalog) {
        return name != null && Arrays.stream(name.split("\\.", -1)).allMatch(part -> validIdentifier(part, catalog));
    }
    public static List<Output> render(Template template, String name, String namespace) throws IOException {
        var catalog = catalog();
        if (!validIdentifier(name, catalog) || !validNamespace(namespace, catalog))
            throw new IOException("Invalid C# type name or namespace");
        var result = new java.util.ArrayList<Output>();
        for (var file : template.files()) result.add(new Output(name + file.suffix(),
                resource(file.source()).replace("__NAME__", name).replace("__NAMESPACE__", namespace)));
        return result;
    }
}
