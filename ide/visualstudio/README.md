# BubuUI for Visual Studio

Visual Studio 的 VSIX 客户端。`.bui` / `.bss` 复用仓库现有的
`BubuUI.LanguageServer`、TextMate grammar 与 language configuration。
模板分析和 C# 语义仍由共享服务器负责。

`@for`、`@foreach`、`@if` 等指令补全在 VS 中展开为普通文本，保留默认变量名、真实换行和当前编辑器缩进，不插入 `${1:...}` / `$0` 片段标记。VS 的初始化请求不经过自定义中间层，因此客户端在每次补全请求中显式要求纯文本，服务器据此覆盖初始化时的片段能力。此次修复需要同时更新 VSIX 客户端和内置服务器；配置了 `BUBUUI_SERVER_DLL` 时，也要同步更新对应服务器。VS 当前不提供这些占位符的 Tab 跳转会话。

编辑器缩进设置在视图创建、选项变化和焦点切换时缓存。补全中间层同步读取快照并立即发送请求，遵守 VS `ILanguageClientMiddleLayer2` 的同步转发约束；不能先异步切换 UI 线程再调用发送回调，否则 VS 会拒绝请求，表现为输入时完全没有补全列表。

0.2.7 减少连续输入时补全排队：即时接收 VS 的取消通知，跳过已取消的待处理请求，
并将取消信号传入正在执行的 Roslyn 补全和语义着色。文档同步仍按顺序执行。
同时包含 0.2.6 的项目快照、增量生成和编辑器文档复用；标签/属性补全不再等待完整生成与编译诊断。
首次打开项目和首次 C# 补全仍需要预热。安装新版 VSIX 并重启 VS 后生效。

0.2.5 使用三个 IDE 共用的模板色板，解决属性和值同红、指令黑色、标签过淡的问题。
配色随插件保存；首次加载根据 VS 浅色/深色主题选择默认值。
可以在“字体和颜色”中调整 `BubuUI …` 分类；切换 VS 主题后建议重启 IDE。

| 模板内容 | 浅色 / 深色默认值 |
|---|---|
| 标签、类型、附加属性所属类型 | `#267F99` / `#4EC9B0` |
| 属性名（包括事件属性及绑定目标） | `#0451A5` / `#9CDCFE` |
| `@using`、`@namespace`、`@code`、`@if`、`@bind-` 等指令 | `#AF00DB` / `#C586C0` |
| 指令后的命名空间、类型别名 | `#267F99` / `#4EC9B0` |
| 属性字面量及引号 | `#A31515` / `#CE9178` |
| 注释 | `#008000` / `#6A9955` |
| 尖括号、等号、大括号 | `#666666` / `#B4B4B4` |
| `@code` 和表达式内部 | C# 原生词法与语义分类 |

0.2.3 为 `@code`、属性表达式和正文表达式内置官方 C# TextMate 语法，
支持声明、注释、插值、逐字字符串和原始字符串，并继续使用 Roslyn 的符号语义分类。
VS 配色映射到原生 C# 分类；共享语法随 VS Code 和 Rider 插件一同分发。

0.2.2 将模板标签名改为类类型高亮，VS 中映射到 C# 的 `class name` 分类，
自动跟随当前主题和“字体和颜色”中的类名配色。开始、结束和自闭合标签使用相同颜色。

0.2.1 修复先打开模板、后构建项目时引用缓存不更新的问题。依赖 DLL 创建、更新或删除后，
插件会重新求值项目并刷新诊断，避免持续误报 `unknown tag`、组件插槽和 `Title` 等错误。
已安装旧版时，安装新版 VSIX 并重启 VS；旧版可在构建完成后重启 VS 临时恢复。

0.1.1 修复 VS 按属性名首字符查询时，扫描器将该位置误判为空白、导致 Ctrl+鼠标
导航和悬停没有结果的问题。已安装 0.1.0 时，需要安装新版 VSIX 并重启 VS。
同时修复组件参数声明在其他 `.bui` 的 `@code` 中时，定义坐标回映不到目标模板的问题。

## 安装

支持 Windows x64，Visual Studio 2022 **17.14+** / Visual Studio 2026。
本机需要 **.NET SDK 11 或更高版本**，用于运行服务器、求值项目及读取项目引用。
插件支持 VS 2022 编辑文件；BubuUI 框架本身目标为 .NET 11，
在 VS 内构建这类项目需要 VS 2026。

