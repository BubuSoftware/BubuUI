# 30 · 统一属性与更新模型

日期：2026-12-02。状态：已实施。当前 API 契约见 [spec/07](../spec/07-properties.md)，验证及性能结果见[实施报告](./reports/unified-properties-2026-12-02.md)。

## 1. 核心决策

用一个 `UiProperty<T>` 表示框架管理的属性。变化通知、组件更新、绑定是它的基本能力；是否接受样式赋值由 `Styleable` 单独声明。不再让“需要自动更新”与“需要样式”绑定在 `StyledProperty` 这个类型名上。

属性存储与通知下沉到 `UiObject`，使 Window、Element 和派生组件使用同一套输入机制。布局、绘制、样式和视觉继承仍然属于 Element。

普通 C# 属性继续允许作为模板输入。普通字段和属性不会被框架自动观察；它们是明确的轻量路径，而不是具有隐式通知能力的另一种框架属性。

作者通过 `[UiProperty]` 标注 partial 属性，生成器自动生成注册字段及 GetValue/SetValue 访问器；独立 C# 控件与 `.bui` 的 `@code` 使用同一声明契约。手写注册 API 保留为底层入口。

绑定边界确定为：`P={expression}` 支持普通可写属性和 UiProperty；`@bind-P={source}` 的控件目标必须是可写 UiProperty。右侧源可以是普通可写字段或属性，不要求 UiProperty。不采用“所有动态输入必须是 UiProperty”的收紧方案。

这次不引入任意 C# 表达式的依赖追踪，也不要求业务数据模型继承 UiObject。

## 2. 重设计前的问题及依据

- `Emitter.EmitParamPush` 对普通属性生成相等比较、setter、目标 `Invalidate()`。
- `Element.ApplyValueChange` 对 StyledProperty 发通知、标记绘制与可选布局失效，但未调度组件自身的 `Render()`。
- `Element.RefreshTemplate` 更新已安装的 ControlTemplate；这不等同于 UiObject 调度的 `.bui` 动态表达式更新。
- `InvalidateRender()` 会同步刷新模板，PropertyChanged 处理器也会刷新模板。一次属性修改可能经过多个刷新入口，具体重复工作量需基准验证。
- 本地值、模板值、清除值、继承传播对于有效值比较的处理不一致；不能仅在 ApplyValueChange 中增加一次 Invalidate 就视为完成重设计。
- 当前 `InvalidateKind.None` 仍经过无条件 `InvalidateRender()`，其名字没有准确描述实际行为。

以上是静态代码检查结果；实现阶段必须先用真实生成编译和运行测试锁定复现，不将推断当作已验证的运行结果。

## 3. 作者 API

### 3.1 推荐声明与生成结果

独立 C# 控件的推荐写法：

```csharp
public partial class MyInput : Element
{
    [UiProperty(DefaultValue = "", Effects = PropertyEffects.Measure)]
    public partial string Text { get; set; }
}
```

生成器在同一类型的另一个 partial 声明中生成以下等价实现，作者不需要手写注册字段、getter 或 setter：

```csharp
public partial class MyInput
{
    public static readonly UiProperty<string> TextProperty =
        UiProperty<string>.Register<MyInput>(
            nameof(Text), "",
            new UiPropertyOptions<string>
            {
                Effects = PropertyEffects.Measure
            });

    public partial string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
```

该属性默认支持：值变化通知、组件表达式更新、单向输入、双向绑定、本地值与模板默认值。不需要 Changed 委托，也不需要 setter 手动 Invalidate。

不使用特性时，作者仍可手写上面的字段和普通非 partial 包装属性；两种声明生成同一类属性身份，运行时不区分声明来源。同一个属性不能同时由生成器和作者注册。

模板写法保持不变：

```xml
<MyInput Text={name} />
<MyInput @bind-Text={name} />
```

### 3.2 样式是显式能力

推荐用特性声明样式能力与值归一化：

```csharp
[UiProperty(
    Styleable = true,
    Effects = PropertyEffects.Paint,
    Coerce = nameof(CoerceRadius))]
public partial double CornerRadius { get; set; }

private static double CoerceRadius(double value) => Math.Max(0, value);
```

生成的注册代码等价于以下底层 API；生成器还会生成 GetValue/SetValue 访问器：

