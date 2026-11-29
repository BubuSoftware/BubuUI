# 内置控件属性消费审计

日期：2026-11-30。范围：当前工作区的 Runtime、Rendering、Fluent 内置模板及桌面宿主代码。

## 结论与范围

发现三种不同情况：属性完全没有消费者；基类属性虽然有效，但派生控件的布局或默认模板绕过了它；属性被读取，但运行时修改没有通知布局/绘制缓存。

以编译器的 `BuiltInSurface.golden.txt` 为入口，检查了 **48 个内置标签、1,333 个含继承的属性条目、141 个去重的 StyledProperty、7 个附加属性**，并检查相关普通 CLR 属性和内容槽。141 是公开标签表面的数量，不包括仅供内部模板使用的所有属性。动态探针覆盖 **48 个可构造 Element 类型、305 条观察记录**：其中含 TextRun，不含非 Element 的 Window；Window 通过宿主调用链检查。覆盖类型数量相同不代表两份集合相同。

动态验证使用 Fluent Light、无头布局与绘制指令，不是逐像素截图测试，也没有穷举所有状态和自定义模板。`Changed=false` 必须结合源码解释，不能直接当成未使用。尤其是继承的 Foreground、焦点属性、透明背景上的 CornerRadius，以及初始动画帧。

原始结果：[property-audit.json](../../out/property-audit.json)。复现工具：[PropertyAudit](../../sandbox/PropertyAudit/README.md)。`out/` 是忽略目录，可用工具重新生成。

## 修复状态

原始面板背景问题和 A01–A14 均已接入对应的布局、绘制、更新通知或桌面宿主路径。下文问题描述保留的是**修复前的证据**；当前行为见下表。

| 编号 | 修复后的行为 |
|---|---|
| 原始问题 | Panel 绘制 Background/CornerRadius；透明协调节点、空区域和模板所有者不重复绘制；TextBlock 背景先于文字且只画一次 |
| A01 | 正数 RowHeight 固定行高，0 自动；动态修改清理虚拟化高度缓存，保留可见行及编辑内容 |
| A02–A03 | DropDownButton、MenuItem、DataGridColumnHeader 使用 ContentPresenter，显示 Content 并应用 LabelAlignment，保留箭头空间 |
| A04 | Padding 接入文字、模板和内容布局；存在横纵 Padding 的控件采用相加语义，默认值保持不变；弹层内边距作用于主体内容 |
| A05 | TreeViewItem 子项支持 Gap 和 Orientation；标题、焦点、命中及内容布局统一考虑 Padding |
| A06 | ToggleSwitch 轨道尺寸为 GlyphSize × 2 和 GlyphSize，Fluent 默认 GlyphSize 为 20 |
| A07 | 显式 IsThreeState 的 RadioButton、ToggleSwitch 可循环三态；单选互斥同时清除 Checked/IsIndeterminate；开关中间态滑块位于中央 |
| A08 | 容器及 Slider/ProgressBar 转发 Background；ComboBox/DatePicker 向内部控件转发 Background、BorderBrush、Foreground、CornerRadius |
| A09 | BorderColor 保留为 BorderBrush 的兼容别名，两者共享 StyledProperty 身份，遵循同一套样式优先级；BorderGradient 优先行为不变 |
| A10 | Popup/ContextMenu/ToolTip 的尺寸约束作用于主体，锚点仍为零尺寸；先测量自然内容再应用尺寸约束，避免弹层填满窗口或破坏虚拟化滚动 |
| A11 | Calendar.MinimumDate/MaximumDate 成为 StyledProperty，日期归一化且触发重绘；DatePicker 代理沿用此通知路径 |
| A12 | DataGridColumn.ValueGetter/CellTemplate/IsReadOnly 变更通知重建单元格 |
| A13 | Calendar 普通日期使用 Foreground，选中及禁用日期保留对应语义颜色 |
| A14 | Linux/macOS 主窗口和原生弹层将 InputRouter.Cursor 传给 SDL；缓存并释放系统光标，只在具有鼠标焦点的窗口更新全局光标 |