1. 运行下述构建命令，得到 `bin/Release/net472/BubuUI.VisualStudio.vsix`。
2. 双击 VSIX 安装，按安装器提示关闭并重启 Visual Studio。
3. 打开 BubuUI 解决方案或项目文件夹，先执行 `dotnet restore`。
4. 打开项目 `AdditionalFiles` 中的 `.bui` 或 `.bss`，客户端自动启动。

安装包内含语言服务器和独立文档所需的 Runtime / Rendering 元数据程序集，
不需要设置服务器路径，也不依赖 VS Code 插件目录。

## 构建和验证

在仓库根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ide/visualstudio/build.ps1
```

脚本发布共享服务器、构建元数据程序集、运行客户端测试、调用 Visual Studio
MSBuild 生成 VSIX，最后打开 ZIP 检查必需文件、高亮语法一致性和宿主依赖隔离。
需要安装 Visual Studio 的 .NET 桌面开发工作负载；VSSDK 构建工具由 NuGet 还原。
另外需要 .NET 8.0.4xx SDK：本目录的 `global.json` 为 `net472` 客户端选择 .NET 8，
以兼容 VS 2022 MSBuild。共享服务器发布和测试仍使用仓库根目录指定的 .NET 11 SDK。

```powershell
# 只重建客户端（server/ 已由首次构建生成）
powershell -NoProfile -ExecutionPolicy Bypass -File ide/visualstudio/build.ps1 -SkipPublish

# 单独运行客户端行为测试，不需要启动 VS
dotnet test tests/BubuUI.VisualStudio.Tests -c Release

# 共享服务器的协议会话测试
dotnet test tests/BubuUI.Ide.Tests -c Release --filter FullyQualifiedName~ProtocolTests

# 单独验证现有安装包
powershell -NoProfile -ExecutionPolicy Bypass -File ide/visualstudio/verify-vsix.ps1 `
  -Path ide/visualstudio/bin/Release/net472/BubuUI.VisualStudio.vsix
```

VSIX 工程使用 .NET Framework 4.7.2 和完整 Visual Studio MSBuild，独立于根解决方案构建，
避免普通 `dotnet build BubuUI.slnx` 触发仅支持完整 MSBuild 的打包任务。
客户端行为测试已加入根解决方案。

调试时在 VS 中打开 `BubuUI.VisualStudio.csproj`，将 `DeployExtension` 设为 `true`，
F5 启动 `/RootSuffix Exp` 实验实例。普通构建默认不自动安装插件。

## 能力与接线

| 能力 | 实现 |
|---|---|
| 文件识别及自动启动 | MEF 注册 `bubuui` / `bss`，继承 `code-remote` |
| 模板、样式及内嵌 C# 词法高亮 | 直接打包 `ide/vscode/syntaxes` 的共享 grammar |
| 注释、括号及自动闭合 | 共享 language configuration，按 grammar 和 content type 注册 |
| 补全、悬停、诊断、签名提示 | VS 内置 LSP 客户端 + 共享服务器 |
| 定义、重命名、代码操作、格式化、大纲 | 共享服务器声明的标准 LSP 能力，交给 VS 呈现 |
| DLL 类型的 F12 | 自定义请求取得反编译文本，转为本地只读 `.cs` 文件 |
| 保存后刷新项目目录 | `FilesToWatch` 加解决方案模式的递归 watcher；批量合并事件，并处理重命名前后路径 |
| 切换解决方案 | 串行重启服务器，重新传入工作区 |
| 故障诊断 | 初始化失败通知、独立日志、stderr 持续排空及断线清理进程 |

反编译文件位于 `%LOCALAPPDATA%\BubuUI\VisualStudio\decompiled`，
文件名由 URI 与内容的 SHA-256 生成，不直接将虚拟 URI 当磁盘路径。
生成的文件为只读，内容更新会得到新的缓存文件。

## 可选配置

通过环境变量配置，在启动 Visual Studio 前设置，修改后重启 VS：

| 变量 | 默认与作用 |
|---|---|
| `BUBUUI_SERVER_DLL` | 默认使用 VSIX 内的 `server/BubuUI.LanguageServer.dll`；也可指定开发版 DLL 的绝对路径 |
| `BUBUUI_DOTNET` | 默认 `dotnet`，可设为 `dotnet.exe` 的完整路径 |
| `BUBUUI_RUNTIME` | 默认服务器自动查找；可指定 Runtime DLL 或所在目录 |
| `BUBUUI_CATALOG_ASSEMBLIES` | 额外元数据程序集的完整路径，用分号分隔 |