```csharp
public static readonly UiProperty<double> CornerRadiusProperty =
    UiProperty<double>.Register<MyInput>(
        nameof(CornerRadius), 0d,
        new UiPropertyOptions<double>
        {
            Styleable = true,
            Effects = PropertyEffects.Paint,
            Coerce = static (_, value) => Math.Max(0, value)
        });
```

只有 `Styleable = true` 的属性才能出现在 `.bss`、`@style`、内联 Style 和主题 setter 中。程序化样式 API 也要校验，不能绕过编译器限制。

Text、Value、SelectedItem 等业务值默认不开放样式；Background、Padding 等外观属性通常开放。作者可以显式选择，类型系统不按属性名称猜测。

`UiPropertyOptions<T>` 的最小表面：

| 元数据 | 默认值 | 规则 |
|---|---|---|
| Styleable | false | 是否允许样式/主题写入；只对 Element 所有者有效 |
| Effects | None | Element 的几何/绘制影响；与是否更新组件表达式无关 |
| Inherits | false | 是否沿 Element 实际 Parent 链继承；独立于 Styleable |
| Animatable | false | 是否支持已有类型插值；初版要求 Element 且 Styleable |
| Coerce | null | 写入值归一化，必须纯函数；初版只允许依赖传入值 |
| Validate | null | 归一化后验证；失败时不提交写入 |

非 Element 所有者声明视觉元数据时应报诊断，不能静默忽略。

`PropertyEffects` 使用标志枚举，支持 None、Measure、Arrange、Paint。Measure 包含 Arrange 与 Paint；Arrange 包含 Paint。None 表示无直接几何/绘制影响，属性变化仍会调度组件表达式与模板表达式更新。只有组件逻辑消费的输入可设 None。

校验与归一化进入元数据，所有写入通道共用。包装 setter 只做 GetValue/SetValue，避免 C# 赋值被钳制而样式直接写字段绕过钳制。依赖其他属性的区间约束保留显式控件逻辑；不在本次引入自动约束依赖图。

### 3.3 普通 C# 属性

```csharp
public string BusinessId { get; set; } = "";
```

仍可接受 `<MyControl BusinessId={id} />`，动态推送后由生成代码调度目标组件更新；直接 C# 赋值仍不自动通知。这一差异要在文档和 IDE 中明确。

需要直接赋值后自动更新、但不需要值层和框架绑定的普通属性，可用统一辅助方法：

```csharp
private string _caption = "";
public string Caption
{
    get => _caption;
    set => SetField(ref _caption, value);
}
```

`UiObject.SetField<T>` 比较新旧值，变更时存储并调度自身 Invalidate，返回是否改变。它不创建属性身份、不提供样式或自动双向绑定，不自动推断布局影响。普通属性即使声明 PChanged，也不能作为 `@bind-P` 的目标；PChanged 只保留显式回调用途。新控件动态公共值优先使用 UiProperty。

### 3.4 `.bui` 与 C# 共用声明机制

例如 `MyEditor.bui`：

```csharp
@namespace Demo
@using BubuUI
@using BubuUI.Controls

<StackPanel>
    <TextBlock>{Text}</TextBlock>
</StackPanel>

@code {
    [UiProperty(DefaultValue = "")]
    public partial string Text { get; set; }
}
```

`.bui` 生成的 MyEditor 类型已经是 partial，`@code` 不需要再套类声明。Text 只参与本组件表达式求值，未直接改变 MyEditor 的测量实现，因此可用默认 Effects=None；内部文本 Run 的元数据负责其测量失效。

调用点保持原有语法：

```xml
<MyEditor Text={name} />
<MyEditor @bind-Text={name} />
```

无论调用者来自 C# 还是 `.bui`，修改 MyEditor.Text 都通过同一个 TextProperty 身份调度 MyEditor 更新，继而把值推送给内部 TextBlock。普通 public 属性不会自动升级为 UiProperty。

### 3.5 特性与生成器的明确约束

`UiPropertyAttribute` 标注属性，初版支持以下命名参数：

| 参数 | 声明规则 |
|---|---|
| DefaultValue | 特性可表示的常量；生成时转换并检查与属性类型兼容 |
| Styleable、Effects、Inherits、Animatable | 与 UiPropertyOptions 的含义和默认值一致 |
| Coerce | `nameof(Method)`；当前类型可访问的唯一 static `T Method(T value)` |
| Validate | `nameof(Method)`；当前类型可访问的唯一 static `bool Method(T value)` |

