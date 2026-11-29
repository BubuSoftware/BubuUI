using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using Newtonsoft.Json.Linq;

namespace BubuUI.VisualStudio;

/// <summary>Cache view options on editor events so LSP forwarding never waits for the UI thread.</summary>
[Export(typeof(IWpfTextViewCreationListener))]
[ContentType(ContentTypes.Template)]
[ContentType(ContentTypes.Stylesheet)]
[TextViewRole(PredefinedTextViewRoles.Document)]
internal sealed class CompletionEditorSettings : IWpfTextViewCreationListener
{
    private static readonly object Gate = new();
    private static readonly List<ViewSettings> Views = new();
    [Import] internal ITextDocumentFactoryService Documents = null!;

    public void TextViewCreated(IWpfTextView view)
    {
        if (!Documents.TryGetTextDocument(view.TextBuffer, out var document)) return;
        var entry = new ViewSettings();
        void Capture()
        {
            if (view.IsClosed) return;
            // These events run on the editor thread. Publish a complete snapshot;
            // completion requests only read it and never access the view itself.
            var options = new JObject
            {
                ["tabSize"] = view.Options.GetOptionValue(DefaultOptions.TabSizeOptionId),
                ["indentSize"] = view.Options.GetOptionValue(DefaultOptions.IndentSizeOptionId),
                ["insertSpaces"] = view.Options.GetOptionValue(DefaultOptions.ConvertTabsToSpacesOptionId),
            };
            lock (Gate)
            {
                entry.Path = document.FilePath;
                entry.Focused = view.HasAggregateFocus;
                entry.Options = options;
            }
        }
        EventHandler<EditorOptionChangedEventArgs> optionsChanged = (_, _) => Capture();
        EventHandler focusChanged = (_, _) => Capture();
        EventHandler<TextDocumentFileActionEventArgs> fileChanged = (_, _) => Capture();
        Capture();
        lock (Gate) Views.Add(entry);
        view.Options.OptionChanged += optionsChanged;
        view.GotAggregateFocus += focusChanged;
        view.LostAggregateFocus += focusChanged;
        document.FileActionOccurred += fileChanged;
        view.Closed += (_, _) =>
        {
            view.Options.OptionChanged -= optionsChanged;
            view.GotAggregateFocus -= focusChanged;
            view.LostAggregateFocus -= focusChanged;
            document.FileActionOccurred -= fileChanged;
            lock (Gate) Views.Remove(entry);
        };
    }

    internal static JObject? Read(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !parsed.IsFile) return null;
        lock (Gate)
        {
            ViewSettings? match = null;
            foreach (var entry in Views)
            {
                if (!string.Equals(entry.Path, parsed.LocalPath, StringComparison.OrdinalIgnoreCase)) continue;
                match = entry;
                if (entry.Focused) break;
            }
            return (JObject?)match?.Options.DeepClone();
        }
    }

    private sealed class ViewSettings
    {
        internal string Path = "";
        internal bool Focused;
        internal JObject Options = new();
    }
}
