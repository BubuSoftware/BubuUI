# BubuUI

Language support for BubuUI `.bui` templates and `.bss` stylesheets.

Create files from the Explorer folder menu **BubuUI: New File...**, or run the
same command from the Command Palette and choose a folder. Choose a window,
component, window/component with code-behind, control template, style module or
control theme module. Enter the type name without an extension and the namespace.
Code-behind templates create a matching `.bui.cs`; a control theme module also
creates its required `Template.bui`. Existing files are never overwritten.

- Diagnostics, completion, hover, definition, rename and document symbols.
- Component `@style` blocks, inline `Style` declarations, variables and registered states.
- Control themes, typed selectors, template boundaries, template factories and theme resources.
- Embedded C# editing through the shared BubuUI language server.

Version 0.2.5 uses the same template palette as Visual Studio and Rider: teal
types/tags, blue attributes, purple directives, red literals, green comments and
gray punctuation, with separate light/dark colours. `@code` and expressions keep
the host's C# syntax and semantic highlighting. The palette is bundled with the
extension and does not change your global editor theme.

Requires the .NET 11 SDK for project analysis. The language server and standalone
metadata catalog are bundled. Open the folder containing your `.csproj` and include
`.bui` and `.bss` sources as `AdditionalFiles` in the project.

Version 0.2.6 reduces completion latency while typing: full generation/diagnostics
are deferred for markup requests, unchanged compiler inputs and generated mappings
are reused, C# completion keeps immutable document snapshots with stable IDs, and
template colours reuse unchanged line tokens. Initial project discovery and the
first C# completion still need to warm up.

Install the local release with **Extensions: Install from VSIX**. Server path and
runtime metadata overrides are available in the BubuUI settings.

See the [repository](https://github.com/CeSun/BubuUI) for language documentation.


属性声明与更新使用统一的 `UiProperty` 契约，见 [属性与可观察输入](../../spec/07-properties.md)。`[UiProperty]` 可用于 C# partial 控件和 `.bui @code`，生成注册字段及访问器。`@bind` 目标必须是 UiProperty，样式目标还须 Styleable=true。复杂属性和注入服务实现 `INotifyPropertyChanged` / `INotifyCollectionChanged` 时会自动调度组件更新；这是浅订阅，不递归监听对象图。

工具链：仓库 SDK 11.0.100；生成器与语言服务统一使用 Roslyn 4.14.0。partial 属性要求 C# 13 或更新版本；生成器宿主须支持 Roslyn 4.14.0。三个 IDE 共用诊断、能力目录和 C# 语义服务。