Coerce/Validate 根据 Roslyn 符号解析并生成直接调用，不在运行时反射查找。特性接口不传所有者，避免引入依赖其他属性的隐式约束；底层元数据委托需要所有者参数时，生成适配器忽略它。默认值也必须满足归一化和验证要求。

初版默认值语法固定使用特性参数，不使用 `public partial string Text { get; set; } = "";`。省略 DefaultValue 时采用 default(T)：数值为 0、bool 为 false、可空引用为 null。非可空引用必须显式给出合法非空默认值，否则在声明处诊断，不悄悄给 string 注入空字符串。复杂默认值和高级注册使用手写 API；不得以共享可变集合充当默认值的简写示例。

声明要求：

- 所有者派生 UiObject；C# 类及必要的外层类型声明为 partial。标注属性为 public 实例 partial 属性，具有 public get 和 set，无访问器实现。
- 初版不支持 static、索引器、init、required、abstract、virtual/override 或显式接口实现形式。普通派生控件可以继承已注册属性；不重复注册或生成基类字段。同名隐藏框架属性初版报诊断。
- 作者不可同时提供属性实现部分或同名 `{Name}Property` 成员；发生冲突时定位到作者声明，不静默改名或创建第二身份。
- 不支持 `[UiProperty]` 与 UiIgnore、UiSlot、UiContent 同时声明；内容槽、回调委托、附加属性不通过该特性生成。
- 生成的字段必须为 public static readonly UiProperty<T>，注册所有者为真实声明类型，注册名为属性名；生成访问器只调用 GetValue/SetValue，不另外存储 backing field。
- 所有声明校验使用类型符号，包含可空性诊断；不凭类型名称字符串或特性拼写猜测能力。

生成器输出文件名按完整类型与属性身份稳定构造，代码使用全限定名并携带可定位的源映射；增量缓存保存可比较的声明描述。C# 和 `.bui` 声明的提示、错误和 IDE 候选必须一致。

生成器、元数据、探针和 LSP 的 Roslyn 基线统一升级为 4.14.0，仓库使用 .NET SDK 11.0.100。partial 属性要求 C# 13 或更新版本；仅设置 latest 不能替代工具链验证。不支持的消费者工具链应得到明确最低版本说明，手写注册路径仍可用于不使用该简写的控件。

## 4. 更新语义

### 4.1 数据源与目标分开定义

`Text={name}` 的表达式属于声明它的组件。目标属性可观察，不意味着框架能够观察右侧的任意 C# 表达式。

```csharp
// name 为普通字段：明确通知表达式所属组件。
UpdateState(() => name = "new");

// Text 为当前组件自己的 UiProperty：setter 自动调度当前组件更新。
Text = "new";
```

如果 model 是当前组件 UiProperty 的有效引用值，或是 @inject 解析的服务，则自动订阅其 INotifyPropertyChanged 和 INotifyCollectionChanged。其他普通字段、外部任意对象不会自动被观察，仍需应用订阅或显式 Invalidate。ItemsSource 的容器重建仍遵循控件自身契约。

### 4.1.1 可观察输入

- 按实际对象的接口判断，声明类型可以是 object 或不继承通知接口的服务接口。PropertyChanged 的任意名称（含 null/空字符串）和任意集合动作均调度组件，不做逐表达式依赖过滤。
- 只观察有效基础值；本地覆盖下的模板值不订阅。替换、清除本地覆盖、主题或继承改变有效对象时更新订阅；同一槽重复读写同一实例不重复订阅。按引用身份管理订阅，不以 Equals 判断对象身份。
- 通知只调用更新调度，不执行 setter、不发送 UiProperty 替换通知、不触发双向回写。多次通知按现有队列合并；读取模型及模板求值仍在宿主 UI 更新阶段进行。
- 组件 Dispose 解除订阅；服务是共享或单例也不由组件 Dispose。事件回调弱引用组件，避免长寿命源把组件留住。
- 允许后台通知进入线程安全失效队列；不因此允许后台修改 UI 属性或无同步地并发枚举模型集合。
- 默认浅订阅，不递归对象图，不自动观察集合项。Person.Address.City 由 Address 或 Person 转发通知；集合项变化由应用或聚合模型转发。普通字段、无通知 setter、同一引用重复赋值都不能代替通知。
- ControlTemplate 仍按统一队列更新；ShouldRender=false 只抑制组件 Render。热重载重新解析服务时替换同一注入槽的订阅。

