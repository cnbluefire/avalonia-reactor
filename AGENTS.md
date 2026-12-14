# 本机环境约定

- Python 一律用 `uv run python ...`（本机无 `python3`/`py` 在 PATH 上；`uv 0.13.6` 已验证，`uv run python --version` 可用）。
- 测试：`dotnet test avalonia-reactor/AvaloniaReactor.slnx --nologo`（在仓库根目录执行；跑前先关掉可能占用 DLL 的 Reactor.Demo 进程）。
- 测试验证纪律：跑测试不光看断言是否对齐预设行为，要把正在测试的控件的局部 element 树、node 树、composition visual 树打印出来，启发式地看它对不对（层级/类型/边界/位置是否自洽、有无多余层或缺失层），再下结论。
