# 本机环境约定

- Python 一律用 `uv run python ...`（本机无 `python3`/`py` 在 PATH 上；`uv 0.13.6` 已验证，`uv run python --version` 可用）。
- 测试：`dotnet test avalonia-reactor/AvaloniaReactor.slnx --nologo`（在仓库根目录执行；跑前先关掉可能占用 DLL 的 Reactor.Demo 进程）。
- 测试验证纪律：跑测试不光看断言是否对齐预设行为，要把正在测试的控件的局部 element 树、node 树、composition visual 树打印出来，启发式地看它对不对（层级/类型/边界/位置是否自洽、有无多余层或缺失层），再下结论。
- 视觉验证纪律（2026-12-15 用户要求，所有修改适用）：每处修改交付前必须在真实宿主上取证——①截图（computer-use `get_app_state`；窗口不可见时先 `ShowWindow(SW_RESTORE)`+`SetForegroundWindow` 置前；工具仍不可用时用真实合成帧像素扫描等效替代并在交付说明中明示）；②MCP reactor-debug 取树（`start_session` 分配管道 → 带 `REACTOR_DEBUG_AUTOCONNECT=1` + `--reactor-debug-pipe=<名>` 启动 Gallery → `dump_node_tree`/`dump_visual_tree` 核对目标节点 bounds/修饰器/视觉尺寸）。两项证据齐备才可提交。