### 4.2 一次属性写入

1. 在 UI 线程校验所有者与写入能力，执行归一化和验证。
2. 保存旧的有效基础值，修改指定值层，并重新解析有效基础值。
3. 值层必须保留写入事实；即使值与当前值相等，本地覆盖仍然生效。
4. 只有有效基础值真正变化，才产生语义 PropertyChanged 通知、双向回写和组件更新请求。
5. 对 Element，根据 Effects 标记布局和绘制失效，并将已安装模板标为待更新。
6. setter 返回后读取属性能看到新值；组件表达式和模板表达式在宿主排空更新队列时执行，不在 setter 中同步执行。

通知携带 Owner、Property、OldValue、NewValue、Origin。Origin 至少区分 Local、Template、Style、Theme、Inheritance、Resource；双向绑定使用自身同步守卫，不依赖 Origin 猜测是否应回写。

同步变更回调是允许的，但布局标记和队列登记须在回调抛错前得到保证。嵌套写入按提交顺序登记；回调载荷是当次变化快照，不保证之后再读属性仍等于该快照。

### 4.3 组件、模板、布局、绘制的顺序

同一个 UiObject 的待执行工作进入同一队列，队列按实际树深度处理：

1. 应用待处理的样式/主题变化，记录属性差异。
2. 执行组件生成的动态表达式更新（当前内部方法名 Render）。
3. 安装或更新 ControlTemplate，执行模板动态表达式。
4. 对本轮新产生的属性变化继续排队，直到稳定。
5. 执行必要的 Measure、Arrange、Paint。

父组件给子组件输入赋值，只登记子组件的待执行工作。一个对象尚未开始执行时多次请求合并；正在执行或已执行后再次改变它，允许下一轮执行。不能承诺“每帧永远只执行一次”，否则会丢掉更新期间的新变化。

保留更新轮数上限，循环诊断应包含对象、属性和变化来源。相等值不发通知；被遮蔽的模板默认值变化不触发表达式重跑，防止无效循环。

`ShouldRender()` 只决定是否执行组件表达式，不得屏蔽属性的基础通知、必要布局/绘制或 ControlTemplate 的更新。新实现必须把这些工作标记分开，不能直接复用当前 continue 跳过整个对象。

初版不做动态表达式的逐属性依赖追踪：任何 UiProperty 的有效基础值变化都调度所属组件。以后可优化无动态表达式对象的空工作，但不改变作者契约。

### 4.4 模板同步入口与生命周期

`InvalidateRender()` 仅标记 Paint，不再同步调用 RefreshTemplate。PropertyChanged 的默认处理器也不直接执行模板表达式。

初始化在输入就位后创建组件结构及首个控件模板，初始值由首轮构建直接消费。初始化中后段产生、且尚未被已构建结构消费的变更，记作初始化结束后的待处理工作，不能一律丢弃。

显式 `ApplyTemplate()` 保留为受保护的同步结构建立入口；不能在普通 setter 里隐式执行。宿主和离屏测试统一提供更新排空入口，在读取最终布局/像素前完成队列处理。Measure 仍可确保首次初始化，但不再承担每次更新模板表达式的隐式工作。

已初始化但未挂载的对象可以累积更新，挂载时迁移到真实树队列；Dispose 后不再调度。后台只允许 Invalidate 标记，属性赋值和布局仍要求 UI 线程。

## 5. 值层、继承、资源与动画

### 5.1 值层不等于通知

所有 UiProperty 保留 local > template > property default 的基本规则，因此 `.bui` 根默认值不会覆盖调用方显式输入。

可样式化的 Element 属性保留现有实现的优先级：

```text
local > template > typed rule > part theme > skin > control theme
      > inherited > host theme default > property default
```

这是当前 GetBaseValue 的顺序；现有 spec/03 的概述与该实现有差异。此次先以实现顺序锁定测试，迁移时同步修正规范，不顺带改变样式覆盖结果。不可样式化属性跳过样式、皮肤、控件主题与宿主主题默认层；显式 Inherits 的属性仍可继承。

任何来源更新或 ClearLocalValue 都必须经过同一个有效值差异处理入口。来源变了但有效值相同，只更新内部来源信息，不发送语义变更通知。

### 5.2 继承与资源