修复 A08 时还发现嵌套控件自己的主题和外层模板部件规则共用存储，会互相清空或覆盖。现在值优先级为：local → component template → style rules → outer part theme → authored skin → own control theme → inherited → host default → property default；两种主题的过渡设置也分开保存。部件规则仍能覆盖模板绑定，嵌套控件自身的主题与模板不会被清除。

Calendar 两个日期边界由普通参数升级为可样式化属性后，目录快照为 **48 个标签、1,335 个属性项**。上文 1,333 是审计起始时的快照。

## 修复前已确认的问题

### A01 — DataGrid.RowHeight 完全未使用

- 定义和包装属性：[DataGrid.cs](../../src/BubuUI.Runtime/DataGrid.cs#L67)。Fluent 默认样式还给它赋了 36：[composite-controls.bss](../../src/BubuUI.Themes.Fluent/composite-controls.bss#L86)。
- 创建、更新行的代码不读取 RowHeight，也未设置行 Height/MinHeight：[DataGrid.cs](../../src/BubuUI.Runtime/DataGrid.cs#L169)。全源码搜索未找到运行时消费者。
- 实测：36 → 72，两行实际高度均维持约 **35.6**，布局和绘制结果不变。
- 建议：明确它是固定行高还是最小行高，再将其接入行容器和虚拟化高度更新；已有行必须随属性变更更新。

### A02 — 三个 Button 派生控件的 LabelAlignment 没有接入默认视觉

- 影响 `DropDownButton`、`MenuItem`、`DataGridColumnHeader`。
- Button 定义了属性并提供 `GetLabelOrigin`，但三个 Fluent 视觉直接以 HorizontalPadding 为文字 X 坐标：[FluentCompositeVisuals.cs](../../src/BubuUI.Themes.Fluent/FluentCompositeVisuals.cs#L43)。
- 实测：Left → Right，文字位置、布局和绘制指令不变。Button、ToggleButton 的模板有转发，作为对照能生效。
- 建议：统一使用考虑箭头/排序标记预留区域的标签对齐逻辑。

### A03 — 同三个派生控件的 Content 内容槽没有被显示

- Button 的 Content 槽被派生类型继承，但默认模板只有自绘视觉，未投影 Content。
- 证据：[DropDownButton 模板](../../src/BubuUI.Themes.Fluent/FluentDropDownButtonTemplate.bui)、[DataGridColumnHeader 模板](../../src/BubuUI.Themes.Fluent/FluentDataGridColumnHeaderTemplate.bui)、[MenuItem 模板](../../src/BubuUI.Themes.Fluent/FluentMenuItemTemplate.bui)。MenuItem 的 ItemsPresenter 用于现有 Children，不能替代 Content 的投影。
- 实测：赋入 60×20 的 Border 后，三者视觉树均找不到它，FinalRect 仍为 0×0；Button、ToggleButton 能正常显示。
- 建议：加入 ContentPresenter，或明确禁止这些类型继承此内容槽；不能继续接受配置后静默丢弃。

### A04 — 多个控件暴露 Padding，但没有把它用于内容布局

已通过源码与 0 → 19 的探针确认：

| 控件 | 实际路径 |
|---|---|
| TextBlock | MeasureCore/ArrangeCore 从文字原点 0 开始，未扣除或加回 Padding；换行可用宽度也不扣内边距 |
| ContentPresenter | 只使用 HorizontalPadding/VerticalPadding，继承的 Padding 没有参与 |
| Button、ToggleButton、DropDownButton、MenuItem、DataGridColumnHeader | 使用 HorizontalPadding/VerticalPadding；没有将通用 Padding 转为二者 |
| ComboBox、DatePicker、DataGrid | 模板的 Grid 和内部控件没有接收 Owner.Padding |
| TabControl | 自定义布局只扣 HeaderHeight |
| TreeViewItem | 自定义布局使用 HeaderHeight、Indent、HeaderPadding |
| Popup、ContextMenu、ToolTip | 弹层模板的 ItemsPresenter 设置 UseOwnerLayout=false，且 Popup 自身布局未使用 Padding |
| TemplatedControl | 基类 MeasureCore 返回空、ArrangeCore 为空；Padding 完全依赖自定义模板显式转发 |

源码：[TextBlock.cs](../../src/BubuUI.Runtime/TextBlock.cs#L155)、[TemplatedControl.cs](../../src/BubuUI.Runtime/TemplatedControl.cs#L44)、[Controls.cs](../../src/BubuUI.Runtime/Controls.cs#L87)、[TreeView.cs](../../src/BubuUI.Runtime/TreeView.cs#L54)、[NavigationControls.cs](../../src/BubuUI.Runtime/NavigationControls.cs#L266)、[FluentPopupTemplate.bui](../../src/BubuUI.Themes.Fluent/FluentPopupTemplate.bui)。

这组包含 API 重叠和模板契约问题，不宜直接让所有 Padding 叠加，否则可能把现有内边距算两次。应先明确统一 Padding 与横纵 Padding 的优先关系。Grid、StackPanel、WrapPanel、Canvas、DockPanel、Border、ContentControl、ScrollViewer 等确实使用 Padding，不能一并标为失效。

### A05 — TreeViewItem 继承的 Gap、Orientation 被自定义布局绕过

- TreeViewItem 继承 StackPanel，但完全重写测量和排列：[TreeView.cs](../../src/BubuUI.Runtime/TreeView.cs#L54)。子项固定竖排，Y 只累加子项高度。
- 实测 Gap 0 → 19、Orientation Vertical → Horizontal，均无效果。
- 建议：Gap 接入子项布局；Orientation 如果不适合树节点，应从可配置表面隐藏或明确拒绝。

### A06 — ToggleSwitch.GlyphSize 被固定尺寸替代

- 继承 CheckBox.GlyphSize，但 [FluentToggleSwitchGlyph](../../src/BubuUI.Themes.Fluent/FluentValueVisuals.cs#L65) 的 MeasureCore 固定返回 40×20。
- 实测 GlyphSize 20 → 48，仍为 **40×20**。CheckBox、RadioButton 的同名属性能生效。
- 建议：建立尺寸映射，例如高度取 GlyphSize、宽度按比例计算，或为开关提供明确的轨道尺寸属性。

### A07 — 三态属性在 RadioButton、ToggleSwitch 上的表面与行为不一致

- RadioButton 继承 `IsThreeState`、`IsIndeterminate`，但 Toggle 重写只执行单选，不读取 IsThreeState；默认单选视觉也不读取 IsIndeterminate：[ValueControls.cs](../../src/BubuUI.Runtime/ValueControls.cs#L17)、[FluentValueVisuals.cs](../../src/BubuUI.Themes.Fluent/FluentValueVisuals.cs#L45)。
- ToggleSwitch 保留 CheckBox 的三态切换，能进入 `Checked=false, IsIndeterminate=true`，但默认开关视觉只读 Checked，没有中间态视觉。
- 实测：RadioButton 连续切换三次始终为选中；ToggleSwitch 能进入中间态，但它与关闭状态的绘制一致。
- 建议：明确这两类控件是否支持三态；不支持时应限制表面，支持时要补行为与视觉。此项不意味着 RadioButton 应被改成三态。

### A08 — 默认模板中的 Background 仍存在断链

本轮已修复普通 Panel 的背景绘制，但以下默认模板仍不消费所有者的 Background：

| 控件 | 原因 |
|---|---|
| ComboBox、DatePicker | 内部 DropDownButton/TextBox 使用自己的主题值，未绑定 Owner.Background |
| DataGrid | 模板直接展示 HeaderHost/RowsHost，没有所有者背景层 |
| TabControl | 只画各页签的选中区域，没有整个控件背景层 |
| ScrollViewer | 模板只包含 ItemsPresenter 和滚动条视觉 |
| ItemsControl、ListBox、TreeView | 本体被标为 IsVisualTransparent，模板也没有背景层 |
| Slider、ProgressBar | 默认自绘直接使用 Palette 的轨道/强调色 |
| ContentPresenter | Render 重写只画文字，没有调用面板背景路径 |

实测以上控件更换两个不同的不透明 Background，绘制结果均不变。证据在各自 `Fluent*Template.bui`；自绘部分见 [FluentValueVisuals.cs](../../src/BubuUI.Themes.Fluent/FluentValueVisuals.cs#L133)、[FluentCompositeVisuals.cs](../../src/BubuUI.Themes.Fluent/FluentCompositeVisuals.cs#L106)、[ContentPresenter.Render](../../src/BubuUI.Runtime/TemplatedControl.cs#L59)。

Slider/ProgressBar 的配色可能需要独立轨道色/进度色 API；不能简单把 Background 当成所有颜色。其他容器可在默认模板根部加入明确的背景层。自定义模板能自行消费这些属性，因此这是默认实现缺口，不是属性系统失效。

### A09 — Border.BorderBrush 与 BorderColor 重复暴露，前者不绘制边框

- Element 定义 BorderBrush；Border 又定义 BorderColor，Render 仅读取 BorderColor/BorderGradient：[ContentControls.cs](../../src/BubuUI.Runtime/ContentControls.cs#L27)。
- 实测修改 BorderBrush 不改变绘制；修改 BorderColor 会改变边框。FluentButtonTemplate 特意用 `BorderColor={Owner.BorderBrush}` 连接两种名字。
- 建议：合并语义或建立兼容映射，避免用户按其他控件的 BorderBrush 写法配置 Border 后没有效果。

### A10 — Popup/ContextMenu/ToolTip 的 Width、Height、MinWidth、MinHeight 没约束实际弹层主体

- [Popup.MeasureCore/ArrangeCore](../../src/BubuUI.Runtime/Popup.cs#L194) 用模板/内容的 DesiredSize 布局主体，只把 MaxWidth/MaxHeight 作为测量上限。
- Width/Height/MinWidth/MinHeight 仍参与基类锚点布局，但没有传给主体。
- 实测四种属性分别设为 300，主体仍为 **42×19.6**。因此准确说法是“对弹层主体不生效”，不是完全没有被框架读取。
- 建议：锚点保持零尺寸，将这些约束应用到主体；保留 MaxWidth/MaxHeight 当前有效路径。

### A11 — Calendar 日期范围有消费者，但动态修改未使缓存失效

- MinimumDate/MaximumDate 是普通自动属性：[DatePicker.cs](../../src/BubuUI.Runtime/DatePicker.cs#L21)。输入和日期颜色都会读取它们，但 setter 不发出变化通知。
- 实测修改 MinimumDate 后，复用绘制段的帧不变；强制 ResetSegments 后日期颜色才变化。
- DatePicker 的同名属性只转给内部 Calendar，未解决这一失效问题。
- 建议：转为 StyledProperty，或在 setter 中使对应模板视觉失效。MaximumDate 与 MinimumDate 使用同一缺失通知路径；探针直接验证的是 MinimumDate。

### A12 — DataGridColumn 部分普通属性仅在重建单元格时生效

- Header/Width/Binding 会触发 PropertyChanged；ValueGetter、CellTemplate、IsReadOnly 不会：[DataGrid.cs](../../src/BubuUI.Runtime/DataGrid.cs#L11)。
- CellTemplate/ValueGetter 在创建单元格时使用，IsReadOnly 决定创建编辑器还是文字。运行时改值未触发行容器重建。
- 实测 CellTemplate 修改后画面不变，调用 RefreshItems 后改变。ValueGetter/IsReadOnly 的缺口由同一重建路径确认。
- ValueSetter 在提交时读取、CanUserSort 在 Sort 时读取，不能将这两个也误报为无效。
- 建议：补列属性通知并据属性类别刷新必要部分。

### A13 — Calendar.Foreground 只覆盖部分文字

- 年月标题、星期标题使用 Owner.Foreground；普通日期数字使用 Palette.Foreground，选中/禁用日期使用对应 Palette 颜色：[FluentCalendarVisual.Render](../../src/BubuUI.Themes.Fluent/FluentCompositeVisuals.cs#L139)。
- 不是 Foreground 完全无效，而是“普通日期数字”没有使用用户配置。选中/禁用状态使用专用颜色属于另外的状态策略。
- 建议：普通日期使用 Owner.Foreground；状态色另行定义。

### A14 — Cursor 只有 Windows 桌面宿主接通

- Runtime 的 InputRouter 读取目标 Cursor；Windows 将其传入 CursorResolver 并调用 SetCursor：[InputRouter.cs](../../src/BubuUI.Runtime/InputRouter.cs#L47)、[WindowHost.cs](../../src/BubuUI.Platform.Windows/WindowHost.cs#L123)。
- Linux/macOS 源码未发现对应的 Input.Cursor/PointerCursor 消费路径。
- 此项是源码确认的平台接线差异，没有在 Linux/macOS 实机验证；移动端不以桌面鼠标光标行为作为判定标准。

## 不能简单判为缺陷的继承属性

| 属性/控件 | 判断 |
|---|---|
| Shape 系列的 Background、BorderBrush、CornerRadius | 图形自绘使用 Fill/Stroke/StrokeThickness，Rectangle 用 Radius；这些通用外观属性没有自动替代关系。应明确文档/限制表面，不能通过补一个底板改变 Line/Path 语义 |
| Image 的 Background、BorderBrush、CornerRadius | Image.Render 只画图片；Opacity、Stretch、Source 都有消费者。若希望支持圆角裁剪/底板，应明确新增视觉契约 |
| TextPresenter/ItemsPresenter 的背景、边框 | 它们是模板内部的内容呈现器，当前没有自带外框；可以通过外层 Border 提供。公开通用属性不等于默认承诺绘制外框 |
| 普通 Panel 的 BorderBrush | 面板没有边框厚度契约，当前不画边框；Background/CornerRadius 已在本轮接入，不应把 BorderBrush 任意映射成 1px 边框 |
| RadioButton/ToggleSwitch/Slider/ProgressBar 的 CornerRadius | 圆形、胶囊和轨道有专用几何；某些控件的焦点轮廓仍可读 CornerRadius。不能断言属性在所有状态全无消费者 |
| FocusRingWidth/Offset/Color | 由 Outline 焦点模式消费；Control 焦点模式使用控件自带视觉。未聚焦时不改变帧属于预期 |
| ClipToBounds | 普通 Panel 路径读取它；TextBlock、ScrollViewer、ContentControl、ItemsControl、TreeView、Popup 及若干复合控件重写了内容裁剪，具有固定裁剪契约。false 不保证取消控件必需的视口裁剪 |
| Foreground | 可继承，但子控件的主题/local 值可能覆盖它；无文字元素或有覆盖的子树中结果不变不等于属性死代码 |
| Window 的调度选项 | MaxFramesPerSecond、AlwaysRender、AlwaysShowFocusVisuals、CloseOnEscape、IdleSleepMilliseconds、MaxTicks 在宿主创建/运行时消费；普通 CLR 自动属性不等于未使用，也不承诺窗口已打开后的实时重配 |
| Item / 各种数据回调 | Item 是面向应用的数据载荷；ItemFactory/ItemTemplate/ItemUpdater 等分别在创建、刷新或回收时调用，不能要求每一帧都调用 |

## 逐控件覆盖表

所有 Element 共用尺寸约束、Margin、可见性、输入命中、启用状态、焦点、Theme/Template/Classes 路径均已找到消费者。下表列主要独有入口与继承例外；通用外观和平台差异还应结合上文，不能把“找到消费者”理解为所有状态均正确。

| 内置标签 | 已找到的主要消费者 | 本轮例外 |
|---|---|---|
| Border | Content 布局；BorderColor/Gradient/Thickness 绘制 | A09；通用 ClipToBounds 受内容裁剪约束 |
| Button | Label、Content、横纵 Padding、LabelAlignment → 模板 | A04 通用 Padding |
| Calendar | 月份/选择/范围 → 输入和视觉；四项尺寸 → 测量与命中 | A11、A13；BorderBrush 未画边框 |
| Canvas | Left/Top、Padding → 定位 | 本轮已修复背景；不自带边框 |
| CheckBox | Label/GlyphSize/Checked/IsThreeState/IsIndeterminate → 模板及输入 | 没发现自身属性全无消费者 |
| ComboBox | ItemsSource/ItemTemplate/SelectedIndex/SelectedItem/Placeholder/IsDropDownOpen → 内部列表、按钮、弹层 | A04、A08；BorderBrush/常态 CornerRadius/Foreground 未转发到内部控件 |
| ContentControl | Content/Padding → 单子元素布局 | 本轮已修复背景；BorderBrush 不自绘 |
| ContentPresenter | Content/Label/横纵 Padding/TextAlignment → 布局、文字 | A04、A08；无边框 |
| ContextMenu | Target/Items → 右键输入与 Menu；其余继承 Popup | A04、A10 |
| DataGrid | ItemsSource/Columns/SelectedIndex/IsReadOnly → 行创建、选择、编辑 | A01、A04、A08、A12；BorderBrush/CornerRadius 未转发 |
| DataGridColumnHeader | Label/SortDirection/横纵 Padding → 自绘 | A02、A03、A04 |
| DatePicker | SelectedDate/IsDropDownOpen/MinimumDate/MaximumDate → 内部编辑器和日历 | A04、A08、A11；BorderBrush/常态 CornerRadius/Foreground 未转发 |
| DockPanel | Dock/LastChildFill/Padding → 布局 | 本轮已修复背景；不自带边框 |
| DropDownButton | Label/横纵 Padding → 按钮视觉；弹层行为由 ComboBox/DatePicker 等组合控件提供 | A02、A03、A04 |
| Ellipse | Fill/Stroke/StrokeThickness → 自绘 | 通用外观不能替代 Shape 属性 |
| Grid | Row/ColumnDefinitions、Gap、Padding、四个附加属性 → 轨道布局 | 本轮已修复背景 |
| Image | Source/Stretch/Opacity → 图片尺寸与绘制 | 无通用底板/边框/圆角裁剪 |
| ItemsControl | Items/ItemsSource/ItemTemplate → 容器；Gap/Orientation/Padding → 委托布局 | A08；自身视觉透明 |
| ItemsPresenter | Owner/UseOwnerLayout → 内容投影与布局 | 内容呈现器，无自身外框 |
| Line | X1/Y1/X2/Y2、Stroke/StrokeThickness → 自绘 | Fill 对线段不适用；通用外观不自绘 |
| ListBox | SelectionMode/SelectedIndex/SelectedItem/IsVirtualizationEnabled → 选择与虚拟化 | A08；其余继承 ItemsControl |
| ListBoxItem | IsSelected → 选择标记；Gap/Orientation/Padding → 内容布局 | BorderBrush 未绘边框 |
| Menu | Orientation/Gap/Padding → 内容布局；键盘导航 | 本轮已修复背景 |
| MenuItem | IsCheckable/Checked/Submenu/SubmenuIndicatorWidth → 输入/勾选/箭头 | A02、A03、A04；BorderBrush 未绘边框 |
| NumericUpDown | Value/Minimum/Maximum/Increment/SpinnerWidth → 文本、输入和箭头 | 未发现独有属性全无消费者；继承文本编辑器语义 |
| PasswordBox | PasswordChar → PresentedText/Composition | 其余继承 TextBox |
| Path | Data、Fill/Stroke/StrokeThickness → 路径自绘 | 通用外观不替代图形属性 |
| Popup | IsOpen/IsModal/StaysOpen/Placement/HostMode/目标/偏移 → 生命周期与定位 | A04、A10 |
| ProgressBar | Minimum/Maximum/Value/Fraction/IsIndeterminate → 进度绘制与动画 | A08；通用 BorderBrush/CornerRadius/Foreground 不定义轨道样式 |
| RadioButton | GroupName/Checked → 互斥；GlyphSize/Label → 模板 | A07；圆形视觉不以 CornerRadius 控制形状 |
| Rectangle | Fill/Stroke/StrokeThickness/Radius → 自绘 | 通用 CornerRadius 不替代 Radius |
| ScrollViewer | 偏移、滚动条可见性、六项几何属性 → 布局/绘制/命中 | A08；通用边框/圆角未提供外框 |
| Slider | Minimum/Maximum/Value/SmallChange/TickFrequency/Orientation/ThumbSize → 输入与绘制 | A08；TickFrequency 用于指针吸附，不用于绘制刻度线 |
| StackPanel | Orientation/Gap/Padding → 布局 | 本轮已修复 Background/CornerRadius 绘制 |
| TabControl | SelectedIndex/HeaderHeight/HeaderPadding → 布局/命中/页签绘制 | A04、A08；BorderBrush 无边框 |
| TabItem | Header → 父 TabControl；Content/Padding → 内容 | 本轮已修复普通面板背景路径 |
| TemplatedControl | Theme/Template → 自定义模板 | A04；布局/内容是否展示取决于模板 |
| TextBlock | FontSize/TextWrapping/TextRun → 文字测量与绘制 | A04；背景绘制统一到 Panel |
| TextBox | Text/Placeholder/IsReadOnly/AcceptsReturn/MaxLength、选择/光标、横纵 Padding → 编辑器及 TextPresenter | 未发现独有属性全无消费者；FocusRing 属性受焦点模式限制 |
| TextPresenter | Editor/MinimumLines/四种文字相关画刷 → 编辑器内容绘制 | 无通用背景和边框 |
| ToggleButton | Checked → 点击状态；Label/Content/对齐 → 模板 | A04 |
| ToggleSwitch | Checked/Label → 开关动画和文字 | A06、A07；CornerRadius 不控制胶囊几何 |
| ToolTip | Target → 进入/离开自动开关；继承 Popup | A04、A10 |
| TreeView | ItemsSource/ChildrenSelector/HeaderSelector/SelectedItem → 树生成与选择 | A08；容器视觉透明 |
| TreeViewItem | Header/IsExpanded/IsSelected/HeaderHeight/Indent/HeaderPadding → 布局/输入/绘制 | A04、A05；BorderBrush 无边框 |
| VirtualizingStackPanel | ItemCount/Factory/Updater/HeightProvider/IsVariableHeight/Gap/Padding → 实现与回收布局 | 本轮已修复背景；工厂回调运行时替换遵循 Refresh 使用方式 |
| Window | Title/Width/Height/Content/Theme/调度参数 → 窗口宿主 | 通过源码调用链验证；未做全部平台运行测试 |
| WrapPanel | Orientation/Gap/Padding → 换行布局 | 本轮已修复背景 |

## 本轮修复与验证

原始问题的 `.bui` 示例已作为编译到绘制的回归用例。修复前属性值为红色，但绘制列表没有背景；修复后背景存在，第二帧可复用，修改颜色后能更新。

- Panel 增加背景绘制，跳过视觉透明节点及有模板的所有者，避免模板背景重复叠加。
- TextBlock 复用 Panel 背景路径，文字绘制放在背景之后，避免双重绘制。
- Compiler Release：**477/477 通过**，包含用户原始 `.bui` 样式到绘制回归及属性目录校验。
- Headless：**839 通过，3 个仅 macOS 用例按平台跳过**，覆盖布局、输入、模板替换、虚拟化与弹层交互。
- Linux 宿主：**43 通过，2 个原生 Linux 用例按平台跳过**；macOS 宿主：**37 通过，18 个原生 macOS 用例按平台跳过**。新增光标转发和静止指针下属性更新测试。
- Rendering：**404/404 串行完整运行通过**（包含 CPU/GPU、像素、缓存、模板、弹层及新增属性回归）；原生后端用例并发执行曾停滞，使用 xUnit `MaxParallelThreads=1`、`ParallelizeTestCollections=false` 的 runsettings 完成验证。
- 最后补充的日历日期颜色与原生弹层光标断言，连同属性回归集中重跑：**29/29 通过**；最终 Rendering 用例总数为 405。
- Windows 原生套件两次运行各有 **22/23 通过**，失败分别涉及原生窗口区域和前台焦点；两个失败用例均单独重跑通过。该环境下不能宣称原生窗口全量稳定通过。
- 审计工具：**305 条观察，0 条执行异常**。这不是“305 个缺陷”或“305 项全部正确”的计数。

修复后的探针结果输出为 `out/property-audit-after.json`。仍无变化的 Background 主要属于 Shape、Image、ItemsPresenter、TextPresenter、TextRun 等具有专用视觉/内容语义的类型，不作为本轮缺陷处理。平台原生光标实际外观还需在 Linux/macOS 桌面运行验证。