指定了不存在的服务器路径时明确报错，不会悄悄回退到其他版本。
无显式配置时，先找内嵌服务器，再从工作区及扩展目录向上探测仓库的
`ide/BubuUI.LanguageServer/bin/{Release,Debug}/net11.0`。

日志位于 `%LOCALAPPDATA%\BubuUI\VisualStudio\logs\server-*.log`。
有高亮但无补全时，先检查日志中的项目求值结果、文件所属项目和 restore 提示；
不在项目 `AdditionalFiles` 中的文件遵循共享服务器的归属规则。

## 验证范围

补全回归测试无需启动 Visual Studio：

- `ShellTests.Completion_ForwardsBeforeReturningControlToVisualStudio` 模拟 VS 在中间层返回后关闭转发窗口，覆盖编辑器配置已缓存、尚未缓存和无配置提供者三种情况，并等待延迟返回的服务器结果。
- `ShellTests.Completion_RequestsPlainTextWithoutInitializeOrEditorOptions` 验证初始化绕过中间层时，补全请求仍要求纯文本。
- `ProtocolTests.Session_DirectiveTemplatesRespectSnippetAndIndentationCapabilities` 检查八种指令的占位符、真实换行、缩进和替换范围，覆盖 LF、CRLF、空格和制表符。
- `ProtocolTests.Session_PlainTextCompletionDoesNotChangeNegotiatedCapabilities` 在同一会话中交替请求片段和纯文本补全，验证 `@fo` 的实际替换结果，以及后续请求恢复片段与缩进能力。

上面的客户端测试命令和协议测试命令可单独运行这些回归。默认 `ide/package.ps1` 打包流程会执行两组测试，以及 `verify-server.ps1` 的真实进程检查；IDE 发布工作流也通过该流程执行，显式启用 `SkipTests` 时除外。单元与协议测试不能替代 VS 界面中补全列表是否弹出的交互检查。

已验证：VS MSBuild 实际编译和 VSIX 打包；包内共享资产及服务器完整性；
Windows 原生参数解析、路径探测、工作区初始化、真实 JSON-RPC 反编译导航、
只读缓存、实际文件创建与重命名通知，以及共享 LSP 协议测试。
发布后的独立服务器还通过真实 stdio 会话验证初始化、打开文档、从内嵌 Runtime
元数据补全 `Button`、属性名首字符处的悬停范围与定义、反编译内容和正常退出。

0.1.1 本次验证：24 项客户端测试、317 项 IDE 串行回归及发布后真实进程会话通过。
完整 IDE 默认并行回归曾出现 1 项 `MirrorDecompileTests` 失败；该用例单独重跑及
全套串行运行均通过，尚未修改共享反编译器的并发行为。串行复核命令：

```powershell
dotnet test tests/BubuUI.Ide.Tests -c Release -- xUnit.ParallelizeTestCollections=false
```

尚未在 VS 界面做交互冒烟。安装后应检查 `.bui` / `.bss` 高亮、Ctrl+Space、
悬停、错误列表、F12、重命名及格式化。VS 2022 与 VS 2026 的界面能力可能存在差异。
未接管 `.cs` 未保存缓冲区，也未新增调试器、设计器或项目模板；
内嵌 C# 的语义着色取决于 VS 对 LSP semantic tokens 的支持。

接口依据：微软的 [LSP 扩展指南](https://learn.microsoft.com/en-us/visualstudio/extensibility/adding-an-lsp-extension?view=vs-2022)、
[Language Configuration](https://learn.microsoft.com/en-us/visualstudio/extensibility/language-configuration)、
[VS 扩展兼容性说明](https://learn.microsoft.com/en-us/visualstudio/extensibility/migration/extension-compatibility?view=visualstudio)。


属性声明与更新使用统一的 `UiProperty` 契约，见 [属性与可观察输入](../../spec/07-properties.md)。`[UiProperty]` 可用于 C# partial 控件和 `.bui @code`，生成注册字段及访问器。`@bind` 目标必须是 UiProperty，样式目标还须 Styleable=true。复杂属性和注入服务实现 `INotifyPropertyChanged` / `INotifyCollectionChanged` 时会自动调度组件更新；这是浅订阅，不递归监听对象图。

工具链：仓库 SDK 11.0.100；生成器与语言服务统一使用 Roslyn 4.14.0。partial 属性要求 C# 13 或更新版本；生成器宿主须支持 Roslyn 4.14.0。三个 IDE 共用诊断、能力目录和 C# 语义服务。