父元素继承值变化，只通知有效值实际发生变化的后代；存在有效高优先级覆盖的分支不产生虚假通知，按解析结果阻断不必要传播。挂载、重挂载、移除覆盖也要重新计算继承值。继承变化必须完整执行 Arrange 等 Effects，不能只特殊处理 Measure。

动态资源、宿主主题默认值应在主题版本切换时参与差异计算，使组件表达式也得到通知。缓存上次解析结果或主题切换前的快照，避免在新主题环境中同时计算 old/new 导致漏报。登记资源依赖并随对象释放，禁止全局强引用泄漏。

### 5.3 动画值与业务值

区分有效基础值与动画呈现值。PropertyChanged 表示基础值改变；动画帧不向双向绑定回写中间值。

保持 GetValue 在动画期间读取呈现值的现有行为；基础值读取提供明确 API。绑定回写读取基础值。动画推进若改变呈现值，按 Effects 标记视觉工作，并排队更新组件/模板表达式，使读取动画属性的表达式不滞后；这种请求与普通更新合并，但不发送语义 PropertyChanged。

动画引发的布局与组件更新必须有预算基准。不能为了省工作静默跳过表达式，也不能把动画样本写入 local 层。

## 6. 编译器和双向绑定

目录统一记录：是否可写、是否有 UiProperty 身份、是否可样式化、绑定回写能力、内容角色。样式检查与标签检查复用同一元数据。

| 目标能力 | 单向动态输入 | 双向绑定 | 样式 |
|---|---|---|---|
| UiProperty，Styleable=false | setter，属性系统调度 | 属性系统通知 | 报明确诊断 |
| UiProperty，Styleable=true | 同上 | 同上 | 支持 |
| 普通可写属性 | 比较后 setter + Invalidate | 不支持，即使存在 PChanged | 不支持 |
| 只读属性 | 不可作为输入目标 | 不支持 | 不支持 |

禁止为 UiProperty 再生成额外的 child.Invalidate；通知与调度由属性系统负责。普通属性保留生成代码兜底，SetField setter 的重复请求由队列合并。

双向绑定先同步源到目标，再订阅变更；每轮 Refresh 重新读取源。源到目标的写入有同步守卫；有效目标基础值改变时读取最终值并回写源，通知声明绑定的组件。解绑随作用域释放。

源到目标推送发生 Coerce 时，不在同步守卫内反向纠正源；目标保留归一化后的值，源保留调用方值。目标后续发生独立改变时，回写其最终归一化基础值。Refresh 应记录最近成功推送的源值，源未变且目标未独立改变时不反复提交同一个被归一化的输入；绑定重新建立或源变化时重新推送。Validate 失败保留旧目标值并报告异常，不回写源，也不将失败输入记为成功同步。需要源本身始终合法的应用，应在源模型中校验。

普通 PChanged 回调继续表示控件交互主动提交，可以显式连接业务逻辑，但编译器不再根据命名约定自动把它配对成双向绑定。普通目标使用 `@bind-P` 必须报明确诊断：目标需要 UiProperty，可改成 `[UiProperty]` 声明，或显式连接单向输入和回调；不得静默退化为单向赋值。

`@bind` 右侧仍是可写源表达式，普通字段、普通属性和组件自己的 UiProperty 均可；沿用源表达式的合法性和类型检查。单向 `P={expression}` 无需订阅目标，因为生成代码在声明方更新时主动推送，并负责普通目标的 Invalidate。两种写法都不会自动观察外部普通数据源。

### 6.1 特性生成与模板目录的顺序

不能假定一个 Roslyn 源生成器会读到另一个生成器在同轮 AddSource 产生的字段或访问器。`.bui` 的 @code 本身也是生成输入，更不能先输出它再等待第二轮编译发现特性。

采用同一个生成流水线中的共享属性声明描述：

1. 读取输入 C# 符号，以及 `.bui` 的根继承和 @code 声明。
2. 通过共同的语义分析/合成类型视图，解析 UiPropertyAttribute，校验声明，形成包含属性身份、默认值与能力的描述。
3. 在建立标签、绑定和样式目录之前，把有效描述并入统一成员目录；同项目使用点无需等待生成字段出现在真实编译中。
4. 根据同一描述生成注册字段与访问器，并生成引用这些字段的模板代码。错误声明不以普通属性身份兜底。
5. 引用程序集中的控件通过已编译字段及声明元数据识别；LSP/探针复用同一描述和目录逻辑，不维护独立的近似属性列表。

