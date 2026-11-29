# Built-in property consumption probe

Run from the repository root:

```powershell
dotnet run --project sandbox/PropertyAudit/PropertyAudit.csproj -- out/property-audit.json
```

This diagnostic tool compares layout, display-list commands (including brush stops and path geometry), and recorded text before and after changing selected properties. It installs the Fluent light theme and uses headless layout; it does not open windows or require a GPU.

It scans constructible runtime element types and additionally checks button content projection, three-state input, popup body sizing, calendar retained painting, and DataGrid column refresh. It is an observation tool, not an exhaustive test of all values, states, platforms, or custom templates.

`Changed: false` is a candidate for source review, **not a defect verdict**. For example, a focus-ring setting needs focus; a shape uses Fill/Stroke; Foreground can be overridden on descendants; and the initial indeterminate progress segment can coincide with a determinate value of 40. The report in `design/reports/builtin-property-consumption-audit-2026-11-30.md` records the reviewed conclusions.
