# 属性与可观察输入

日期：2026-12-02。适用于 C# 控件、`.bui @code` 及三个 IDE 的共享语言服务。

## 声明

```csharp
public partial class Editor : Element
{
    [UiProperty(DefaultValue = "")]
    public partial string Text { get; set; }

    [UiProperty(Styleable = true, Effects = PropertyEffects.Paint)]
    public partial double Radius { get; set; }
}
```

`.bui` 的 `@code` 内直接写上述属性，无需再包类。导入 `BubuUI`。生成器生成 public static readonly `UiProperty<T> PProperty` 和 partial GetValue/SetValue 访问器；C# 与模板使用同一语义分析，不依赖生成器互相读取输出。

所有者须继承 UiObject；属性及所有外层类须为 partial。属性须为 public 实例、public get/set，无实现或初始化器。不支持 static、indexer、record、required、init、abstract、virtual/override、显式接口实现、委托属性、指针、ref struct，以及 UiIgnore/UiContent/UiSlot 组合。不能另写 PProperty、实现部分或隐藏继承的框架属性。非法声明报 EUI080；不降级为普通属性。

非可空引用须给出非空 DefaultValue。省略时使用 default(T)；可空引用可省略。特性默认值仅允许可隐式转换的标量常量，溢出及不兼容类型报错。复杂默认值使用手写注册。Coerce/Validate 分别指定唯一可访问 static `T Method(T)` / `bool Method(T)`；生成直接调用。默认值在读取时执行相同归一化及验证，编译器不会执行用户回调。

仓库工具链为 SDK 11.0.100、Roslyn 4.14.0；partial 属性语法要求 C# 13 或更新版本。发布的生成器要求宿主 Roslyn 至少 4.14.0。

## 能力与更新

| 目标 | `P={expr}` | `@bind-P={source}` | 样式 |
|---|---|---|---|
| UiProperty | 支持，属性系统调度 | 支持 | 仅 Styleable=true |
| 普通 public 可写属性 | 相等保护、setter、目标 Invalidate | 不支持，即使存在 PChanged | 不支持 |
| 只读属性、事件、槽 | 按各自角色处理 | 不支持 | 不支持 |

单向表达式在声明它的组件更新时重新求值，不自动追踪任意 C# 对象图。普通字段用 `UpdateState(() => name = value)` 或 Invalidate；普通 setter 可用 `SetField(ref field, value)` 自动调度自身。

UiProperty 有效基础值变化立即发通知并排队，组件 Render 与 ControlTemplate 更新延迟到宿主排空队列；相等写入不通知，但仍建立本地覆盖。ShouldRender=false 不阻止模板、布局或绘制。Dispose 后不再调度。

`PropertyValueChanged` 携带 Owner、Property、OldValue、NewValue、Origin；轻量 `PropertyChanged` 保留 Owner、Property。Origin 区分 Local、Template、Style、Theme、Inheritance、Resource。动画中间值只调度呈现更新，不冒充基础值通知或回写绑定。

`PropertyEffects` 的 None=0、Paint=1、Arrange=3、Measure=7，后两者包含下级影响。None 仍更新组件与模板表达式。Styleable 默认 false；Inherits/Animatable 默认 false。视觉选项要求 Element。动画要求可样式化、Paint、非继承且类型支持插值。

所有者共同支持 local > template > default。Element 的完整顺序是 local > template > typed rule > part theme > skin > control theme > inherited > host theme default > default。非样式属性跳过样式与主题默认层；控件模板给非样式输入赋值时使用 template 层。清除本地值、重新挂载和继承变化按实际有效值通知。

写入先 Coerce 后 Validate，失败不提交值。纯值约束放元数据；依赖其他属性的范围约束仍由控件显式处理。UiBinding 缓存最近成功推送的源值，避免反复推送被 Coerce 的相同输入；同步期间不反向修正源，目标后续独立变化才回写其基础值。

## 复杂属性与注入对象

UiProperty 的有效引用值、`@inject` 解析的服务会按实际对象接口自动订阅：

- `INotifyPropertyChanged`：任意 PropertyName（含 null/空字符串）调度所属组件。
- `INotifyCollectionChanged`：Add/Remove/Replace/Move/Reset 调度所属组件。

例如 `[UiProperty] public partial Person? User { get; set; }`：替换 User 走框架属性通知；User.Name 的变化由 Person 的 PropertyChanged 驱动。User 是同一引用时，成员通知不触发 UiProperty 替换事件或双向回写。

订阅只针对当前有效对象；被遮蔽的低层值不订阅。替换、清除覆盖时解除旧订阅，反复读取同一对象不重复订阅。组件 Dispose 解除订阅，组件不 Dispose 模型或注入服务。事件回调弱引用组件，后台通知仅进入失效队列。模型自身仍须保证线程安全。

`@inject` 生成带 backing field 的 public get/private set 属性；初始化解析、组件内部替换服务均通过同一个 setter 更新订阅并调度组件。热重载清理旧注入槽后重新解析。替换服务须在 UI 线程进行，服务的成员通知可以来自后台线程。

这是浅订阅：不自动递归嵌套对象、不订阅集合项，也不拦截普通字段。深层成员及集合项变化由模型转发通知，或由应用显式 Invalidate。无通知对象不变成可观察对象。重复赋同一引用不代替成员通知。

## 手写注册与迁移

```csharp
[UiPropertyMetadata(Styleable = true)]
public static readonly UiProperty<double> RadiusProperty =
    UiProperty<double>.Register<Editor>(nameof(Radius), 0,
        new UiPropertyOptions<double> {
            Styleable = true, Effects = PropertyEffects.Paint,
            Coerce = static (_, value) => Math.Max(0, value)
        });
public double Radius {
    get => GetValue(RadiusProperty);
    set => SetValue(RadiusProperty, value);
}
```

源代码直接 Register 的常量配置可静态分析；无法分析的配置或已编译手写字段须导出 UiPropertyMetadata。编译器不执行注册代码猜测样式权限。导出的能力必须与运行时配置一致。

本次为破坏性迁移：StyledProperty 改为 UiProperty，无旧名别名；原框架控件样式能力显式保留。新代码使用 UiPropertyOptions<T>；原 PropertyOptions 配置入口保留旧样式及 Invalidate 语义。普通 PChanged 自动双向配对删除，改用 UiProperty 或显式单向输入与回调。

IDE 的诊断、@bind 候选、样式候选与生成器共用目录。普通输入与 UiProperty 的悬停说明不同；非样式属性不得出现在样式补全中。VS Code、Rider、Visual Studio 使用相同语言服务，C# 岛的语法由 Roslyn 验证。
