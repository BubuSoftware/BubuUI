# 开发期热重载

BubuUI 通过 .NET 的 `MetadataUpdateHandler` 接收代码更新通知，将更新排入宿主的 UI 更新队列。`.bui` 生成类自动重建自身内容；窗口/组件实例保持不变。此功能用于开发调试，不是线上 DLL 更新机制。

## 启动

在仓库根目录运行桌面 Gallery：

```powershell
dotnet watch --project samples/Gallery.Desktop/Gallery.Desktop.csproj
```

使用 Debug 配置与支持 Hot Reload 的 .NET 运行时。也可在支持 .NET Hot Reload 的 IDE 中应用代码更改。当前仓库由 `global.json` 指定 SDK。

生成器 NuGet 包自动将 `.bui/.bss` 加入 `AdditionalFiles`、IDE 构建输入和 `dotnet watch` 监视列表。仓库内的项目引用由 `Directory.Build.targets` 补齐后两项。手动引用生成器 DLL 时，需要自行配置：

```xml
<ItemGroup>
  <AdditionalFiles Include="**/*.bui;**/*.bss" />
  <Watch Include="@(AdditionalFiles->'%(FullPath)')" />
  <UpToDateCheckInput Include="@(AdditionalFiles->'%(FullPath)')" />
</ItemGroup>
```

同时按普通 BubuUI 应用的方式引用运行库和源生成器。仅添加 Watch 不会安装源生成器。

## Rider 的 `.bui` 热更新入口

插件同时接入 Rider 的两层原生热更新检测：`dotNetHotReloadFileTypeProvider` 让 `.bui` 修改显示 **Apply changes** 入口，`rider.writingAccessProvider` 的 `RiderEncWritingAccessProvider` 实现让实际 EnC 会话记录该文件的变化。仅注册前者会出现按钮，却在点击后立即返回 `NoChanges`，不会进入增量编译。开启 Rider 的 Hot Reload 并启动支持热更新的 Run/Debug 会话后，通过原生入口应用修改；启用保存时自动应用时，也使用 Rider 的原生流程。

安装此版本插件后请重启 Rider，再启动新的会话：Rider 会缓存支持热更新的文件类型列表。文件须被识别为 BubuUI，并作为项目的 `AdditionalFiles` 参与源生成；手动将 `.bui` 关联到其他文件类型会绕过此注册。

热更文件注册与重启前的构建检查是两条独立链路。生成器包通过 `UpToDateCheckInput` 声明模板和样式输入，避免 Rider/ReSharper Build 在停止程序、继续修改模板后跳过整个项目，导致再次启动仍显示旧内容。使用旧版生成器包的项目可在 `.csproj` 中显式添加 `<UpToDateCheckInput Include="**/*.bui;**/*.bss" Exclude="$(DefaultItemExcludes);$(DefaultExcludesInProjectFolder)" />`（放在 `ItemGroup` 内），重新加载项目后生效。无需每次清理项目。

`RiderEncWritingAccessProvider` 在最低 SDK Rider 2024.2 中已存在，直接使用该接口。新版按钮的 `com.intellij.dotNetHotReloadFileTypeProvider` 扩展点已在本机 Rider 2026.2.4 中确认；较老的 Rider（如 2024.2）没有该扩展点，插件会跳过按钮适配，保留 EnC 文件注册和语言服务。0.2.11 同时将 `.bui` 和 `.bss` 注册到两层热更新检测。

本机 Rider 2026.2.4 / .NET 11 验证确认：注册后 `.bui` 修改进入增量编译，Debug 会话返回 `Applied`；Run 会话能够调用应用的 `MetadataUpdateHandler.UpdateApplication`。窗口实际更新与组件状态保留的完整界面核验尚未完成。

