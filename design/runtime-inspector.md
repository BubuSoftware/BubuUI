# 运行时界面检查器

桌面 Gallery 的 Debug 构建默认接入检查器：`dotnet run --project samples/Gallery.Desktop`，按 **F12** 打开独立的原生调试窗口。macOS 键盘可能需要 Fn+F12。检查器是非模态窗口，应用窗口仍可操作，原有布局和尺寸保持不变。

其他应用在窗口内容初始化后启用：

```csharp
window.EnsureInitialized();
#if DEBUG
RuntimeInspector.Attach(window, this); // this 为 Application
#endif
MainWindow = window;
```

- 左侧使用 ElementTreeView 树控件，显示实际 VisualChildren，包含模板内部元素和 Part 名称。支持展开 / 折叠、方向键导航，展开时才加载子节点；刷新保留展开状态，点击选取会展开所选元素的祖先路径。
- 右侧顶部是 BoxModelView 盒模型图：Margin → Border → Padding → Content，展示四边值、内容尺寸和边框盒尺寸。单位为逻辑像素，图形为示意图，不按实际间距比例缩放。Margin 为四边统一值；标准 Panel 使用 Padding，Button 和 TextBox 支持横纵内边距；只有 Border 的 BorderThickness 计入布局边框，装饰描边不占位。自定义模板的内部间距应选中模板内部元素查看；任意自定义布局没有自动推导 CSS 盒模型的规则。
- 右侧 PropertyGrid 使用属性名 / 值表格，包含类型、父坐标系布局、期望尺寸、Classes、伪状态和渲染版本。
- 点击 **Pick element in application** 后切回应用窗口，点击要检查的元素。选取命中的最深层元素，这次按下不会触发应用按钮。
- 选中控件会在应用窗口内显示同色半透明盒模型标识：外边距为橙色、布局边框为黄色、内边距为绿色、内容为蓝色。区域按实际布局尺寸绘制，零宽区域不额外占位。标识不进入控件树，不拦截输入；随滚动和布局移动，遵守祖先视口裁剪。切换选择、关闭检查器、隐藏或移除目标时会清除旧标识。图与应用标识共用 BoxModelColors。
- 文本和数值属性用 Enter 或失焦提交；Esc 取消当前未提交输入。宽高可输入 `auto`，颜色使用 `#RRGGBB` 或 `#RRGGBBAA`。无效值显示行内错误，不修改目标。
- 枚举和布尔值使用下拉框，选择即应用：包括 HorizontalAlignment、VerticalAlignment、FocusVisualMode、IsVisible、IsHitTestVisible；StackPanel 的 Orientation 和 TextBlock 的 TextWrapping 也会按控件类型显示。标准面板还显示 Padding，Border 显示 BorderThickness。
- 每行 **Reset** 清除该属性的本地值，重新使用样式 / 模板 / 默认值，不是撤销到编辑前的本地值。修改只作用于当前运行实例，不写回源码。
- **Refresh** 重新读取树、布局和属性快照；应用动态更新或热重载后可手动刷新。替换 Window.Content 会自动重新连接快捷键并刷新选中对象。
- 应用窗口或检查器内按 **F12** 可关闭检查器；也可以使用检查器自身的关闭按钮、标题栏关闭按钮或 Esc。再次按 F12 会创建新的调试窗口。

`Attach` 返回 RuntimeInspector，可通过 `Open()`、`Close()`、`Refresh()`、`Select(element)` 控制。`Open()` 使用现有桌面窗口生命周期，运行独立的非模态消息循环，直到调试窗口关闭才返回；其他窗口在此期间继续处理输入和绘制。`Dispose()` 解除快捷键和选取事件订阅，不销毁应用内容。检查器也作为应用窗口参与退出规则：主窗口先关闭时，仍打开的检查器需要关闭后应用才退出。

当前版本不提供 C# 断点、表达式执行、网络面板或性能时间线；C# 断点仍使用 IDE 调试器。选取沿用应用的命中测试和模态输入边界，不支持跨原生弹出窗口选取。桌面平台已映射 F12；移动端不自动启用。未调用 Attach 的应用不会拦截 F12 或创建调试窗口。

三个视图控件也可单独复用：`ElementTreeView.RootElement` 指定检查的树，`Reveal(element)` 展开选中路径；`PropertyGrid.SetEntries(...)` 接收显式读写回调和可选 Choices（自动显示下拉框）；`BoxModelView.Target` 指定要展示盒模型的元素。它们不接管被检查元素的所有权。

## 模板目录变更记录

2026-12-01：同步检查器引入的公开模板表面。新增 `BoxModelView`、`ElementTreeView`、`PropertyGrid` 三个标签，包含继承的属性和事件，以及 `Target`、`RootElement`、`SelectedElementChanged` 等公开参数。内置目录从 48 个标签 / 1335 个属性项 / 693 个事件项更新为 51 / 1412 / 736，附加属性仍为 7 项；已有标签表面不变。`CatalogScannerTests` 的标签清单与 `BuiltInSurface.golden.txt` 同步更新，保留对后续 API 变更的快照检查。
