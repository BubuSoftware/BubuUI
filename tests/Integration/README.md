# 真实样式热重载验证

在仓库根目录使用 PowerShell 7 运行：

```powershell
pwsh -File tests/Integration/verify-style-hot-reload.ps1
```

需要 `global.json` 指定的 .NET SDK。脚本先构建框架和生成器，再将程序集复制到独立的 `out/style-hotreload-*` 项目，启动 `dotnet watch` 并修改实际 BSS/BUI 文件。

依次验证 BSS 属性与主题更新、删除最后一条规则、添加局部 `@style`、移除 `@styles` 和局部样式。每个阶段检查运行进程的身份标记，相关阶段同时检查组件字段值，防止将进程重启误判为热更新成功。脚本结束时停止自身启动的进程树，保留源码、状态文件与日志供排查。

每阶段默认等待 90 秒，可通过 `-TimeoutSeconds` 调整。此脚本覆盖桌面 .NET 元数据增量链路；各 IDE 调试器、Android 和 NativeAOT 不属于它的验证范围。错误回滚、线程切换、动画清理与主题身份由 `StyleHotReloadTests` 单独覆盖。