对于可样式化能力，特性参数可在编译期直接获得；手写注册属性的配置也必须通过受支持的声明分析方式得到确定描述。无法静态确定的注册表达式应产生能力诊断，不能在编译期执行用户代码或默认开放所有样式。

## 7. 分阶段迁移

1. **锁定行为**：补真实 `.bui` 编译运行的回归测试，复现普通属性与 StyledProperty 作为子组件输入的差异；锁定当前值层、动画与模板行为。
2. **统一调度**：先在现有 StyledProperty 上实现有效值差异入口、组件更新登记、模板延迟刷新以及 ShouldRender 的职责分离。这一阶段就解决漏刷新。
3. **统一属性 API 与声明生成**：将公共存储/通知迁到 UiObject，引入 UiProperty<T>、UiPropertyAttribute 和元数据；升级 partial 属性工具链，完成 C# 与 @code 共享生成流水线。编译器、绑定、主题、动画、IDE 一起迁移。StyledProperty 如需过渡，只提供指向同一属性身份的废弃入口，不能复制值存储或注册第二身份。
4. **逐控件审计**：外观属性显式 Styleable=true；业务值默认 false。现有依赖 Label/Checked 等样式赋值的用例先显式保留能力，再决定是否单独收紧。不得在机械重命名中静默破坏样式。
5. **收敛双向绑定**：盘点依赖普通属性 + PChanged 的 @bind 调用点。迁移为 UiProperty，或改成显式单向输入及回调。删除编译器的隐式 PChanged 配对路径，保留显式回调本身，并提供破坏性变更诊断及迁移示例。
6. **清理和发布**：迁移 setter 归一化、普通属性刷新调用和样式 setter；完成测试与 Gallery 验证后同步更新 spec、README、示例与迁移说明。删除旧属性入口可作为后续有明确破坏性说明的版本。

本次迁移同步更新 spec、README、示例与 IDE。StyledProperty 名称不再保留；原有样式能力通过显式元数据保留。

## 8. 验收矩阵

- 父组件一次 Invalidate，把普通输入和 UiProperty 输入都推送到子组件内部 TextBlock；两者更新后的结果一致。
- 直接 C# 修改子组件 UiProperty 后，只排空宿主队列即可更新它的组件表达式、控件模板、布局与像素；父组件无需参与。
- 自动属性直接赋值保持显式通知契约；SetField 自动调度；未变化的值不重复调度。
- 同一轮多次修改合并；更新期间的新变化不丢失；稳定默认值不产生循环，振荡表达式有可定位诊断。
- 值等于当前值的 local 写入仍保留覆盖；被遮蔽的低层值变化无虚假通知；清除覆盖正确通知。
- 继承覆盖、树重挂载、资源与宿主主题切换都以有效值差异触发更新；Arrange/Measure/Paint 正确。
- UiProperty 双向绑定不回环、不重复提交；校验失败不提交；Coerce 后回写与源刷新有固定行为测试。普通属性即使配有 PChanged，@bind 也必须报诊断；显式回调仍能正常使用。
- 动画中间帧更新视觉及相关表达式，但不回写业务源；最终基础值与取消/中断行为保持正确。
- 初始化、未挂载、Dispose、热重载、ShouldRender=false、异常回调、UI 线程限制与离屏排空均有测试。
- 所有样式写入通道遵循 Styleable 与校验；非法所有者元数据有编译或注册诊断。
- C# 控件和 `.bui` @code 的 `[UiProperty]` 声明均生成字段及 GetValue/SetValue 实现，最终源码通过真实编译，不能只比较生成文本。
- 同项目无 code-behind 的 `.bui` 属性、C# 属性和引用库属性，在绑定、样式、继承与 LSP 中得到相同能力描述；不依赖生成器输出之间的隐式二次执行。
- 默认值、可空性、Coerce/Validate、成员冲突、不合法 partial 声明和旧工具链各有明确诊断；手写与生成属性运行行为相同。
- 性能记录属性密集修改、动画和大树主题切换中的组件执行次数、模板执行次数、分配量与帧耗时，与迁移前比较。

验收目标：作者能用同一个规则理解框架属性——有效值变化会通知并调度所属组件，外观影响由元数据声明；表达式右侧的普通数据仍需要显式通知其所属组件。