Rider 2026.2.4 的 Debug 会话虽然返回 `Applied`，本机诊断处理器却没有收到更新回调，因此 BubuUI 界面无法据此重建。这与 JetBrains 的 [RIDER-124189](https://youtrack.jetbrains.com/issue/RIDER-124189/MetadataUpdateHandlerAttribute-Not-Working-On-Hot-Reload) 一致；官方标注修复从 2026.3 EAP 2 提供。当前版本可使用 Run 模式或 `dotnet watch`；需要 Debug 热更新时应升级到包含该修复的 Rider，新版 Debug 链路尚未在本机复验。

## Visual Studio 项目能力

BubuUI 应用不要声明 `ProjectCapability Include="Maui"` 或人为补充
`MultiPlatformSupport`，也不要通过
`_KeepLaunchProfiles` 强制 Android 保留桌面启动配置。MAUI 能力不仅影响设备菜单，
还会启用 VS 的 `MauiHotReloadSessionManager`。在没有 MAUI/XAML 诊断宿主的
BubuUI 应用中，这条通道可能在 `ApplyXamlChangesAsync` 抛出空引用，并丢弃整批更新。

VS 18.12 的该处理器还匹配 `MultiPlatformSupport + MultiPlatformAndroidSupport`，
因此只删除 `Maui` 不足以隔离桌面目标。Gallery 不再人为添加这两条能力，
平台识别交给 SDK。Android 的设备选择及热重载仍需在真实 VS 会话中单独验证。

Gallery 是共享 UI 库；`Gallery.Desktop` 和 `Gallery.Android` 是独立入口。
在 VS 中将 `Gallery.Desktop` 设为启动项目，编辑共享 Gallery 项目的 `.bui` 文件即可。
桌面入口不引用 Android 项目，使用标准 .NET 调试通道；Android 入口使用 Android SDK 的调试通道。
如果 VS 曾加载旧的能力声明，停止调试后重新加载项目（必要时重新打开解决方案），
再启动新的调试会话。旧会话不能通过再次点击热重载切换通道。

## 行为与边界

- `.bui` 对应类型发生受支持的代码更新后，重新执行 `InitializeUi`，更新 Ref 字段，清理旧的模板资源、根事件订阅和自建子控件，再触发布局与绘制。
- 保留当前组件对象及其用户字段；不重复调用 `OnInitialized`。子控件会重新创建，因此输入内容、焦点、滚动位置等子控件内部状态不保证保留。需要保留的数据应放在组件字段或外部模型中，并在模板中重新应用。
- 初始化前由调用方加入的内容不属于本次模板重建的清理范围。初始化期间通过 `Track` 注册的资源会在重建时释放；其他资源在对象释放时清理。
- 重建异常写入 `Trace`，暂停该对象的渲染更新；下一次匹配的代码更新可以重试。重建不是事务，失败时不恢复旧视图。
- 类型匹配支持基类、嵌套生成类型和泛型定义。独立工具类的修改不会自动重建所有引用它的视图。
- `@style` 和 `.bss` 通过 UI 队列重建规则注册表，删除声明和移除导入也会清理旧值。生成主题保留对象身份，通过工厂更新声明和模板；BSS 修改保留页面实例，主题模板内部元素可重建。注册构建失败保留上一份规则，下一次更新重试。字段初始化器、构造函数、应用启动配置和不受 .NET 支持的结构修改仍可能需要重启。
- NativeAOT 发布不在此功能范围内。Android 和各 IDE 的实际调试链路需分别验证；当前端到端验证使用桌面 .NET 的 `dotnet watch`。

## 纯 C# 控件

默认 `ReloadUi` 只请求更新，因此在 `Render` 中计算的 UI 可执行更新后的逻辑。如果控件在 `InitializeUi` 中构建子树，可显式启用重建：

```csharp
protected override void ReloadUi() => RebuildUi();
```

将可重建的界面创建放入 `InitializeUi`，通过 `Track` 管理相关订阅与资源。不要在该方法中放置只能执行一次的业务副作用。

## 模板结构和 Unicode

Debug 生成类固定保留一个节点存储字典，节点通过类型化属性访问。中间插入或删除标签不会再因为生成字段重排、字段类型改变而修改 CLR 字段布局。静态模板也预先生成 Render 覆盖，支持随后加入第一个动态节点。Release 仍使用直接字段。类型基类、用户字段及其他不受 .NET 支持的更改仍可能要求重启。

生成源码明确使用 UTF-8。模板字面量中的补充平面字符（例如 🐻、😀）以 Unicode 标量在运行时构建，避免新增 emoji 在调试器字符串增量链路中被拆成两个替换字符；普通正文、插值正文和窗口 Title 使用同一策略。Windows 原生标题使用 Unicode API；系统标题栏的 emoji 可以是单色字形。

验证包含字段布局回归、模板重建 Unicode 回归、Win32 标题读取，以及 dotnet watch 插入/删除节点、首次动态节点和新增 emoji 的真实增量更新。VS 调试器的具体会话仍需在对应环境复核。

样式真实增量验证：`pwsh -File tests/Integration/verify-style-hot-reload.ps1`。脚本使用独立临时项目和固定的框架程序集，验证 BSS 属性与主题更新、删除最后一条规则、加入局部样式、移除导入，断言整个过程不重启进程并保留组件字段。日志留在 `out/style-hotreload-*`。
